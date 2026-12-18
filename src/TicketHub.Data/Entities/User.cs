namespace TicketHub.Data.Entities;

/// <summary>Vai trò của người dùng. Lưu vào database dưới dạng chữ (tên của giá trị) để đọc được khi xem bảng và không vỡ nếu thêm vai trò mới.</summary>
public enum UserRole
{
    /// <summary>Khách: mua vé. Mọi tài khoản tự đăng ký đều bắt đầu ở vai trò này.</summary>
    Customer,

    /// <summary>Ban tổ chức: tạo, sửa, xóa sự kiện.</summary>
    Organizer,

    /// <summary>Quản trị: làm được mọi việc của Ban tổ chức và đổi vai trò của người khác.</summary>
    Admin
}

/// <summary>
/// Tài khoản người dùng. Không có khóa ngoại và navigation, giống các entity khác của dự án.
/// Mật khẩu chỉ được lưu dưới dạng băm BCrypt, không bao giờ lưu mật khẩu gốc.
/// </summary>
public class User
{
    public Guid Id { get; set; }

    /// <summary>Email đã chuẩn hóa (cắt khoảng trắng, chữ thường). Duy nhất trong bảng.</summary>
    public string Email { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Chuỗi băm BCrypt (đã gồm muối và hệ số công việc), đủ để kiểm tra mật khẩu mà không cần cột riêng cho muối.
    /// Null với tài khoản chỉ đăng nhập bằng Google (chưa bao giờ đặt mật khẩu): đăng nhập bằng mật khẩu với tài khoản này luôn thất bại.
    /// </summary>
    public string? PasswordHash { get; set; }

    /// <summary>
    /// Mã định danh của người dùng ở Google (claim "sub" của id_token), duy nhất và không đổi theo thời gian, khác với email có thể đổi.
    /// Null với tài khoản đăng ký bằng mật khẩu. Dùng "sub" để nhận ra người đã đăng nhập Google, không dùng email.
    /// </summary>
    public string? GoogleSubject { get; set; }

    /// <summary>
    /// Mã định danh ổn định của người dùng trong thư mục công ty (LDAP/Active Directory), ví dụ entryUUID. Dùng mã này chứ không dùng tên đăng nhập,
    /// vì tên đăng nhập có thể được cấp lại cho người khác sau khi nhân viên nghỉ việc. Null với tài khoản không đến từ thư mục công ty.
    /// </summary>
    public string? LdapId { get; set; }

    public UserRole Role { get; set; } = UserRole.Customer;

    public DateTime CreatedAt { get; set; }
}