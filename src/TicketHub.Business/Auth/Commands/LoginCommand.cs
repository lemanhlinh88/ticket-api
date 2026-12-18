using System.ComponentModel.DataAnnotations;
using AutoMapper;
using MediatR;
using TicketHub.Business.Auth.Models;
using TicketHub.Data.Repositories;

namespace TicketHub.Business.Auth.Commands;

/// <summary>
/// Lệnh đăng nhập. Kết quả là null khi email không tồn tại hoặc mật khẩu sai: hai trường hợp không được phân biệt
/// (cùng một kết quả, cùng thời gian xử lý) để người ngoài không dò được email nào đã đăng ký.
/// </summary>
public class LoginCommand(LoginModel model) : IRequest<TokenDto?>, IValidatableObject
{
    public LoginModel Model { get; } = model;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) => AuthRules.ValidateLogin(Model);

    /// <summary>Xử lý <see cref="LoginCommand"/>.</summary>
    public class Handler(IUserRepository repository, IPasswordHasher passwordHasher, ITokenService tokenService, IMapper mapper)
        : IRequestHandler<LoginCommand, TokenDto?>
    {
        public async Task<TokenDto?> Handle(LoginCommand request, CancellationToken cancellationToken)
        {
            var user = await repository.FindByEmailAsync(AuthRules.NormalizeEmail(request.Model.Email), cancellationToken);

            // Không có tài khoản vẫn phải băm một lần (Verify với hash null) để hai trường hợp tốn thời gian như nhau.
            bool passwordMatches = passwordHasher.Verify(request.Model.Password, user?.PasswordHash);

            if (user is null || !passwordMatches)
            {
                return null;
            }

            IssuedToken token = tokenService.CreateAccessToken(user);

            return new TokenDto
            {
                AccessToken = token.Value,
                ExpiresAt = token.ExpiresAt,
                User = mapper.Map<UserDto>(user)
            };
        }
    }
}