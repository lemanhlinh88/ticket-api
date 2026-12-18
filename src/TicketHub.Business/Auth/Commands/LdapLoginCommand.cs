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
/// Đăng nhập bằng tài khoản công ty (LDAP/Active Directory) dành cho nhân viên ban tổ chức. Thư mục kiểm tra mật khẩu và cho biết người đó
/// thuộc nhóm nào; TicketHub tìm hoặc tạo tài khoản tương ứng rồi cấp JWT của chính nó, nên mọi endpoint phía sau dùng chung một loại token.
/// </summary>
public class LdapLoginCommand(LdapLoginModel model) : IRequest<LdapLoginResult>, IValidatableObject
{
    public LdapLoginModel Model { get; } = model;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) => AuthRules.ValidateLdapLogin(Model);

    /// <summary>Xử lý <see cref="LdapLoginCommand"/>.</summary>
    public class Handler(
        IOptions<LdapOptions> options,
        ILdapDirectory directory,
        IUserRepository repository,
        ITokenService tokenService,
        IMapper mapper,
        TimeProvider timeProvider) : IRequestHandler<LdapLoginCommand, LdapLoginResult>
    {
        public async Task<LdapLoginResult> Handle(LdapLoginCommand request, CancellationToken cancellationToken)
        {
            if (!options.Value.Enabled)
            {
                return Failure(LdapLoginStatus.Disabled);
            }

            DirectoryAuthResult authentication = await directory.AuthenticateAsync(request.Model.Username, request.Model.Password, cancellationToken);

            if (authentication.Status == DirectoryAuthStatus.InvalidCredentials)
            {
                return Failure(LdapLoginStatus.InvalidCredentials);
            }

            DirectoryUser? entry = authentication.User;

            // Thiếu mã định danh nghĩa là thuộc tính Ldap:ExternalIdAttribute cấu hình sai: lỗi phía máy chủ, không phải lỗi của người dùng.
            if (authentication.Status != DirectoryAuthStatus.Authenticated || entry is null || string.IsNullOrWhiteSpace(entry.ExternalId) || entry.ExternalId.Length > UserConfiguration.LdapIdMaxLength)
            {
                return Failure(LdapLoginStatus.DirectoryUnavailable);
            }

            // Không thuộc nhóm nào, hoặc không có email: không thể tạo tài khoản ban tổ chức cho người này.
            if (entry.Role is null || !AuthRules.IsValidEmail(entry.Email))
            {
                return Failure(LdapLoginStatus.NotAuthorized);
            }

            UserRole role = entry.Role.Value;

            User? user = await repository.FindByLdapIdAsync(entry.ExternalId, cancellationToken);

            if (user is null)
            {
                user = await CreateAccountAsync(entry, role, cancellationToken);

                if (user is null)
                {
                    return Failure(LdapLoginStatus.EmailInUse);
                }
            }
            else if (user.Role != role)
            {
                // Với tài khoản công ty, nhóm trong thư mục là nguồn quyền duy nhất: rút người khỏi nhóm thì lần đăng nhập sau họ mất quyền,
                // thêm vào nhóm Admin thì lần sau họ có quyền Admin, không cần ai vào TicketHub sửa tay.
                await repository.UpdateRoleAsync(user.Id, role, cancellationToken);
                user.Role = role;
            }

            IssuedToken token = tokenService.CreateAccessToken(user);

            return new LdapLoginResult
            {
                Status = LdapLoginStatus.Success,
                Token = new TokenDto { AccessToken = token.Value, ExpiresAt = token.ExpiresAt, User = mapper.Map<UserDto>(user) }
            };
        }

        /// <summary>
        /// Tạo tài khoản cho lần đăng nhập công ty đầu tiên. Trả null khi email đã thuộc về tài khoản khác: không tự gộp, vì email của
        /// tài khoản đăng ký bằng mật khẩu chưa được xác minh (cùng lý do với đăng nhập Google).
        /// </summary>
        private async Task<User?> CreateAccountAsync(DirectoryUser entry, UserRole role, CancellationToken cancellationToken)
        {
            string email = AuthRules.NormalizeEmail(entry.Email!);

            var user = new User
            {
                Id = Guid.NewGuid(),
                Email = email,
                DisplayName = AuthRules.ChooseDisplayName(entry.DisplayName, email),
                PasswordHash = null,
                LdapId = entry.ExternalId,
                Role = role,
                CreatedAt = timeProvider.GetUtcNow().UtcDateTime
            };

            if (await repository.TryAddAsync(user, cancellationToken))
            {
                return user;
            }

            // Thêm thất bại vì trùng email hoặc trùng LdapId. Nếu là hai lần đăng nhập đầu tiên của cùng một người đến cùng lúc thì request kia
            // đã tạo xong: tìm lại theo mã định danh để cả hai cùng thành công.
            return await repository.FindByLdapIdAsync(entry.ExternalId, cancellationToken);
        }

        private static LdapLoginResult Failure(LdapLoginStatus status) => new() { Status = status };
    }
}