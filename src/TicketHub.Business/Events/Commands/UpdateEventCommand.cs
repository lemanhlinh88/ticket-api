using System.ComponentModel.DataAnnotations;
using AutoMapper;
using MediatR;
using TicketHub.Business.Events.Models;
using TicketHub.Business.Notifications;
using TicketHub.Data.Repositories;

namespace TicketHub.Business.Events.Commands;

/// <summary>Lệnh sửa thông tin một sự kiện. Kết quả là false khi không có sự kiện mang Id này.</summary>
public class UpdateEventCommand(Guid id, UpdateEventModel model) : IRequest<bool>, IValidatableObject
{
    public Guid Id { get; } = id;
    public UpdateEventModel Model { get; } = model;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) => EventRules.Validate(Model);

    /// <summary>Xử lý <see cref="UpdateEventCommand"/>.</summary>
    public class Handler(IEventRepository repository, IMapper mapper, IEventNotifier notifier) : IRequestHandler<UpdateEventCommand, bool>
    {
        public async Task<bool> Handle(UpdateEventCommand request, CancellationToken cancellationToken)
        {
            // Phải nạp sự kiện hiện có trước: AutoMapper.Collection map danh sách hạng vé vào đúng danh sách đang có,
            // nhờ vậy hạng trùng tên giữ nguyên Id, hạng mới được thêm, hạng không còn thì bị bỏ.
            EventDetails? details = await repository.GetByIdAsync(request.Id, cancellationToken);

            if (details is null)
            {
                return false;
            }

            mapper.Map(request.Model, details);

            bool updated = await repository.UpdateAsync(details, cancellationToken);

            if (updated)
            {
                // details đã mang dữ liệu mới sau khi map, kể cả danh sách hạng vé. Sửa không thành công (sự kiện vừa bị xóa) thì không báo.
                await notifier.EventUpdatedAsync(mapper.Map<EventDto>(details), cancellationToken);
            }

            return updated;
        }
    }
}