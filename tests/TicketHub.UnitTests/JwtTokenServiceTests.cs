using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using TicketHub.Business.Auth;
using TicketHub.Data.Entities;

namespace TicketHub.UnitTests;

/// <summary>
/// Cấp và kiểm tra JWT. Phần kiểm tra dùng đúng <see cref="JwtOptions.CreateValidationParameters"/> như middleware của API,
/// nên các test "token này bị từ chối" cũng là bảo đảm cho API thật.
/// </summary>
public class JwtTokenServiceTests
{
    private static readonly JwtOptions Settings = new()
    {
        Issuer = TestConfiguration.FakeIssuer,
        Audience = TestConfiguration.FakeAudience,
        SigningKey = TestConfiguration.FakeJwtSigningKey,
        ExpiryMinutes = 30
    };

    private static readonly User Organizer = new()
    {
        Id = Guid.Parse("11111111-1111-1111-1111-111111111111"),
        Email = "ban.to.chuc@example.com",
        DisplayName = "Ban tổ chức",
        Role = UserRole.Organizer
    };

    // Trình kiểm tra thật đọc giờ hệ thống, nên token "đúng hạn" phải được cấp quanh giờ thật.
    private static JwtTokenService ServiceAt(DateTimeOffset now) => new(Options.Create(Settings), new FixedTimeProvider(now));

    private static ClaimsPrincipal Validate(string token, TokenValidationParameters? parameters = null) =>
        new JwtSecurityTokenHandler { MapInboundClaims = false }.ValidateToken(token, parameters ?? Settings.CreateValidationParameters(), out _);

    private static JwtSecurityToken Read(string token) => new JwtSecurityTokenHandler().ReadJwtToken(token);

