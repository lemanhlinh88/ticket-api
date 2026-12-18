using System.ComponentModel.DataAnnotations;
using MediatR;
using TicketHub.Business.Auth.Models;
using TicketHub.Data.Repositories;

namespace TicketHub.Business.Auth.Commands;

/// <summary>
/// Lệnh đổi vai trò của một người dùng (chỉ Admin được gọi, việc đó do API kiểm tra). Kết quả là false khi không có người dùng mang Id này.
/// Không cho tự đổi vai trò của chính mình: Admin duy nhất tự hạ quyền sẽ làm hệ thống không còn ai quản trị được.
/// </summary>
public class UpdateUserRoleCommand(Guid id, UpdateUserRoleModel model, Guid actingUserId) : IRequest<bool>, IValidatableObject
{
    public Guid Id { get; } = id;
    public UpdateUserRoleModel Model { get; } = model;

    /// <summary>Người đang thực hiện thao tác, lấy từ token chứ không từ dữ liệu client gửi.</summary>
    public Guid ActingUserId { get; } = actingUserId;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        foreach (ValidationResult error in AuthRules.ValidateRole(Model.Role, nameof(UpdateUserRoleModel.Role)))
        {
            yield return error;
        }

        if (Id == ActingUserId)
        {
            yield return new ValidationResult("Bạn không thể đổi vai trò của chính mình.", [nameof(Id)]);
        }
    }

    /// <summary>Xử lý <see cref="UpdateUserRoleCommand"/>.</summary>
    public class Handler(IUserRepository repository) : IRequestHandler<UpdateUserRoleCommand, bool>
    {
        public Task<bool> Handle(UpdateUserRoleCommand request, CancellationToken cancellationToken)
        {
            // Validation đã chạy trước handler nên vai trò chắc chắn hợp lệ.
            AuthRules.TryParseRole(request.Model.Role, out var role);

            return repository.UpdateRoleAsync(request.Id, role, cancellationToken);
        }
    }
}