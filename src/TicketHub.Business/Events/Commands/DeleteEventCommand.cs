using MediatR;
using TicketHub.Business.Notifications;
using TicketHub.Data.Repositories;

namespace TicketHub.Business.Events.Commands;

/// <summary>Lệnh xóa một sự kiện. Kết quả là false khi không có sự kiện mang Id này.</summary>
public class DeleteEventCommand(Guid id) : IRequest<bool>
{
    public Guid Id { get; } = id;

    /// <summary>Xử lý <see cref="DeleteEventCommand"/>.</summary>
    public class Handler(IEventRepository repository, IEventNotifier notifier) : IRequestHandler<DeleteEventCommand, bool>
    {
        public async Task<bool> Handle(DeleteEventCommand request, CancellationToken cancellationToken)
        {
            bool deleted = await repository.DeleteAsync(request.Id, cancellationToken);

            if (deleted)
            {
                // Không có sự kiện nào bị xóa (Id không tồn tại) thì không có gì để báo.
                await notifier.EventDeletedAsync(request.Id, cancellationToken);
            }

            return deleted;
        }
    }
}