    /// <summary>Dựng token tùy ý (khóa, issuer, thuật toán, hạn do test chọn) để thử các cách giả mạo.</summary>
    private static string Forge(
        string? key = null, string? issuer = null, string? audience = null,
        string algorithm = SecurityAlgorithms.HmacSha256, TimeSpan? lifetime = null, DateTime? issuedAt = null)
    {
        DateTime now = issuedAt ?? DateTime.UtcNow;
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key ?? Settings.SigningKey)), algorithm);
        var token = new JwtSecurityToken(
            issuer ?? Settings.Issuer,
            audience ?? Settings.Audience,
            [new Claim(AuthClaims.Subject, Organizer.Id.ToString()), new Claim(AuthClaims.Role, AuthRoles.Admin)],
            now.AddMinutes(-1),
            now.Add(lifetime ?? TimeSpan.FromMinutes(30)),
            credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    // ---- Nội dung token ----

    [Fact]
    public void Token_carries_the_user_id_email_name_and_role()
    {
        var issued = ServiceAt(DateTimeOffset.UtcNow).CreateAccessToken(Organizer);

        var claims = Read(issued.Value).Claims.ToDictionary(c => c.Type, c => c.Value);
        Assert.Equal(Organizer.Id.ToString(), claims[AuthClaims.Subject]);
        Assert.Equal(Organizer.Email, claims[AuthClaims.Email]);
        Assert.Equal(Organizer.DisplayName, claims[AuthClaims.Name]);
        Assert.Equal("Organizer", claims[AuthClaims.Role]);
    }

    [Fact]
    public void Token_never_carries_the_password_hash()
    {
        var user = new User { Id = Guid.NewGuid(), Email = "a@b.vn", DisplayName = "A", PasswordHash = "$2a$04$daybichuoibam", Role = UserRole.Customer };

        var issued = ServiceAt(DateTimeOffset.UtcNow).CreateAccessToken(user);

        Assert.DoesNotContain("daybichuoibam", Encoding.UTF8.GetString(Base64UrlEncoder.DecodeBytes(issued.Value.Split('.')[1])));
    }

    [Fact]
    public void Token_expires_after_the_configured_number_of_minutes()
    {
        var now = new DateTimeOffset(2027, 3, 1, 8, 0, 0, TimeSpan.Zero);

        var issued = ServiceAt(now).CreateAccessToken(Organizer);

        Assert.Equal(now.UtcDateTime.AddMinutes(30), issued.ExpiresAt);
        Assert.Equal(issued.ExpiresAt, Read(issued.Value).ValidTo);
    }

    [Fact]
    public void Token_names_the_configured_issuer_and_audience()
    {
        var jwt = Read(ServiceAt(DateTimeOffset.UtcNow).CreateAccessToken(Organizer).Value);

        Assert.Equal((Settings.Issuer, Settings.Audience), (jwt.Issuer, jwt.Audiences.Single()));
    }

    [Fact]
    public void Every_token_has_its_own_unique_id()
    {
        var service = ServiceAt(DateTimeOffset.UtcNow);

        Assert.NotEqual(service.CreateAccessToken(Organizer).Value, service.CreateAccessToken(Organizer).Value);
    }

    [Fact]
    public void Token_is_signed_with_HS256()
    {
        Assert.Equal(SecurityAlgorithms.HmacSha256, Read(ServiceAt(DateTimeOffset.UtcNow).CreateAccessToken(Organizer).Value).Header.Alg);
    }

    // ---- Token hợp lệ ----

    [Fact]
    public void Issued_token_passes_validation_and_exposes_the_role_and_name()
    {
        var principal = Validate(ServiceAt(DateTimeOffset.UtcNow).CreateAccessToken(Organizer).Value);

        Assert.True(principal.IsInRole(AuthRoles.Organizer));
        Assert.False(principal.IsInRole(AuthRoles.Admin));
        Assert.Equal(Organizer.DisplayName, principal.Identity?.Name);
        Assert.Equal(Organizer.Id.ToString(), principal.FindFirstValue(AuthClaims.Subject));
    }

    [Fact]
    public void Token_that_expired_a_few_seconds_ago_is_still_accepted_within_the_clock_skew()
    {
        // Hai máy có đồng hồ lệch nhau vài giây là chuyện thường; 30 giây là mức chấp nhận.
        var token = Forge(issuedAt: DateTime.UtcNow.AddMinutes(-30).AddSeconds(-10));

        Assert.NotNull(Validate(token));
    }

    // ---- Token bị từ chối ----

    [Fact]
    public void Expired_token_is_rejected()
    {
        var token = Forge(lifetime: TimeSpan.FromMinutes(30), issuedAt: DateTime.UtcNow.AddHours(-2));

        Assert.Throws<SecurityTokenExpiredException>(() => Validate(token));
    }

    [Fact]
    public void Token_that_is_not_valid_yet_is_rejected()
    {
        var token = Forge(issuedAt: DateTime.UtcNow.AddHours(2));

        Assert.Throws<SecurityTokenNotYetValidException>(() => Validate(token));
    }

    [Fact]
    public void Token_signed_with_another_key_is_rejected()
    {
        var token = Forge(key: "mot-khoa-khac-hoan-toan-0123456789-abcdef");

        Assert.Throws<SecurityTokenSignatureKeyNotFoundException>(() => Validate(token));
    }

    [Fact]
    public void Token_from_another_issuer_is_rejected()
    {
        Assert.Throws<SecurityTokenInvalidIssuerException>(() => Validate(Forge(issuer: "NguoiLa")));
    }

    [Fact]
    public void Token_for_another_audience_is_rejected()
    {
        Assert.Throws<SecurityTokenInvalidAudienceException>(() => Validate(Forge(audience: "UngDungKhac")));
    }

    [Fact]
    public void Token_with_a_tampered_payload_is_rejected()
    {
        // Sửa vai trò trong phần nội dung nhưng giữ nguyên chữ ký cũ: chữ ký không còn khớp.
        var parts = ServiceAt(DateTimeOffset.UtcNow).CreateAccessToken(Organizer).Value.Split('.');
        var payload = Encoding.UTF8.GetString(Base64UrlEncoder.DecodeBytes(parts[1])).Replace("Organizer", "Admin");
        var tampered = $"{parts[0]}.{Base64UrlEncoder.Encode(payload)}.{parts[2]}";

        Assert.ThrowsAny<SecurityTokenException>(() => Validate(tampered));
    }

    [Fact]
    public void Token_without_a_signature_is_rejected()
    {
        // Kiểu tấn công "alg: none": tự khai là không cần chữ ký.
        var header = Base64UrlEncoder.Encode("{\"alg\":\"none\",\"typ\":\"JWT\"}");
        var payload = Base64UrlEncoder.Encode(
            $"{{\"sub\":\"{Organizer.Id}\",\"role\":\"Admin\",\"iss\":\"{Settings.Issuer}\",\"aud\":\"{Settings.Audience}\",\"exp\":{DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()}}}");

        Assert.ThrowsAny<SecurityTokenException>(() => Validate($"{header}.{payload}."));
    }

    [Fact]
    public void Token_signed_with_a_different_algorithm_is_rejected_even_with_the_right_key()
    {
        // Thuật toán bị ghim vào HS256, nên token tự chọn HS512 (dù đúng khóa) cũng không được nhận.
        var token = Forge(algorithm: SecurityAlgorithms.HmacSha512);

        Assert.ThrowsAny<SecurityTokenException>(() => Validate(token));
    }

    [Theory]
    [InlineData("")]
    [InlineData("khong-phai-token")]
    [InlineData("a.b.c")]
    public void Garbage_is_rejected(string garbage)
    {
        Assert.ThrowsAny<Exception>(() => Validate(garbage));
    }

    // ---- Token dịch vụ (client credentials, B8) ----

    private static string ServiceToken(DateTimeOffset now, TimeSpan? lifetime = null) =>
        ServiceAt(now).CreateServiceToken("dich-vu-bao-cao", lifetime ?? TimeSpan.FromMinutes(15)).Value;

    [Fact]
    public void A_service_token_carries_the_client_id_and_the_service_role_but_no_person_data()
    {
        var token = Read(ServiceToken(DateTimeOffset.UtcNow));

        Assert.Equal(("dich-vu-bao-cao", "dich-vu-bao-cao", AuthRoles.Service), (token.Subject, token.Claims.Single(c => c.Type == AuthClaims.ClientId).Value, token.Claims.Single(c => c.Type == AuthClaims.Role).Value));
        Assert.DoesNotContain(token.Claims, c => c.Type is AuthClaims.Email or AuthClaims.Name);
    }

    [Fact]
    public void A_service_token_lives_for_the_requested_lifetime_not_the_user_lifetime()
    {
        var now = DateTimeOffset.UtcNow;

        var issued = ServiceAt(now).CreateServiceToken("dich-vu-bao-cao", TimeSpan.FromMinutes(5));

        Assert.Equal(now.UtcDateTime.AddMinutes(5), issued.ExpiresAt);
        Assert.Equal(issued.ExpiresAt, Read(issued.Value).ValidTo, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void A_service_token_passes_the_same_validation_as_a_user_token_and_has_the_service_role()
    {
        var principal = Validate(ServiceToken(DateTimeOffset.UtcNow));

        Assert.True(principal.IsInRole(AuthRoles.Service));
        Assert.False(principal.IsInRole(AuthRoles.Admin));
    }

    [Fact]
    public void An_expired_service_token_is_rejected()
    {
        string expired = ServiceToken(DateTimeOffset.UtcNow.AddHours(-1), TimeSpan.FromMinutes(15));

        Assert.Throws<SecurityTokenExpiredException>(() => Validate(expired));
    }

    [Fact]
    public void Two_service_tokens_for_the_same_client_are_different()
    {
        var now = DateTimeOffset.UtcNow;

        Assert.NotEqual(ServiceToken(now), ServiceToken(now));
    }
}
