namespace TicketHub.Business.Auth.Models;

/// <summary>Dữ liệu client gửi lên khi đăng ký. Vai trò không nằm ở đây: mọi tài khoản tự đăng ký đều là Khách.</summary>
public class RegisterModel
{
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
}

public class LoginModel
{
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

/// <summary>Vai trò mới, viết bằng tên: Customer, Organizer hoặc Admin (không phân biệt hoa thường).</summary>
public class UpdateUserRoleModel
{
    public string Role { get; set; } = string.Empty;
}

/// <summary>Thông tin người dùng trả ra API. Không bao giờ có mật khẩu hay chuỗi băm.</summary>
public class UserDto
{
    public Guid Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
}

/// <summary>Kết quả đăng nhập: client gửi <see cref="AccessToken"/> trong tiêu đề <c>Authorization: Bearer ...</c> ở các request sau.</summary>
public class TokenDto
{
    public string AccessToken { get; set; } = string.Empty;
    public string TokenType { get; set; } = "Bearer";

    /// <summary>Thời điểm token hết hạn (UTC).</summary>
    public DateTime ExpiresAt { get; set; }

    public UserDto User { get; set; } = new();
}