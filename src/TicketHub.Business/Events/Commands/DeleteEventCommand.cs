using MediatR;
using TicketHub.Data.Repositories;

namespace TicketHub.Business.Events.Commands;

/// <summary>Lệnh xóa một sự kiện. Kết quả là false khi không có sự kiện mang Id này.</summary>
public class DeleteEventCommand(Guid id) : IRequest<bool>
{
    public Guid Id { get; } = id;

    /// <summary>Xử lý <see cref="DeleteEventCommand"/>.</summary>
    public class Handler(IEventRepository repository) : IRequestHandler<DeleteEventCommand, bool>
    {
        public Task<bool> Handle(DeleteEventCommand request, CancellationToken cancellationToken) =>
            repository.DeleteAsync(request.Id, cancellationToken);
    }
}