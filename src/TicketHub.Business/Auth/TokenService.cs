using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using TicketHub.Data.Entities;

namespace TicketHub.Business.Auth;

/// <summary>Token vừa cấp và thời điểm hết hạn của nó (UTC).</summary>
public class IssuedToken(string value, DateTime expiresAt)
{
    public string Value { get; } = value;
    public DateTime ExpiresAt { get; } = expiresAt;
}

/// <summary>Cấp token truy cập cho một người dùng đã xác thực.</summary>
public interface ITokenService
{
    IssuedToken CreateAccessToken(User user);

    /// <summary>Cấp token cho một dịch vụ (client credentials): có vai trò Service và mã client, không có email hay tên.</summary>
    IssuedToken CreateServiceToken(string clientId, TimeSpan lifetime);
}

/// <summary>
/// Cấp JWT ký bằng HMAC-SHA256. Token chứa sẵn id, email, tên và vai trò nên API kiểm tra quyền chỉ bằng cách đọc token,
/// không phải hỏi database ở mỗi request. Đổi lại, đổi vai trò của một người chỉ có hiệu lực ở lần đăng nhập sau (khi token cũ hết hạn).
/// </summary>
public class JwtTokenService(IOptions<JwtOptions> options, TimeProvider timeProvider) : ITokenService
{
    public IssuedToken CreateAccessToken(User user) => Create(
        TimeSpan.FromMinutes(options.Value.ExpiryMinutes),
        [
            new Claim(AuthClaims.Subject, user.Id.ToString()),
            new Claim(AuthClaims.Email, user.Email),
            new Claim(AuthClaims.Name, user.DisplayName),
            new Claim(AuthClaims.Role, user.Role.ToString())
        ]);

    public IssuedToken CreateServiceToken(string clientId, TimeSpan lifetime) => Create(
        lifetime,
        [
            new Claim(AuthClaims.Subject, clientId),
            new Claim(AuthClaims.ClientId, clientId),
            new Claim(AuthClaims.Role, AuthRoles.Service)
        ]);

    private IssuedToken Create(TimeSpan lifetime, IEnumerable<Claim> identityClaims)
    {
        JwtOptions settings = options.Value;
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        DateTime expiresAt = now.Add(lifetime);

        // Mỗi token có jti riêng để phân biệt từng lần cấp (chuẩn bị cho việc thu hồi sau này).
        Claim[] claims = [..identityClaims, new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())];

        var token = new JwtSecurityToken(
            settings.Issuer,
            settings.Audience,
            claims,
            notBefore: now,
            expires: expiresAt,
            signingCredentials: new SigningCredentials(settings.CreateSecurityKey(), SecurityAlgorithms.HmacSha256));

        return new IssuedToken(new JwtSecurityTokenHandler().WriteToken(token), expiresAt);
    }
}