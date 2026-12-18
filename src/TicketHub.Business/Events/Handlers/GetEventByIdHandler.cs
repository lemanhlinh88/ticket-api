using TicketHub.Business.Events.Models;
using TicketHub.Data.Repositories;

namespace TicketHub.Business.Events.Handlers;

/// <summary>Lấy một sự kiện theo id. Trả null khi không có.</summary>
public class GetEventByIdHandler(IEventRepository repository)
{
    public async Task<EventDto?> HandleAsync(Guid id, CancellationToken cancellationToken = default)
    {
        EventDetails? entity = await repository.GetByIdAsync(id, cancellationToken);

        if (entity is null)
        {
            return null;
        }
        else
        {
            return EventMapper.ToDto(entity);
        }
    }
}