namespace TicketHub.API.Models;

public record EventDto(Guid Id, string Name, DateTime StartsAt, string Venue, decimal Price);

public record CreateEventRequest(string Name, DateTime StartsAt, string Venue, decimal Price);
