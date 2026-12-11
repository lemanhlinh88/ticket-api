namespace TicketHub.Data.Entities;

/// <summary>
/// Sự kiện như được lưu trữ. Là class có setter (không phải record) để B2 dùng được với EF Core.
/// Không trả thẳng entity ra API: tầng Business đổi sang EventDto trước.
/// </summary>
public class Event
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateTime StartsAt { get; set; }
    public string Venue { get; set; } = string.Empty;
    public decimal Price { get; set; }
}
