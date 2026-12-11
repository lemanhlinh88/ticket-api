using System.Collections.Concurrent;
using TicketHub.API.Models;

namespace TicketHub.API.Services;

public interface IEventStore
{
    IReadOnlyList<EventDto> GetAll();
    EventDto? Get(Guid id);
    EventDto Create(CreateEventRequest request);
    bool Update(Guid id, CreateEventRequest request);
    bool Delete(Guid id);
}

public class InMemoryEventStore : IEventStore
{
    private readonly ConcurrentDictionary<Guid, EventDto> _events = new();

    public IReadOnlyList<EventDto> GetAll() =>
        _events.Values.OrderBy(e => e.StartsAt).ToList();

    public EventDto? Get(Guid id) => _events.GetValueOrDefault(id);

    public EventDto Create(CreateEventRequest request)
    {
        var item = new EventDto(Guid.NewGuid(), request.Name, request.StartsAt, request.Venue, request.Price);
        _events[item.Id] = item;
        return item;
    }

    public bool Update(Guid id, CreateEventRequest request)
    {
        if (!_events.ContainsKey(id)) return false;
        _events[id] = new EventDto(id, request.Name, request.StartsAt, request.Venue, request.Price);
        return true;
    }

    public bool Delete(Guid id) => _events.TryRemove(id, out _);
}
