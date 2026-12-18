namespace TicketHub.Data.Entities;

/// <summary>
/// Sự kiện như được lưu trữ: chỉ các cột của bảng Events. Địa điểm nằm ở bảng Venues (theo <see cref="VenueId"/>),
/// hạng vé nằm ở bảng TicketTypes (theo <c>TicketType.EventId</c>); cả hai chỉ là Guid, không có khóa ngoại và không có navigation.
/// Muốn có đủ ba phần thì đọc qua <see cref="Repositories.EventDetails"/>.
/// Không trả thẳng entity ra API: tầng Business đổi sang EventDto trước.
/// </summary>
public class Event
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Mô tả sự kiện dạng HTML. Chỉ chứa HTML đã được lọc (B10): tầng Business lọc trước khi lưu, nên đây là dữ liệu an toàn để client hiển thị.
    /// Ghi thẳng vào database mà bỏ qua API thì không có lớp lọc nào chặn lại.
    /// </summary>
    public string Description { get; set; } = string.Empty;

    public DateTime StartsAt { get; set; }
    public Guid VenueId { get; set; }
}