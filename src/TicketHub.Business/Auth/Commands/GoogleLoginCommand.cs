using System.ComponentModel.DataAnnotations;
using AutoMapper;
using MediatR;
using Microsoft.Extensions.Options;
using TicketHub.Business.Auth.Models;
using TicketHub.Data.Entities;
using TicketHub.Data.Persistence.Configurations;
using TicketHub.Data.Repositories;

namespace TicketHub.Business.Auth.Commands;

/// <summary>
/// Đăng nhập bằng Google. Client (trình duyệt) lo phần chuyển hướng sang Google và nhận id_token; API chỉ kiểm tra id_token đó,
/// tìm hoặc tạo tài khoản rồi cấp JWT của chính TicketHub, nên mọi endpoint phía sau dùng chung một loại token.
/// </summary>
public class GoogleLoginCommand(GoogleLoginModel model) : IRequest<GoogleLoginResult>, IValidatableObject
{
    public GoogleLoginModel Model { get; } = model;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) => AuthRules.ValidateGoogleLogin(Model);

    /// <summary>Xử lý <see cref="GoogleLoginCommand"/>.</summary>
    public class Handler(
        IOptions<GoogleOptions> options,
        IGoogleTokenValidator tokenValidator,
        IUserRepository repository,
        ITokenService tokenService,
        IMapper mapper,
        TimeProvider timeProvider) : IRequestHandler<GoogleLoginCommand, GoogleLoginResult>
    {
        public async Task<GoogleLoginResult> Handle(GoogleLoginCommand request, CancellationToken cancellationToken)
        {
            if (!options.Value.Enabled)
            {
                return Failure(GoogleLoginStatus.Disabled);
            }

            ExternalIdentity? identity = await tokenValidator.ValidateAsync(request.Model.IdToken, request.Model.Nonce, cancellationToken);

            if (identity is null || identity.Email.Length > UserConfiguration.EmailMaxLength || identity.Subject.Length > UserConfiguration.GoogleSubjectMaxLength)
            {
                return Failure(GoogleLoginStatus.InvalidToken);
            }

            if (!identity.EmailVerified)
            {
                return Failure(GoogleLoginStatus.EmailNotVerified);
            }

            // Nhận ra người dùng bằng "sub" chứ không bằng email: email có thể đổi ở Google, "sub" thì không.
            User? user = await repository.FindByGoogleSubjectAsync(identity.Subject, cancellationToken)
                ?? await CreateAccountAsync(identity, cancellationToken);

            if (user is null)
            {
                return Failure(GoogleLoginStatus.EmailInUse);
            }

            IssuedToken token = tokenService.CreateAccessToken(user);

            return new GoogleLoginResult
            {
                Status = GoogleLoginStatus.Success,
                Token = new TokenDto { AccessToken = token.Value, ExpiresAt = token.ExpiresAt, User = mapper.Map<UserDto>(user) }
            };
        }

        /// <summary>
        /// Tạo tài khoản Khách cho lần đăng nhập Google đầu tiên. Trả null khi email đã thuộc về tài khoản khác: không tự gộp vào tài khoản
        /// đăng ký bằng mật khẩu, vì email đăng ký chưa được xác minh (kẻ gian có thể đã đăng ký trước bằng email của nạn nhân,
        /// rồi nạn nhân đăng nhập Google sẽ vô tình vào tài khoản mà kẻ gian đã biết mật khẩu).
        /// </summary>
        private async Task<User?> CreateAccountAsync(ExternalIdentity identity, CancellationToken cancellationToken)
        {
            string email = AuthRules.NormalizeEmail(identity.Email);

            var user = new User
            {
                Id = Guid.NewGuid(),
                Email = email,
                DisplayName = ChooseDisplayName(identity.Name, email),
                PasswordHash = null,
                GoogleSubject = identity.Subject,
                Role = UserRole.Customer,
                CreatedAt = timeProvider.GetUtcNow().UtcDateTime
            };

            if (await repository.TryAddAsync(user, cancellationToken))
            {
                return user;
            }

            // Thêm thất bại vì trùng email. Nếu hai lần đăng nhập đầu tiên của cùng một người đến cùng lúc thì request kia đã tạo xong:
            // tìm lại theo "sub" để cả hai cùng thành công.
            return await repository.FindByGoogleSubjectAsync(identity.Subject, cancellationToken);
        }

        private static string ChooseDisplayName(string? name, string email)
        {
            string displayName = string.IsNullOrWhiteSpace(name) ? email[..email.IndexOf('@')] : name.Trim();

            return displayName.Length > UserConfiguration.DisplayNameMaxLength ? displayName[..UserConfiguration.DisplayNameMaxLength] : displayName;
        }

        private static GoogleLoginResult Failure(GoogleLoginStatus status) => new() { Status = status };
    }
}