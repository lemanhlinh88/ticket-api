using System.ComponentModel.DataAnnotations;
using MediatR;
using TicketHub.Business.Events.Models;
using TicketHub.Data.Repositories;

namespace TicketHub.Business.Events.Commands;

/// <summary>Lệnh sửa thông tin một sự kiện. Kết quả là false khi không có sự kiện mang Id này.</summary>
public class UpdateEventCommand(Guid id, UpdateEventModel model) : IRequest<bool>, IValidatableObject
{
    public Guid Id { get; } = id;
    public UpdateEventModel Model { get; } = model;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        EventRules.Validate(Model.Name, Model.StartsAt, Model.Venue, Model.Price);

    /// <summary>Xử lý <see cref="UpdateEventCommand"/>.</summary>
    public class Handler(IEventRepository repository) : IRequestHandler<UpdateEventCommand, bool>
    {
        public async Task<bool> Handle(UpdateEventCommand request, CancellationToken cancellationToken)
        {
            // Repository tự trả false khi không có sự kiện, nên không cần hỏi GetById trước (đỡ một lượt tới SQL Server).
            UpdateEventModel model = request.Model;
            EventDetails details = EventMapper.ToDetails(request.Id, model.Name.Trim(), model.StartsAt, model.Venue.Trim(), model.Price);

            return await repository.UpdateAsync(details, cancellationToken);
        }
    }
}