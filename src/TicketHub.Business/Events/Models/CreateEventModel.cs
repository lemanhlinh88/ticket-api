namespace TicketHub.Business.Events.Models;

/// <summary>Dữ liệu client gửi lên khi tạo sự kiện (thân của POST /api/v1/events). Luật kiểm tra nằm ở <see cref="EventRules"/>.</summary>
public class CreateEventModel
{
    public string Name { get; set; } = string.Empty;
    public DateTime StartsAt { get; set; }
    public string Venue { get; set; } = string.Empty;
    public decimal Price { get; set; }
}