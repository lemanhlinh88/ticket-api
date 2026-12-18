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