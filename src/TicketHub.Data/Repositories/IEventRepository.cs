using TicketHub.Data.Entities;

namespace TicketHub.Data.Repositories;

/// <summary>
/// Đọc và ghi sự kiện. Tầng Business chỉ biết interface này, không biết dữ liệu nằm ở RAM hay SQL Server:
/// B2 chỉ cần viết thêm một class EF Core cài interface này rồi đổi đăng ký trong Program.cs.
/// </summary>
public interface IEventRepository
{
    /// <summary>Mọi sự kiện, sắp theo thời gian bắt đầu.</summary>
    IReadOnlyList<Event> GetAll();

    /// <summary>Sự kiện có tên hoặc địa điểm chứa từ khóa (không phân biệt hoa thường và dấu), sắp theo thời gian.</summary>
    IReadOnlyList<Event> Search(string keyword);

    Event? GetById(Guid id);

    void Add(Event item);

    /// <summary>Thay toàn bộ thông tin. Trả false khi không có sự kiện mang Id này.</summary>
    bool Update(Event item);

    /// <summary>Trả false khi không có sự kiện mang Id này.</summary>
    bool Delete(Guid id);
}
