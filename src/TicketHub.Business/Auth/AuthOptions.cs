using System.ComponentModel.DataAnnotations;
using System.Text;
using JetBrains.Annotations;
using Microsoft.IdentityModel.Tokens;

namespace TicketHub.Business.Auth;

/// <summary>Tên vai trò và tên claim trong token, dùng chung cho nơi cấp token và nơi kiểm tra quyền (đặt một chỗ để hai bên không lệch nhau).</summary>
public static class AuthRoles
{
    public const string Customer = "Customer";
    public const string Organizer = "Organizer";
    public const string Admin = "Admin";

    /// <summary>Vai trò của một dịch vụ khác gọi vào API bằng client credentials (B8). Không phải người dùng, không có trong bảng Users.</summary>
    public const string Service = "Service";

    /// <summary>Dùng cho <c>[Authorize(Roles = ...)]</c>: mọi vai trò của người dùng, loại trừ tài khoản dịch vụ.</summary>
    public const string AnyUser = Customer + "," + Organizer + "," + Admin;

    /// <summary>Dùng cho <c>[Authorize(Roles = ...)]</c>: ai được tạo, sửa, xóa sự kiện.</summary>
    public const string OrganizerOrAdmin = Organizer + "," + Admin;
}

/// <summary>Tên claim trong JWT. Dùng tên ngắn theo chuẩn thay vì tên dài của .NET (ClaimTypes) để token gọn và không phụ thuộc cách đổi tên ngầm.</summary>
public static class AuthClaims
{
    public const string Subject = "sub";
    public const string Email = "email";
    public const string Name = "name";
    public const string Role = "role";

    /// <summary>Mã client của dịch vụ (token client credentials). Token của người dùng không có claim này.</summary>
    public const string ClientId = "client_id";
}

/// <summary>
/// Cấu hình cấp và kiểm tra JWT (mục "Jwt" trong appsettings). Khóa ký là bí mật nên không có trong file dùng chung:
/// Development có khóa riêng cho máy học, môi trường khác phải đặt biến <c>Jwt__SigningKey</c> (B11 sẽ chuyển vào Vault).
/// </summary>
[UsedImplicitly(ImplicitUseKindFlags.Assign)]
public class JwtOptions : IValidatableObject
{
    public const string SectionName = "Jwt";

    /// <summary>Độ dài tối thiểu của khóa ký HMAC-SHA256: 32 byte (256 bit), bằng độ dài đầu ra của thuật toán.</summary>
    public const int SigningKeyMinBytes = 32;

    /// <summary>Độ lệch đồng hồ cho phép giữa nơi cấp và nơi kiểm tra token. Mặc định của thư viện là 5 phút, quá rộng nên rút còn 30 giây.</summary>
    private static readonly TimeSpan AllowedClockSkew = TimeSpan.FromSeconds(30);

    [Required(AllowEmptyStrings = false, ErrorMessage = "Jwt:Issuer là bắt buộc.")]
    public string Issuer { get; set; } = string.Empty;

    [Required(AllowEmptyStrings = false, ErrorMessage = "Jwt:Audience là bắt buộc.")]
    public string Audience { get; set; } = string.Empty;

    public string SigningKey { get; set; } = string.Empty;

