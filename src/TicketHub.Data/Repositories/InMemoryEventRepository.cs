using System.Collections.Concurrent;
using System.Globalization;
using TicketHub.Data.Entities;

namespace TicketHub.Data.Repositories;

/// <summary>Lưu sự kiện trong RAM (B1). Tắt API là mất dữ liệu. B2 sẽ thay bằng EF Core + SQL Server.</summary>
public class InMemoryEventRepository : IEventRepository
{
    // Bỏ qua hoa thường và dấu: "hoi thao" khớp "Hội thảo", "dem nhac" khớp "Đêm nhạc".
    private const CompareOptions SearchOptions = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

    private readonly ConcurrentDictionary<Guid, Event> _events = new();

    public IReadOnlyList<Event> GetAll() =>
        _events.Values.OrderBy(e => e.StartsAt).ToList();

    public IReadOnlyList<Event> Search(string keyword) =>
        _events.Values
            .Where(e => Contains(e.Name, keyword) || Contains(e.Venue, keyword))
            .OrderBy(e => e.StartsAt)
            .ToList();

    public Event? GetById(Guid id) => _events.GetValueOrDefault(id);

    public void Add(Event item) => _events[item.Id] = item;

    public bool Update(Event item)
    {
        if (!_events.ContainsKey(item.Id))
        {
            return false;
        }

        _events[item.Id] = item;
        return true;
    }

    public bool Delete(Guid id) => _events.TryRemove(id, out _);

    private static bool Contains(string text, string keyword) =>
        CultureInfo.InvariantCulture.CompareInfo.IndexOf(text, keyword, SearchOptions) >= 0;
}
