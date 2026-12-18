namespace TicketHub.Business.Events.Models;

/// <summary>Dữ liệu client gửi lên khi sửa sự kiện (thân của PUT /api/v1/events/{id}). Id nằm trên đường dẫn, không nằm ở đây.</summary>
public class UpdateEventModel
{
    public string Name { get; set; } = string.Empty;
    public DateTime StartsAt { get; set; }
    public string Venue { get; set; } = string.Empty;
    public decimal Price { get; set; }
}