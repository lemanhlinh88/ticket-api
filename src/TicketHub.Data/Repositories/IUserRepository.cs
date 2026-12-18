using TicketHub.Data.Entities;

namespace TicketHub.Data.Repositories;

/// <summary>
/// Đọc và ghi tài khoản người dùng. Email luôn là dạng đã chuẩn hóa (chữ thường, không khoảng trắng thừa):
/// việc chuẩn hóa là của tầng Business, repository chỉ so khớp đúng giá trị nhận được.
/// </summary>
public interface IUserRepository
{
    Task<User?> FindByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default);

    /// <summary>Tìm theo mã định danh Google (claim "sub"). Không có thì trả null.</summary>
    Task<User?> FindByGoogleSubjectAsync(string googleSubject, CancellationToken cancellationToken = default);

    /// <summary>Tìm theo mã định danh trong thư mục công ty. Không có thì trả null.</summary>
    Task<User?> FindByLdapIdAsync(string ldapId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Thêm tài khoản mới. Trả false khi email đã có người dùng, kể cả khi hai request cùng đăng ký một email cùng lúc
    /// (chỉ mục duy nhất của database chặn một trong hai, repository đổi lỗi đó thành false).
    /// </summary>
    Task<bool> TryAddAsync(User user, CancellationToken cancellationToken = default);

    /// <summary>Đổi vai trò. Trả false khi không có tài khoản mang Id này.</summary>
    Task<bool> UpdateRoleAsync(Guid id, UserRole role, CancellationToken cancellationToken = default);
}