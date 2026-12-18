using TicketHub.Business.Events.Models;
using TicketHub.Data.Repositories;

namespace TicketHub.Business.Events.Handlers;

/// <summary>Tạo sự kiện mới. Id do server sinh, client không được tự chọn.</summary>
public class CreateEventHandler(IEventRepository repository)
{
    public async Task<EventDto> HandleAsync(SaveEventRequest request, CancellationToken cancellationToken = default)
    {
        EventDetails entity = EventMapper.ToDetails(Guid.NewGuid(), request);

        await repository.AddAsync(entity, cancellationToken);

        return EventMapper.ToDto(entity);
    }
}