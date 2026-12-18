using Duende.IdentityModel;
using MediatR;
using Microsoft.Extensions.Options;
using TicketHub.Business.Auth.Models;

namespace TicketHub.Business.Auth.Commands;

/// <summary>
/// Xin token theo OAuth 2.0 client credentials (RFC 6749 mục 4.4): một dịch vụ tự chứng minh bằng client_id và client_secret,
/// không có người dùng nào tham gia. Lỗi trả về là mã lỗi OAuth chuẩn trong <see cref="ClientCredentialsResult.Error"/>.
/// </summary>
public class ClientCredentialsTokenCommand(string? grantType, string? clientId, string? clientSecret, string? scope) : IRequest<ClientCredentialsResult>
{
    /// <summary>Chặn secret dài bất thường trước khi băm, giống giới hạn độ dài mật khẩu.</summary>
    private const int ClientSecretMaxLength = 256;

    public string? GrantType { get; } = grantType;
    public string? ClientId { get; } = clientId;
    public string? ClientSecret { get; } = clientSecret;
    public string? Scope { get; } = scope;

    /// <summary>Xử lý <see cref="ClientCredentialsTokenCommand"/>.</summary>
    public class Handler(IOptions<ServiceClientsOptions> options, IPasswordHasher passwordHasher, ITokenService tokenService)
        : IRequestHandler<ClientCredentialsTokenCommand, ClientCredentialsResult>
    {
        public Task<ClientCredentialsResult> Handle(ClientCredentialsTokenCommand request, CancellationToken cancellationToken)
        {
            ServiceClientsOptions settings = options.Value;

            if (string.IsNullOrWhiteSpace(request.GrantType))
            {
                return Task.FromResult(Fail(OidcConstants.TokenErrors.InvalidRequest));
            }

            // Xác thực client trước khi nói gì về grant_type hay scope, để người chưa chứng minh được mình không dò được cấu hình.
            if (!IsKnownClient(request, settings))
            {
                return Task.FromResult(Fail(OidcConstants.TokenErrors.InvalidClient));
            }

            if (request.GrantType != OidcConstants.GrantTypes.ClientCredentials)
            {
                return Task.FromResult(Fail(OidcConstants.TokenErrors.UnsupportedGrantType));
            }

            // Chưa có scope nào: ai gửi scope thì từ chối thay vì lặng lẽ bỏ qua (client tưởng mình đã xin được quyền hẹp hơn).
            if (!string.IsNullOrWhiteSpace(request.Scope))
            {
                return Task.FromResult(Fail(OidcConstants.TokenErrors.InvalidScope));
            }

            IssuedToken token = tokenService.CreateServiceToken(request.ClientId!, TimeSpan.FromMinutes(settings.TokenExpiryMinutes));

            return Task.FromResult(new ClientCredentialsResult
            {
                Token = new OAuthTokenResponse { AccessToken = token.Value, ExpiresIn = (int)TimeSpan.FromMinutes(settings.TokenExpiryMinutes).TotalSeconds }
            });
        }

        private bool IsKnownClient(ClientCredentialsTokenCommand request, ServiceClientsOptions settings)
        {
            ServiceClientOptions? client = string.IsNullOrEmpty(request.ClientId)
                ? null
                : settings.Clients.FirstOrDefault(c => c.ClientId == request.ClientId);

            string secret = request.ClientSecret ?? string.Empty;

            // Luôn băm một lần dù client có tồn tại hay không (hash null vẫn băm một chuỗi giả) để thời gian phản hồi không cho biết client_id có thật hay không.
            bool secretMatches = passwordHasher.Verify(secret.Length <= ClientSecretMaxLength ? secret : string.Empty, client?.SecretHash);

            return client is not null && secretMatches && secret.Length is > 0 and <= ClientSecretMaxLength;
        }

        private static ClientCredentialsResult Fail(string error) => new() { Error = error };
    }
}