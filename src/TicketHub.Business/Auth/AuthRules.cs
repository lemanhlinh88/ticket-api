using System.ComponentModel.DataAnnotations;
using TicketHub.Business.Auth.Models;
using TicketHub.Data.Entities;
using TicketHub.Data.Persistence.Configurations;

namespace TicketHub.Business.Auth;

/// <summary>
/// Luật kiểm tra và chuẩn hóa chung cho đăng ký, đăng nhập và đổi vai trò. Độ dài tối đa lấy từ cột của database,
/// nên dữ liệu quá dài bị từ chối ở đây (400) thay vì để SQL Server báo lỗi cắt chuỗi (500).
/// </summary>
internal static class AuthRules
{
    public const int PasswordMinLength = 8;

    /// <summary>Chặn mật khẩu dài bất thường: băm một chuỗi vài megabyte là cách làm máy chủ quá tải.</summary>
    public const int PasswordMaxLength = 128;

    // EmailAddressAttribute khá dễ dãi (chấp nhận cả khoảng trắng trong phần tên), nên ValidateEmail chặn thêm khoảng trắng bên trong.
    private static readonly EmailAddressAttribute EmailFormat = new();

    /// <summary>Email là duy nhất không phân biệt hoa thường, nên luôn cắt khoảng trắng và đổi sang chữ thường trước khi so sánh hay lưu.</summary>
    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    public static bool TryParseRole(string? value, out UserRole role)
    {
        // Chỉ nhận tên vai trò. Enum.TryParse mặc định nhận cả số ("1") và danh sách ("Admin,Customer") nên phải so với tên.
        string? name = Enum.GetNames<UserRole>().FirstOrDefault(n => string.Equals(n, value?.Trim(), StringComparison.OrdinalIgnoreCase));

        role = name is null ? default : Enum.Parse<UserRole>(name);

        return name is not null;
    }

    public static IEnumerable<ValidationResult> ValidateRegister(RegisterModel model)
    {
        foreach (ValidationResult error in ValidateEmail(model.Email, nameof(RegisterModel.Email)))
        {
            yield return error;
        }

        foreach (ValidationResult error in ValidateNewPassword(model.Password, nameof(RegisterModel.Password)))
        {
            yield return error;
        }

        if (string.IsNullOrWhiteSpace(model.DisplayName))
        {
            yield return new ValidationResult("Tên hiển thị không được để trống.", [nameof(RegisterModel.DisplayName)]);
        }
        else if (model.DisplayName.Trim().Length > UserConfiguration.DisplayNameMaxLength)
        {
            yield return new ValidationResult($"Tên hiển thị tối đa {UserConfiguration.DisplayNameMaxLength} ký tự.", [nameof(RegisterModel.DisplayName)]);
        }
    }

    /// <summary>Đăng nhập chỉ cần có đủ hai trường. Không kiểm tra độ mạnh mật khẩu ở đây để không tiết lộ luật cho người dò.</summary>
    public static IEnumerable<ValidationResult> ValidateLogin(LoginModel model)
    {
        if (string.IsNullOrWhiteSpace(model.Email) || model.Email.Length > UserConfiguration.EmailMaxLength)
        {
            yield return new ValidationResult("Email không hợp lệ.", [nameof(LoginModel.Email)]);
        }

        if (string.IsNullOrEmpty(model.Password) || model.Password.Length > PasswordMaxLength)
        {
            yield return new ValidationResult("Mật khẩu không hợp lệ.", [nameof(LoginModel.Password)]);
        }
    }

    /// <summary>
    /// id_token của Google dài vài trăm đến vài nghìn ký tự; giới hạn trên chặn việc gửi chuỗi khổng lồ bắt máy chủ phân tích.
    /// </summary>
    public const int IdTokenMaxLength = 8192;

    public const int NonceMaxLength = 256;

