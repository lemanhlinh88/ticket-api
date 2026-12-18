namespace TicketHub.Data.Repositories;

/// <summary>
/// Đọc và ghi sự kiện. Tầng Business chỉ biết interface này, không biết dữ liệu nằm ở đâu.
/// Mọi hàm đều async vì truy cập SQL Server là việc chờ I/O: luồng xử lý request được trả lại trong lúc chờ.
/// Sự kiện trả ra luôn đủ địa điểm và hạng vé (<see cref="EventDetails"/>).
/// </summary>
public interface IEventRepository
{
    /// <summary>Mọi sự kiện, sắp theo thời gian bắt đầu.</summary>
    Task<IReadOnlyList<EventDetails>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>Sự kiện có tên hoặc địa điểm chứa từ khóa (không phân biệt hoa thường và dấu), sắp theo thời gian.</summary>
    Task<IReadOnlyList<EventDetails>> SearchAsync(string keyword, CancellationToken cancellationToken = default);

    Task<EventDetails?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Thêm sự kiện mới cùng hạng vé. <see cref="EventDetails.Venue"/> chỉ cần có tên:
    /// đã có địa điểm trùng tên thì dùng lại dòng đó, chưa có thì tạo mới. Ghi cả ba bảng trong một lần lưu (một transaction).
    /// </summary>
    Task AddAsync(EventDetails item, CancellationToken cancellationToken = default);

    /// <summary>
    /// Cập nhật tên, thời gian, địa điểm (theo tên, như <see cref="AddAsync"/>) và các hạng vé có trong <paramref name="item"/>
    /// (khớp theo tên: có rồi thì sửa giá và số lượng, chưa có thì thêm). Hạng vé không nhắc tới thì giữ nguyên.
    /// Trả false khi không có sự kiện mang Id này.
    /// </summary>
    Task<bool> UpdateAsync(EventDetails item, CancellationToken cancellationToken = default);

    /// <summary>Xóa sự kiện cùng các hạng vé của nó. Trả false khi không có sự kiện mang Id này.</summary>
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}