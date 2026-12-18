using AutoMapper;
using MediatR;
using TicketHub.Business.Events.Models;
using TicketHub.Data.Repositories;

namespace TicketHub.Business.Events.Queries;

/// <summary>Truy vấn một sự kiện theo Id. Kết quả là null khi không có.</summary>
public class GetEventByIdQuery(Guid id) : IRequest<EventDto?>
{
    public Guid Id { get; } = id;

    /// <summary>Xử lý <see cref="GetEventByIdQuery"/>.</summary>
    public class Handler(IEventRepository repository, IMapper mapper) : IRequestHandler<GetEventByIdQuery, EventDto?>
    {
        public async Task<EventDto?> Handle(GetEventByIdQuery request, CancellationToken cancellationToken)
        {
            EventDetails? details = await repository.GetByIdAsync(request.Id, cancellationToken);

            return details is null ? null : mapper.Map<EventDto>(details);
        }
    }
}