    /// <summary>Token sống bao lâu (phút). Chưa có refresh token nên hết hạn thì đăng nhập lại.</summary>
    [Range(1, 1440, ErrorMessage = "Jwt:ExpiryMinutes phải từ 1 đến 1440 phút.")]
    public int ExpiryMinutes { get; set; } = 60;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(SigningKey))
        {
            yield return new ValidationResult(
                "Thiếu khóa ký Jwt:SigningKey. Đặt biến môi trường Jwt__SigningKey (chuỗi ngẫu nhiên từ 32 ký tự trở lên).", [nameof(SigningKey)]);
        }
        else if (Encoding.UTF8.GetByteCount(SigningKey) < SigningKeyMinBytes)
        {
            yield return new ValidationResult(
                $"Jwt:SigningKey quá ngắn: cần ít nhất {SigningKeyMinBytes} byte để HMAC-SHA256 đủ mạnh.", [nameof(SigningKey)]);
        }
    }

    public SymmetricSecurityKey CreateSecurityKey() => new(Encoding.UTF8.GetBytes(SigningKey));

    /// <summary>
    /// Luật kiểm tra token đến từ client. Một nơi duy nhất cho cả middleware của API lẫn test, nên hai bên không thể kiểm tra khác nhau.
    /// Thuật toán bị ghim vào HS256: token tự khai thuật toán khác (kể cả "none") đều bị từ chối.
    /// </summary>
    public TokenValidationParameters CreateValidationParameters() => new()
    {
        ValidateIssuer = true,
        ValidIssuer = Issuer,
        ValidateAudience = true,
        ValidAudience = Audience,
        ValidateLifetime = true,
        RequireExpirationTime = true,
        RequireSignedTokens = true,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = CreateSecurityKey(),
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        ClockSkew = AllowedClockSkew,
        NameClaimType = AuthClaims.Name,
        RoleClaimType = AuthClaims.Role
    };
}

/// <summary>Cấu hình băm mật khẩu (mục "Password").</summary>
[UsedImplicitly(ImplicitUseKindFlags.Assign)]
public class PasswordOptions
{
    public const string SectionName = "Password";

    /// <summary>
    /// Hệ số công việc của BCrypt: mỗi +1 làm việc băm chậm gấp đôi. 12 mất khoảng một phần tư giây trên máy thường,
    /// đủ chậm để kẻ dò mật khẩu tốn kém mà người dùng thật không thấy.
    /// </summary>
    [Range(4, 16, ErrorMessage = "Password:WorkFactor phải từ 4 đến 16.")]
    public int WorkFactor { get; set; } = 12;
}

/// <summary>
/// Đăng nhập bằng Google (mục "Google"). ClientId của Google không phải bí mật (nó nằm cả trong trang web của client) nên để trong cấu hình thường.
/// Tắt mặc định: bật bằng <c>Google:Enabled=true</c> kèm <c>Google:ClientId</c> lấy từ Google Cloud Console.
/// </summary>
[UsedImplicitly(ImplicitUseKindFlags.Assign)]
public class GoogleOptions : IValidatableObject
{
    public const string SectionName = "Google";

    public const string DefaultAuthority = "https://accounts.google.com";

    public bool Enabled { get; set; }

    /// <summary>Mã client OAuth của ứng dụng web ở Google. id_token chỉ được chấp nhận khi "aud" đúng bằng giá trị này.</summary>
    public string ClientId { get; set; } = string.Empty;

    /// <summary>Địa chỉ gốc của nhà cung cấp OIDC. API tải tài liệu discovery và khóa công khai ở <c>{Authority}/.well-known/openid-configuration</c>. Phải là https.</summary>
    public string Authority { get; set; } = DefaultAuthority;

    /// <summary>Là hàm chứ không phải thuộc tính: kiểm tra DataAnnotations đọc mọi thuộc tính, và địa chỉ sai sẽ làm thuộc tính ném lỗi thay vì báo lỗi cấu hình rõ ràng.</summary>
    public Uri GetMetadataAddress() => new($"{Authority.TrimEnd('/')}/.well-known/openid-configuration");

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        // Kiểm tra cả khi đang tắt: địa chỉ sai sẽ làm dựng dịch vụ lỗi ở request đầu tiên thay vì lúc khởi động.
        if (!Uri.TryCreate(Authority, UriKind.Absolute, out Uri? authority) || authority.Scheme != Uri.UriSchemeHttps)
        {
            yield return new ValidationResult("Google:Authority phải là địa chỉ https đầy đủ.", [nameof(Authority)]);
        }

        if (Enabled && string.IsNullOrWhiteSpace(ClientId))
        {
            yield return new ValidationResult("Bật Google:Enabled thì phải có Google:ClientId.", [nameof(ClientId)]);
        }
    }
}

/// <summary>Một dịch vụ được phép lấy token bằng client credentials. Chỉ lưu chuỗi băm của secret (giống mật khẩu), không lưu secret gốc.</summary>
[UsedImplicitly(ImplicitUseKindFlags.Assign)]
public class ServiceClientOptions
{
    public string ClientId { get; set; } = string.Empty;