    public static IEnumerable<ValidationResult> ValidateGoogleLogin(GoogleLoginModel model)
    {
        if (string.IsNullOrWhiteSpace(model.IdToken) || model.IdToken.Length > IdTokenMaxLength)
        {
            yield return new ValidationResult("id_token không hợp lệ.", [nameof(GoogleLoginModel.IdToken)]);
        }

        if (model.Nonce is { Length: > NonceMaxLength })
        {
            yield return new ValidationResult($"nonce tối đa {NonceMaxLength} ký tự.", [nameof(GoogleLoginModel.Nonce)]);
        }
    }

    /// <summary>Tên hiển thị lấy từ nhà cung cấp bên ngoài (Google, thư mục công ty): thiếu tên thì dùng phần trước @ của email, và cắt cho vừa cột.</summary>
    public static string ChooseDisplayName(string? name, string email)
    {
        string displayName = string.IsNullOrWhiteSpace(name) ? email[..email.IndexOf('@')] : name.Trim();

        return displayName.Length > TicketHub.Data.Persistence.Configurations.UserConfiguration.DisplayNameMaxLength
            ? displayName[..TicketHub.Data.Persistence.Configurations.UserConfiguration.DisplayNameMaxLength]
            : displayName;
    }

    public const int UsernameMaxLength = 64;

    /// <summary>
    /// Tên đăng nhập công ty chỉ gồm chữ, số và . _ @ -. Chặt hơn mức LDAP cần, nhưng nhờ vậy ký tự đặc biệt của bộ lọc LDAP
    /// không bao giờ lọt vào (lớp thoát ký tự ở bước tìm kiếm vẫn có, đây là lớp phòng thủ thứ hai).
    /// Kết thúc bằng \z chứ không phải $: trong .NET, $ còn khớp trước một ký tự xuống dòng ở cuối chuỗi, nên "an\n" sẽ lọt qua.
    /// </summary>
    private static readonly System.Text.RegularExpressions.Regex UsernameFormat =
        new(@"^[A-Za-z0-9._@-]+\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    public static IEnumerable<ValidationResult> ValidateLdapLogin(LdapLoginModel model)
    {
        if (string.IsNullOrWhiteSpace(model.Username) || model.Username.Length > UsernameMaxLength || !UsernameFormat.IsMatch(model.Username))
        {
            yield return new ValidationResult("Tên đăng nhập không hợp lệ.", [nameof(LdapLoginModel.Username)]);
        }

        // Mật khẩu rỗng bị chặn từ đây: nhiều máy chủ LDAP coi "bind có tên nhưng mật khẩu rỗng" là đăng nhập ẩn danh và báo thành công.
        if (string.IsNullOrEmpty(model.Password) || model.Password.Length > PasswordMaxLength || model.Password.Contains('\0'))
        {
            yield return new ValidationResult("Mật khẩu không hợp lệ.", [nameof(LdapLoginModel.Password)]);
        }
    }

    public static IEnumerable<ValidationResult> ValidateEmail(string? email, string member)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            yield return new ValidationResult("Email không được để trống.", [member]);
        }
        else if (email.Trim().Length > UserConfiguration.EmailMaxLength || email.Trim().Any(char.IsWhiteSpace) || !EmailFormat.IsValid(email.Trim()))
        {
            yield return new ValidationResult("Email không đúng định dạng.", [member]);
        }
    }

    public static bool IsValidEmail(string? email) => !ValidateEmail(email, string.Empty).Any();

    public static IEnumerable<ValidationResult> ValidateNewPassword(string? password, string member)
    {
        if (string.IsNullOrEmpty(password) || password.Length < PasswordMinLength)
        {
            yield return new ValidationResult($"Mật khẩu cần ít nhất {PasswordMinLength} ký tự.", [member]);
        }
        else if (password.Length > PasswordMaxLength)
        {
            yield return new ValidationResult($"Mật khẩu tối đa {PasswordMaxLength} ký tự.", [member]);
        }
    }

    public static IEnumerable<ValidationResult> ValidateRole(string? role, string member)
    {
        if (!TryParseRole(role, out _))
        {
            yield return new ValidationResult($"Vai trò phải là một trong: {string.Join(", ", Enum.GetNames<UserRole>())}.", [member]);
        }
    }
}