namespace TicketHub.Data.Entities;

/// <summary>
/// Địa điểm tổ chức. Một địa điểm có nhiều sự kiện, nhưng quan hệ đó chỉ là <see cref="Event.VenueId"/> ở phía sự kiện:
/// không có navigation, không có khóa ngoại. Repository tự ghép dữ liệu khi cần.
/// Tách thành bảng riêng để hai sự kiện cùng ở "Nhà hát Lớn" dùng chung một dòng, thay vì lặp chuỗi.
/// </summary>
public class Venue
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
}