using TicketHub.Business.Events.Commands;
using TicketHub.Business.Events.Models;

namespace TicketHub.UnitTests;

/// <summary>Dựng nhanh Model và Command từ giá trị rời, để test không phải lặp lại việc tạo Model mỗi lần.</summary>
internal static class EventTestData
{
    public static CreateEventModel CreateModel(string? name, DateTime startsAt, string? venue, decimal price, List<TicketTypeModel>? ticketTypes = null, string? description = null) =>
        new() { Name = name!, StartsAt = startsAt, Venue = venue!, Price = price, TicketTypes = ticketTypes, Description = description };

    public static UpdateEventModel UpdateModel(string? name, DateTime startsAt, string? venue, decimal price, List<TicketTypeModel>? ticketTypes = null, string? description = null) =>
        new() { Name = name!, StartsAt = startsAt, Venue = venue!, Price = price, TicketTypes = ticketTypes, Description = description };

    public static CreateEventCommand Create(string? name, DateTime startsAt, string? venue, decimal price, List<TicketTypeModel>? ticketTypes = null, string? description = null) =>
        new(CreateModel(name, startsAt, venue, price, ticketTypes, description));

    public static UpdateEventCommand Update(Guid id, string? name, DateTime startsAt, string? venue, decimal price, List<TicketTypeModel>? ticketTypes = null, string? description = null) =>
        new(id, UpdateModel(name, startsAt, venue, price, ticketTypes, description));

    public static TicketTypeModel Ticket(string? name, decimal price, int quantity = 10) =>
        new() { Name = name!, Price = price, Quantity = quantity };
}