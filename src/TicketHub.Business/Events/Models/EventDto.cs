namespace TicketHub.Business.Events.Models;

/// <summary>Sự kiện trả ra API. Tách khỏi entity để đổi cách lưu trữ (B2) mà không đổi JSON frontend nhận.</summary>
public record EventDto(Guid Id, string Name, DateTime StartsAt, string Venue, decimal Price);