    /// <summary>Chuỗi băm BCrypt Enhanced của secret (cùng thuật toán với mật khẩu người dùng).</summary>
    public string SecretHash { get; set; } = string.Empty;
}

/// <summary>
/// Các dịch vụ được cấp token (mục "ServiceClients"). Secret nên lấy từ biến môi trường hoặc Vault (B11) ở môi trường thật,
/// vì chuỗi băm lộ ra thì kẻ tấn công có thể dò ngược secret yếu.
/// </summary>
[UsedImplicitly(ImplicitUseKindFlags.Assign)]
public class ServiceClientsOptions : IValidatableObject
{
    public const string SectionName = "ServiceClients";

    /// <summary>Token dịch vụ sống ngắn hơn token người dùng, vì dịch vụ tự xin lại được mà không cần ai đăng nhập.</summary>
    [Range(1, 60, ErrorMessage = "ServiceClients:TokenExpiryMinutes phải từ 1 đến 60 phút.")]
    public int TokenExpiryMinutes { get; set; } = 15;

    public List<ServiceClientOptions> Clients { get; set; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (int i = 0; i < Clients.Count; i++)
        {
            string path = $"{SectionName}:Clients:{i}";
            ServiceClientOptions client = Clients[i];

            if (string.IsNullOrWhiteSpace(client.ClientId) || client.ClientId.Any(c => char.IsWhiteSpace(c) || c == ':'))
            {
                // Dấu ":" cấm vì tiêu đề Basic tách client_id và secret ở dấu ":" đầu tiên.
                yield return new ValidationResult($"{path}:ClientId không được rỗng, không chứa khoảng trắng hay dấu hai chấm.", [path]);
            }
            else if (!seen.Add(client.ClientId))
            {
                yield return new ValidationResult($"{path}:ClientId bị trùng: {client.ClientId}.", [path]);
            }

            if (!client.SecretHash.StartsWith("$2", StringComparison.Ordinal))
            {
                yield return new ValidationResult($"{path}:SecretHash phải là chuỗi băm BCrypt (bắt đầu bằng $2), không phải secret gốc.", [path]);
            }
        }
    }
}

/// <summary>
/// Phía client của client credentials: cấu hình để chính API này (hoặc một dịch vụ dùng cùng thư viện) xin token khi gọi dịch vụ khác (mục "ServiceAuth").
/// Tắt mặc định. Secret ở đây là secret gốc nên chỉ có trong appsettings.Development.json; môi trường thật đặt biến <c>ServiceAuth__ClientSecret</c>.
/// </summary>
[UsedImplicitly(ImplicitUseKindFlags.Assign)]
public class ServiceAuthOptions : IValidatableObject
{
    public const string SectionName = "ServiceAuth";

    public bool Enabled { get; set; }

    /// <summary>Địa chỉ gốc của dịch vụ cấp token, ví dụ http://localhost:5180. Token endpoint là <c>{Authority}/connect/token</c>.</summary>
    public string Authority { get; set; } = string.Empty;

    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;

    /// <summary>Là hàm chứ không phải thuộc tính vì lý do như <see cref="GoogleOptions.GetMetadataAddress"/>.</summary>
    public Uri GetTokenEndpoint() => new($"{Authority.TrimEnd('/')}/connect/token");

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Enabled)
        {
            yield break;
        }

        if (!Uri.TryCreate(Authority, UriKind.Absolute, out Uri? authority) || authority.Scheme is not ("http" or "https"))
        {
            yield return new ValidationResult("ServiceAuth:Authority phải là địa chỉ http hoặc https đầy đủ.", [nameof(Authority)]);
        }

        if (string.IsNullOrWhiteSpace(ClientId))
        {
            yield return new ValidationResult("Bật ServiceAuth:Enabled thì phải có ServiceAuth:ClientId.", [nameof(ClientId)]);
        }

        if (string.IsNullOrWhiteSpace(ClientSecret))
        {
            yield return new ValidationResult("Bật ServiceAuth:Enabled thì phải có ServiceAuth:ClientSecret (đặt biến môi trường ServiceAuth__ClientSecret).", [nameof(ClientSecret)]);
        }
    }
}
