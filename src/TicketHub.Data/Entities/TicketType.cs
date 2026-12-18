namespace TicketHub.Data.Entities;

/// <summary>
/// Hạng vé của một sự kiện, ví dụ "Phổ thông" hay "VIP". Thuộc sự kiện mang <see cref="EventId"/>
/// (chỉ là một cột Guid, không có khóa ngoại và không có navigation).
/// </summary>
public class TicketType
{
    public Guid Id { get; set; }
    public Guid EventId { get; set; }

    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }

    /// <summary>Số vé phát hành cho hạng này.</summary>
    public int Quantity { get; set; }
}