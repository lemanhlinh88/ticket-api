using TicketHub.Business.Events.Models;
using TicketHub.Data.Repositories;

namespace TicketHub.Business.Events.Handlers;

/// <summary>Sửa toàn bộ thông tin một sự kiện. Trả false khi không có sự kiện mang id này.</summary>
public class UpdateEventHandler(IEventRepository repository)
{
    public bool Handle(Guid id, SaveEventRequest request)
    {
        if (repository.GetById(id) is null)
        {
            return false;
        }
        else
        {
            return repository.Update(EventMapper.ToEntity(id, request));
        }
    }
}
