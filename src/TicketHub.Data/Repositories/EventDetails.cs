using TicketHub.Data.Entities;

namespace TicketHub.Data.Repositories;

/// <summary>
/// Một sự kiện cùng địa điểm và các hạng vé của nó. Vì các bảng không có khóa ngoại và entity không có navigation,
/// repository tự ghép ba phần này bằng truy vấn tường minh, rồi trao cho tầng Business qua class này.
/// Khi ghi, <see cref="Venue"/> chỉ cần có <see cref="Entities.Venue.Name"/>; repository tìm hoặc tạo địa điểm rồi điền <see cref="Entities.Event.VenueId"/>.
/// </summary>
public class EventDetails
{
    public Event Event { get; set; } = new();
    public Venue Venue { get; set; } = new();
    public IReadOnlyList<TicketType> TicketTypes { get; set; } = [];
}