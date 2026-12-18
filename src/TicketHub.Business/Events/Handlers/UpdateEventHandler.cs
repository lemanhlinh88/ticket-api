using TicketHub.Business.Events.Models;
using TicketHub.Data.Repositories;

namespace TicketHub.Business.Events.Handlers;

/// <summary>Sửa thông tin một sự kiện. Trả false khi không có sự kiện mang id này.</summary>
public class UpdateEventHandler(IEventRepository repository)
{
    public async Task<bool> HandleAsync(Guid id, SaveEventRequest request, CancellationToken cancellationToken = default)
    {
        // Repository tự trả false khi không có sự kiện, nên không cần hỏi GetById trước (đỡ một lượt tới SQL Server).
        return await repository.UpdateAsync(EventMapper.ToDetails(id, request), cancellationToken);
    }
}