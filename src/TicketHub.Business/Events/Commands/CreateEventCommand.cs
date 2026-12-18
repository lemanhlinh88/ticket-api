using System.ComponentModel.DataAnnotations;
using MediatR;
using TicketHub.Business.Events.Models;
using TicketHub.Data.Repositories;

namespace TicketHub.Business.Events.Commands;

/// <summary>Lệnh tạo sự kiện mới (CQRS: lệnh làm thay đổi dữ liệu). Trả về sự kiện vừa tạo, kèm Id do server sinh.</summary>
public class CreateEventCommand(CreateEventModel model) : IRequest<EventDto>, IValidatableObject
{
    public CreateEventModel Model { get; } = model;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        EventRules.Validate(Model.Name, Model.StartsAt, Model.Venue, Model.Price);

    /// <summary>Xử lý <see cref="CreateEventCommand"/>. Id do server sinh, client không được tự chọn.</summary>
    public class Handler(IEventRepository repository) : IRequestHandler<CreateEventCommand, EventDto>
    {
        public async Task<EventDto> Handle(CreateEventCommand request, CancellationToken cancellationToken)
        {
            CreateEventModel model = request.Model;
            EventDetails details = EventMapper.ToDetails(Guid.NewGuid(), model.Name.Trim(), model.StartsAt, model.Venue.Trim(), model.Price);

            await repository.AddAsync(details, cancellationToken);

            return EventMapper.ToDto(details);
        }
    }
}