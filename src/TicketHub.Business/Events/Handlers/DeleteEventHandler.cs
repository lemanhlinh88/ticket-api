using TicketHub.Data.Repositories;

namespace TicketHub.Business.Events.Handlers;

/// <summary>Xóa một sự kiện. Trả false khi không có sự kiện mang id này.</summary>
public class DeleteEventHandler(IEventRepository repository)
{
    public bool Handle(Guid id) => repository.Delete(id);
}
