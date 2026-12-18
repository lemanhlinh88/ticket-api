using TicketHub.Business.Events.Models;
using TicketHub.Data.Repositories;

namespace TicketHub.Business.Events.Handlers;

/// <summary>Lấy danh sách sự kiện, có thể lọc theo từ khóa (tên hoặc địa điểm).</summary>
public class GetEventsHandler(IEventRepository repository)
{
    public async Task<IReadOnlyList<EventDto>> HandleAsync(string? search, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<EventDetails> events;

        if (string.IsNullOrWhiteSpace(search))
        {
            // Không có từ khóa: lấy toàn bộ.
            events = await repository.GetAllAsync(cancellationToken);
        }
        else
        {
            // Có từ khóa: bỏ khoảng trắng hai đầu rồi tìm.
            events = await repository.SearchAsync(search.Trim(), cancellationToken);
        }

        return events.Select(EventMapper.ToDto).ToList();
    }
}