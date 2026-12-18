using System.ComponentModel.DataAnnotations;
using AutoMapper;
using MediatR;
using TicketHub.Business.Auth.Models;
using TicketHub.Data.Entities;
using TicketHub.Data.Repositories;

namespace TicketHub.Business.Auth.Commands;

/// <summary>Lệnh đăng ký tài khoản. Kết quả là null khi email đã có người dùng. Tài khoản mới luôn là Khách.</summary>
public class RegisterCommand(RegisterModel model) : IRequest<UserDto?>, IValidatableObject
{
    public RegisterModel Model { get; } = model;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) => AuthRules.ValidateRegister(Model);

    /// <summary>Xử lý <see cref="RegisterCommand"/>.</summary>
    public class Handler(IUserRepository repository, IPasswordHasher passwordHasher, IMapper mapper, TimeProvider timeProvider)
        : IRequestHandler<RegisterCommand, UserDto?>
    {
        public async Task<UserDto?> Handle(RegisterCommand request, CancellationToken cancellationToken)
        {
            var user = new User
            {
                Id = Guid.NewGuid(),
                Email = AuthRules.NormalizeEmail(request.Model.Email),
                DisplayName = request.Model.DisplayName.Trim(),
                PasswordHash = passwordHasher.Hash(request.Model.Password),

                // Vai trò không lấy từ client: nếu không, ai cũng tự đăng ký làm Admin được.
                Role = UserRole.Customer,
                CreatedAt = timeProvider.GetUtcNow().UtcDateTime
            };

            bool added = await repository.TryAddAsync(user, cancellationToken);

            return added ? mapper.Map<UserDto>(user) : null;
        }
    }
}