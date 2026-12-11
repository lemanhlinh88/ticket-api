using TicketHub.Business.Events.Models;
using TicketHub.Data.Entities;
using TicketHub.Data.Repositories;

namespace TicketHub.Business.Events.Handlers;

/// <summary>Lấy một sự kiện theo id. Trả null khi không có.</summary>
public class GetEventByIdHandler(IEventRepository repository)
{
    public EventDto? Handle(Guid id)
    {
        Event? entity = repository.GetById(id);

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
