using Microsoft.EntityFrameworkCore;
using TicketHub.Data.Entities;
using TicketHub.Data.Persistence;

namespace TicketHub.Data.Repositories;

/// <summary>
/// Lưu sự kiện trong SQL Server qua EF Core (B2). Các bảng không có khóa ngoại và entity không có navigation,
/// nên việc ghép Event - Venue - TicketType (và giữ toàn vẹn khi ghi, xóa) đều do class này làm bằng truy vấn tường minh.
/// </summary>
public class EfEventRepository(TicketHubDbContext context) : IEventRepository
{
    // Ký tự thoát trong LIKE: để tìm đúng chữ "%", "_" hay "[" mà không bị hiểu là ký tự đại diện.
    private const char LikeEscape = '\\';

    public async Task<IReadOnlyList<EventDetails>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        List<Event> events = await context.Events.AsNoTracking().OrderBy(e => e.StartsAt).ToListAsync(cancellationToken);

        return await AssembleAsync(events, cancellationToken);
    }

    public async Task<IReadOnlyList<EventDetails>> SearchAsync(string keyword, CancellationToken cancellationToken = default)
    {
        string pattern = $"%{EscapeLike(keyword)}%";
        string escape = LikeEscape.ToString();

        // Nối bảng bằng join tường minh (không có navigation). LIKE trên cột có collation CI_AI nên khớp
        // không phân biệt hoa thường và dấu (xem TicketHubDbContext).
        List<Event> events = await (
            from e in context.Events.AsNoTracking()
            join v in context.Venues.AsNoTracking() on e.VenueId equals v.Id
            where EF.Functions.Like(e.Name, pattern, escape) || EF.Functions.Like(v.Name, pattern, escape)
            orderby e.StartsAt
            select e).ToListAsync(cancellationToken);

        return await AssembleAsync(events, cancellationToken);
    }

    public async Task<EventDetails?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        Event? item = await context.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, cancellationToken);

        if (item is null)
        {
            return null;
        }

        return (await AssembleAsync([item], cancellationToken))[0];
    }

    public async Task AddAsync(EventDetails item, CancellationToken cancellationToken = default)
    {
        Venue venue = await FindOrCreateVenueAsync(item.Venue.Name, cancellationToken);

        item.Venue = venue;
        item.Event.VenueId = venue.Id;
        context.Events.Add(item.Event);

        foreach (TicketType ticketType in item.TicketTypes)
        {
            ticketType.EventId = item.Event.Id;
            context.TicketTypes.Add(ticketType);
        }

        // Một lần lưu cho cả ba bảng: EF gói trong một transaction, hỏng giữa chừng thì không ghi gì.
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> UpdateAsync(EventDetails item, CancellationToken cancellationToken = default)
    {
        Event? existing = await context.Events.FirstOrDefaultAsync(e => e.Id == item.Event.Id, cancellationToken);

        if (existing is null)
        {
            return false;
        }

        Venue venue = await FindOrCreateVenueAsync(item.Venue.Name, cancellationToken);

        existing.Name = item.Event.Name;
        existing.Description = item.Event.Description;
        existing.StartsAt = item.Event.StartsAt;
        existing.VenueId = venue.Id;

        List<TicketType> currentTicketTypes = await context.TicketTypes
            .Where(t => t.EventId == existing.Id)
            .ToListAsync(cancellationToken);
        SyncTicketTypes(existing.Id, currentTicketTypes, item.TicketTypes);

        await context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        // CSDL không có khóa ngoại nên không tự xóa dây chuyền: phải xóa hạng vé trước rồi mới xóa sự kiện,
        // gói trong một transaction để không bao giờ còn lại hạng vé mồ côi hay sự kiện mất hạng vé.
        // Có bật tự thử lại khi mất kết nối nên transaction phải chạy qua execution strategy.
        var strategy = context.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

            await context.TicketTypes.Where(t => t.EventId == id).ExecuteDeleteAsync(cancellationToken);
            int deletedEvents = await context.Events.Where(e => e.Id == id).ExecuteDeleteAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            return deletedEvents > 0;
        });
    }

    /// <summary>
    /// Ghép địa điểm và hạng vé vào từng sự kiện bằng đúng hai truy vấn bổ sung cho cả danh sách
    /// (không phải mỗi sự kiện hai truy vấn, tức không bị N+1).
    /// </summary>
    private async Task<IReadOnlyList<EventDetails>> AssembleAsync(List<Event> events, CancellationToken cancellationToken)
    {
        if (events.Count == 0)
        {
            return [];
        }

        List<Guid> venueIds = events.Select(e => e.VenueId).Distinct().ToList();
        List<Guid> eventIds = events.Select(e => e.Id).ToList();

        Dictionary<Guid, Venue> venues = await context.Venues
            .AsNoTracking()
            .Where(v => venueIds.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, cancellationToken);

        ILookup<Guid, TicketType> ticketTypesByEvent = (await context.TicketTypes
                .AsNoTracking()
                .Where(t => eventIds.Contains(t.EventId))
                .OrderBy(t => t.Price).ThenBy(t => t.Name)
                .ToListAsync(cancellationToken))
            .ToLookup(t => t.EventId);

        return events
            .Select(e => new EventDetails
            {
                Event = e,
                // Không có khóa ngoại nên có thể gặp sự kiện trỏ tới địa điểm đã mất: hiện tên rỗng thay vì làm hỏng cả danh sách.
                Venue = venues.GetValueOrDefault(e.VenueId) ?? new Venue { Id = e.VenueId },
                TicketTypes = ticketTypesByEvent[e.Id].ToList()
            })
            .ToList();
    }

    private async Task<Venue> FindOrCreateVenueAsync(string name, CancellationToken cancellationToken)
    {
        // Venues.Name có collation CI_AI nên "nhà hát lớn" và "Nha hat Lon" là cùng một địa điểm.
        Venue? venue = await context.Venues.FirstOrDefaultAsync(v => v.Name == name, cancellationToken);

        if (venue is not null)
        {
            return venue;
        }

        venue = new Venue { Id = Guid.NewGuid(), Name = name };
        context.Venues.Add(venue);
        return venue;
    }

    /// <summary>
    /// Đưa hạng vé trong database về đúng danh sách <paramref name="incoming"/>: hạng khớp thì cập nhật, hạng chưa có thì thêm,
    /// hạng trong database mà danh sách không còn thì xóa. Khớp theo Id trước, không có thì khớp theo tên: tên là duy nhất trong
    /// một sự kiện (chỉ mục duy nhất), nên một lần ghi không bao giờ vừa xóa vừa thêm cùng một tên.
    /// Tầng Business nạp hạng vé hiện có rồi sửa trên đó (AutoMapper.Collection), nên thường các hạng cũ khớp ngay bằng Id.
    /// </summary>
    private void SyncTicketTypes(Guid eventId, List<TicketType> current, IEnumerable<TicketType> incoming)
    {
        var matched = new HashSet<Guid>();

        foreach (TicketType ticketType in incoming)
        {
            TicketType? match =
                current.FirstOrDefault(c => !matched.Contains(c.Id) && c.Id == ticketType.Id)
                ?? current.FirstOrDefault(c => !matched.Contains(c.Id) && string.Equals(c.Name, ticketType.Name, StringComparison.OrdinalIgnoreCase));

            if (match is null)
            {
                context.TicketTypes.Add(new TicketType
                {
                    Id = ticketType.Id == Guid.Empty ? Guid.NewGuid() : ticketType.Id,
                    EventId = eventId,
                    Name = ticketType.Name,
                    Price = ticketType.Price,
                    Quantity = ticketType.Quantity
                });
                continue;
            }

            matched.Add(match.Id);
            match.Name = ticketType.Name;
            match.Price = ticketType.Price;
            match.Quantity = ticketType.Quantity;
        }

        context.TicketTypes.RemoveRange(current.Where(c => !matched.Contains(c.Id)));
    }
    private static string EscapeLike(string keyword) =>
        keyword
            .Replace(LikeEscape.ToString(), $"{LikeEscape}{LikeEscape}")
            .Replace("%", $"{LikeEscape}%")
            .Replace("_", $"{LikeEscape}_")
            .Replace("[", $"{LikeEscape}[");
}