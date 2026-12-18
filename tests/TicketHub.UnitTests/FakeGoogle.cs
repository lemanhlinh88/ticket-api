using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace TicketHub.UnitTests;

/// <summary>
/// Một "Google giả" cho test: giữ một cặp khóa RSA, ký id_token bằng khóa riêng và đưa khóa công khai ra như tài liệu discovery thật.
/// Nhờ đó test chạy được đúng đường kiểm tra OIDC mà không cần mạng hay tài khoản Google.
/// </summary>
public sealed class FakeGoogle : IDisposable
{
    public const string ClientId = "123456789-test.apps.googleusercontent.com";
    public const string Issuer = "https://accounts.google.com";

    private readonly RSA _rsa = RSA.Create(2048);

    public FakeGoogle(string keyId = "key-1")
    {
        KeyId = keyId;
        SigningCredentials = new SigningCredentials(new RsaSecurityKey(_rsa) { KeyId = keyId }, SecurityAlgorithms.RsaSha256);
    }

    public string KeyId { get; }

    public SigningCredentials SigningCredentials { get; }

    /// <summary>Khóa công khai dạng byte: dùng để thử kiểu tấn công "đổi thuật toán" (ký HS256 bằng chính khóa công khai làm secret).</summary>
    public byte[] PublicKeyBytes => _rsa.ExportRSAPublicKey();

    /// <summary>Tài liệu discovery mà Google trả về: nơi cấp và danh sách khóa công khai.</summary>
    public OpenIdConnectConfiguration Configuration()
    {
        var configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
        configuration.SigningKeys.Add(new RsaSecurityKey(_rsa.ExportParameters(false)) { KeyId = KeyId });

        return configuration;
    }

    public StaticConfigurationManager<OpenIdConnectConfiguration> Manager() => new(Configuration());

    /// <summary>
    /// Ký một id_token. Mặc định hợp lệ: đúng nơi cấp, đúng ứng dụng, vừa cấp một phút trước và còn một giờ.
    /// <paramref name="edit"/> sửa tiếp danh sách claim (thêm, xóa, đổi kiểu giá trị) cho từng ca thử.
    /// </summary>
    public string IdToken(
        string? subject = "108234567890",
        string? email = "nguoi.dung@example.com",
        object? emailVerified = null,
        string? name = "Người Dùng",
        string? nonce = null,
        string issuer = Issuer,
        string audience = ClientId,
        TimeSpan? validFor = null,
        TimeSpan? startedAgo = null,
        SigningCredentials? credentials = null,
        bool unsigned = false,
        Action<Dictionary<string, object>>? edit = null)
    {
        var claims = new Dictionary<string, object>();

        void AddIfNotNull(string key, object? value)
        {
            if (value is not null)
            {
                claims[key] = value;
            }
        }

        AddIfNotNull("sub", subject);
        AddIfNotNull("email", email);
        AddIfNotNull("email_verified", emailVerified ?? true);
        AddIfNotNull("name", name);
        AddIfNotNull("nonce", nonce);
        edit?.Invoke(claims);

        DateTime start = DateTime.UtcNow - (startedAgo ?? TimeSpan.FromMinutes(1));

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            Claims = claims,
            IssuedAt = start,
            NotBefore = start,
            Expires = start + (validFor ?? TimeSpan.FromHours(1)),
            SigningCredentials = unsigned ? null : credentials ?? SigningCredentials
        });
    }

    public void Dispose() => _rsa.Dispose();
}

/// <summary>Bộ quản lý cấu hình giả mô phỏng việc Google xoay khóa: trả cấu hình cũ cho tới khi có yêu cầu làm mới, sau đó trả cấu hình mới.</summary>
internal sealed class RollingConfigurationManager(OpenIdConnectConfiguration before, OpenIdConnectConfiguration afterRefresh)
    : IConfigurationManager<OpenIdConnectConfiguration>
{
    private OpenIdConnectConfiguration _current = before;

    public int RefreshRequests { get; private set; }

    public Task<OpenIdConnectConfiguration> GetConfigurationAsync(CancellationToken cancel) => Task.FromResult(_current);

    public void RequestRefresh()
    {
        RefreshRequests++;
        _current = afterRefresh;
    }
}

/// <summary>Đồng hồ cho test chạy tới một thời điểm bất kỳ (khác <see cref="FixedTimeProvider"/> đứng yên): dùng để kiểm tra token hết hạn trong bộ nhớ đệm.</summary>
internal sealed class AdjustableTimeProvider(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset _now = now;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}