namespace TicketHub.Business.Events.Models;

/// <summary>Sự kiện trả ra API. Tách khỏi entity để đổi cách lưu trữ (B2) mà không đổi JSON frontend nhận.</summary>
public class EventDto(Guid id, string name, DateTime startsAt, string venue, decimal price)
{
    public Guid Id { get; } = id;
    public string Name { get; } = name;
    public DateTime StartsAt { get; } = startsAt;
    public string Venue { get; } = venue;
    public decimal Price { get; } = price;
}
