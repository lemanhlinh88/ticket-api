using JetBrains.Annotations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace TicketHub.Business.Auth;

/// <summary>Thông tin về người dùng lấy từ một id_token đã được kiểm tra đầy đủ.</summary>
public class ExternalIdentity
{
    /// <summary>Mã định danh cố định của người dùng ở nhà cung cấp (claim "sub").</summary>
    public string Subject { get; init; } = string.Empty;

    public string Email { get; init; } = string.Empty;

    /// <summary>Nhà cung cấp có xác nhận người này sở hữu email hay không (claim "email_verified").</summary>
    public bool EmailVerified { get; init; }

    public string? Name { get; init; }
}

/// <summary>Kiểm tra id_token do Google cấp. Trả null khi token không đáng tin vì bất kỳ lý do nào.</summary>
public interface IGoogleTokenValidator
{
    Task<ExternalIdentity?> ValidateAsync(string idToken, string? nonce, CancellationToken cancellationToken = default);
}

/// <summary>
/// Kiểm tra id_token theo OpenID Connect: tải tài liệu discovery của nhà cung cấp, lấy khóa công khai ở <c>jwks_uri</c> rồi xác minh
/// chữ ký RS256, nơi cấp (iss), ứng dụng nhận (aud là ClientId của mình) và hạn dùng. Khóa được lưu tạm và tự làm mới;
/// khi Google xoay khóa (token ký bằng khóa mới chưa có trong bộ nhớ) thì làm mới ngay một lần rồi thử lại.
/// </summary>
public class OidcGoogleTokenValidator(
    IConfigurationManager<OpenIdConnectConfiguration> configurationManager,
    IOptions<GoogleOptions> options,
    ILogger<OidcGoogleTokenValidator> logger) : IGoogleTokenValidator
{
    private const string AlternativeGoogleIssuer = "accounts.google.com";
    private static readonly TimeSpan AllowedClockSkew = TimeSpan.FromSeconds(30);

    // Không bật ánh xạ tên claim: JsonWebTokenHandler giữ nguyên tên gốc ("sub", "email"), đúng với cách code đọc bên dưới.
    private readonly JsonWebTokenHandler _handler = new();

    public async Task<ExternalIdentity?> ValidateAsync(string idToken, string? nonce, CancellationToken cancellationToken = default)
    {
        TokenValidationResult result = await ValidateOnceAsync(idToken, cancellationToken);

        if (!result.IsValid && result.Exception is SecurityTokenSignatureKeyNotFoundException)
        {
            // Có thể Google vừa xoay khóa ký. RequestRefresh không tải ngay mà đánh dấu để lần lấy cấu hình kế tiếp tải lại
            // (thư viện tự giới hạn tần suất, nên kẻ gửi token rác không bắt được máy chủ gọi Google liên tục).
            configurationManager.RequestRefresh();
            result = await ValidateOnceAsync(idToken, cancellationToken);
        }

        if (!result.IsValid)
        {
            // Chỉ ghi loại lỗi, không ghi token hay nội dung của nó.
            logger.LogInformation("id_token Google bị từ chối: {Reason}", result.Exception?.GetType().Name ?? "không rõ");
            return null;
        }

        return ReadIdentity(result.Claims, nonce);
    }

    private async Task<TokenValidationResult> ValidateOnceAsync(string idToken, CancellationToken cancellationToken)
    {
        OpenIdConnectConfiguration configuration = await configurationManager.GetConfigurationAsync(cancellationToken);

        var issuers = new List<string> { configuration.Issuer };

        // Google dùng cả hai dạng của iss trong id_token.
        if (configuration.Issuer == GoogleOptions.DefaultAuthority)
        {
            issuers.Add(AlternativeGoogleIssuer);
        }

        var parameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuers = issuers,
            ValidateAudience = true,
            ValidAudience = options.Value.ClientId,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = configuration.SigningKeys,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ClockSkew = AllowedClockSkew
        };

        return await _handler.ValidateTokenAsync(idToken, parameters);
    }

    private static ExternalIdentity? ReadIdentity(IDictionary<string, object> claims, string? nonce)
    {
        string? subject = ReadString(claims, "sub");
        string? email = ReadString(claims, "email");

        if (string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(email))
        {
            return null;
        }

        // nonce chỉ kiểm tra khi client gửi lên: id_token phải mang đúng giá trị client đã đưa cho Google lúc bắt đầu đăng nhập.
        if (nonce is not null && ReadString(claims, "nonce") != nonce)
        {
            return null;
        }

        return new ExternalIdentity
        {
            Subject = subject,
            Email = email,
            EmailVerified = ReadBoolean(claims, "email_verified"),
            Name = ReadString(claims, "name")
        };
    }

    private static string? ReadString(IDictionary<string, object> claims, string name) =>
        claims.TryGetValue(name, out object? value) ? value as string : null;

    /// <summary>Google gửi email_verified là true/false; một số nhà cung cấp gửi chuỗi "true". Chỉ giá trị đúng là true mới được tính.</summary>
    private static bool ReadBoolean(IDictionary<string, object> claims, string name) =>
        claims.TryGetValue(name, out object? value)
        && (value is true || (value is string text && bool.TryParse(text, out bool parsed) && parsed));
}

/// <summary>
/// Tải tài liệu discovery và danh sách khóa bằng <see cref="IHttpClientFactory"/> (như webhook ở B6), và từ chối địa chỉ không phải https:
/// khóa công khai tải qua http có thể bị thay giữa đường, khi đó kẻ tấn công tự ký được id_token.
/// </summary>
public class HttpsDocumentRetriever(IHttpClientFactory httpClientFactory) : IDocumentRetriever
{
    public const string HttpClientName = "oidc-metadata";

    public async Task<string> GetDocumentAsync(string address, CancellationToken cancel)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException("Chỉ tải tài liệu OIDC qua https.");
        }

        using HttpClient client = httpClientFactory.CreateClient(HttpClientName);

        return await client.GetStringAsync(uri, cancel);
    }
}