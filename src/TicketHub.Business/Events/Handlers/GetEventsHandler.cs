using TicketHub.Business.Events.Models;
using TicketHub.Data.Entities;
using TicketHub.Data.Repositories;

namespace TicketHub.Business.Events.Handlers;

/// <summary>Lấy danh sách sự kiện, có thể lọc theo từ khóa (tên hoặc địa điểm).</summary>
public class GetEventsHandler(IEventRepository repository)
{
    public IReadOnlyList<EventDto> Handle(string? search)
    {
        IReadOnlyList<Event> events;

        if (string.IsNullOrWhiteSpace(search))
        {
            // Không có từ khóa: lấy toàn bộ.
            events = repository.GetAll();
        }
        else
        {
            // Có từ khóa: bỏ khoảng trắng hai đầu rồi tìm.
            events = repository.Search(search.Trim());
        }

        return events.Select(EventMapper.ToDto).ToList();
    }
}
