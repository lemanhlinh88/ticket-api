using System.ComponentModel.DataAnnotations;
using AutoMapper;
using MediatR;
using TicketHub.Business.Events.Models;
using TicketHub.Business.Notifications;
using TicketHub.Data.Repositories;

namespace TicketHub.Business.Events.Commands;

/// <summary>Lệnh tạo sự kiện mới (CQRS: lệnh làm thay đổi dữ liệu). Trả về sự kiện vừa tạo, kèm Id do server sinh.</summary>
public class CreateEventCommand(CreateEventModel model) : IRequest<EventDto>, IValidatableObject
{
    public CreateEventModel Model { get; } = model;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) => EventRules.Validate(Model);

    /// <summary>Xử lý <see cref="CreateEventCommand"/>. Id do server sinh, client không được tự chọn.</summary>
    public class Handler(IEventRepository repository, IMapper mapper, IEventNotifier notifier) : IRequestHandler<CreateEventCommand, EventDto>
    {
        public async Task<EventDto> Handle(CreateEventCommand request, CancellationToken cancellationToken)
        {
            EventDetails details = mapper.Map<EventDetails>(request.Model);

            await repository.AddAsync(details, cancellationToken);

            EventDto created = mapper.Map<EventDto>(details);

            // Báo webhook sau khi đã lưu. Notifier không ném lỗi nên webhook hỏng không làm hỏng việc tạo sự kiện.
            // Gọi trực tiếp trong request nên cộng thêm tối đa Webhook:TimeoutSeconds; B23 (RabbitMQ) sẽ đưa việc này ra ngoài request.
            await notifier.EventCreatedAsync(created, cancellationToken);

            return created;
        }
    }
}