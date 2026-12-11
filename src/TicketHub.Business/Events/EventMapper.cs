using TicketHub.Business.Events.Models;
using TicketHub.Data.Entities;

namespace TicketHub.Business.Events;

/// <summary>Đổi qua lại giữa entity (tầng Data) và DTO (trả ra API). B4 sẽ thay bằng AutoMapper.</summary>
internal static class EventMapper
{
    public static EventDto ToDto(Event entity) =>
        new(entity.Id, entity.Name, entity.StartsAt, entity.Venue, entity.Price);

    public static Event ToEntity(Guid id, SaveEventRequest request) => new()
    {
        Id = id,
        Name = request.Name,
        StartsAt = request.StartsAt,
        Venue = request.Venue,
        Price = request.Price
    };
}
