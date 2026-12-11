using TicketHub.Business.Events.Models;
using TicketHub.Data.Entities;
using TicketHub.Data.Repositories;

namespace TicketHub.Business.Events.Handlers;

/// <summary>Tạo sự kiện mới. Id do server sinh, client không được tự chọn.</summary>
public class CreateEventHandler(IEventRepository repository)
{
    public EventDto Handle(SaveEventRequest request)
    {
        Event entity = EventMapper.ToEntity(Guid.NewGuid(), request);

        repository.Add(entity);

        return EventMapper.ToDto(entity);
    }
}
