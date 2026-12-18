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

/// <summary>
/// Dữ liệu client gửi lên khi đăng nhập bằng Google: id_token mà Google đã cấp cho trình duyệt (sau khi người dùng đồng ý).
/// <see cref="Nonce"/> nên có: là giá trị client đã gửi cho Google lúc bắt đầu, và id_token trả về phải mang đúng giá trị đó (chống phát lại).
/// </summary>
public class GoogleLoginModel
{
    public string IdToken { get; set; } = string.Empty;
    public string? Nonce { get; set; }
}

public enum GoogleLoginStatus
{
    Success,

    /// <summary>Tính năng đang tắt (Google:Enabled = false).</summary>
    Disabled,

    /// <summary>id_token sai chữ ký, sai nơi cấp, sai ứng dụng, hết hạn, sai nonce hoặc thiếu thông tin cần thiết.</summary>
    InvalidToken,

    /// <summary>Google không xác nhận người này sở hữu email.</summary>
    EmailNotVerified,

    /// <summary>Email đã thuộc về một tài khoản khác (đăng ký bằng mật khẩu hoặc liên kết với Google khác).</summary>
    EmailInUse
}

public class GoogleLoginResult
{
    public GoogleLoginStatus Status { get; init; }

    /// <summary>Chỉ có khi <see cref="Status"/> là Success.</summary>
    public TokenDto? Token { get; init; }
}

/// <summary>Tên đăng nhập và mật khẩu của tài khoản công ty (thư mục LDAP hoặc Active Directory).</summary>
public class LdapLoginModel
{
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

public enum LdapLoginStatus
{
    Success,

    /// <summary>Tính năng đang tắt (Ldap:Enabled = false).</summary>
    Disabled,

    /// <summary>Không có người dùng này hoặc sai mật khẩu: hai trường hợp không được phân biệt.</summary>
    InvalidCredentials,

    /// <summary>Đăng nhập đúng nhưng không thuộc nhóm Ban tổ chức hay Admin, hoặc tài khoản không có email.</summary>
    NotAuthorized,

    /// <summary>Không nói chuyện được với máy chủ thư mục (mất kết nối, hết thời gian chờ, cấu hình tài khoản tra cứu sai).</summary>
    DirectoryUnavailable,

    /// <summary>Email trong thư mục đã thuộc về một tài khoản khác của TicketHub.</summary>
    EmailInUse
}

public class LdapLoginResult
{
    public LdapLoginStatus Status { get; init; }

    /// <summary>Chỉ có khi <see cref="Status"/> là Success.</summary>
    public TokenDto? Token { get; init; }
}

/// <summary>Vai trò mới, viết bằng tên: Customer, Organizer hoặc Admin (không phân biệt hoa thường).</summary>
public class UpdateUserRoleModel
{
    public string Role { get; set; } = string.Empty;
}

/// <summary>Thông tin người dùng trả ra API. Không bao giờ có mật khẩu hay chuỗi băm.</summary>
/// <summary>Phản hồi token của OAuth 2.0 (RFC 6749 mục 5.1). Tên trường viết snake_case đúng chuẩn, nên không dùng quy ước camelCase của API.</summary>
public class OAuthTokenResponse
{
    [System.Text.Json.Serialization.JsonPropertyName("access_token")]
    public string AccessToken { get; set; } = string.Empty;

    [System.Text.Json.Serialization.JsonPropertyName("token_type")]
    public string TokenType { get; set; } = "Bearer";

    /// <summary>Số giây token còn hiệu lực.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("expires_in")]
    public int ExpiresIn { get; set; }
}

/// <summary>Kết quả xin token client credentials: hoặc token, hoặc mã lỗi OAuth (invalid_client, invalid_request, ...).</summary>
public class ClientCredentialsResult
{
    public OAuthTokenResponse? Token { get; init; }
    public string? Error { get; init; }
}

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