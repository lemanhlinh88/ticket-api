using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using TicketHub.Business.Auth.Models;
using TicketHub.Data.Entities;
using TicketHub.Data.Repositories;

namespace TicketHub.UnitTests;

/// <summary>
/// Dựng một API bật đăng nhập Google, chỉ thay phần tải khóa công khai từ mạng bằng "Google giả" (cặp khóa RSA của test).
/// Toàn bộ phần còn lại chạy thật: kiểm tra id_token, tìm hoặc tạo tài khoản, cấp JWT, phân quyền.
/// </summary>
public sealed class GoogleApiFixture : IDisposable
{
    private readonly TicketHubApiFactory _baseFactory = new();

    public GoogleApiFixture()
    {
        Google = new FakeGoogle();
        Api = _baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Google:Enabled", "true");
            builder.UseSetting("Google:ClientId", FakeGoogle.ClientId);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IConfigurationManager<OpenIdConnectConfiguration>>();
                services.AddSingleton<IConfigurationManager<OpenIdConnectConfiguration>>(Google.Manager());
            });
        });
    }

    public FakeGoogle Google { get; }

    public WebApplicationFactory<Program> Api { get; }

    public void Dispose()
    {
        Api.Dispose();
        _baseFactory.Dispose();
        Google.Dispose();
    }
}

public class GoogleApiTests(GoogleApiFixture fixture, TicketHubApiFactory defaultFactory) : IClassFixture<GoogleApiFixture>, IClassFixture<TicketHubApiFactory>
{
    private const string Base = "/api/v1";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static string NewEmail() => $"google.{Guid.NewGuid():N}@example.com";

    private static string NewSubject() => Guid.NewGuid().ToString("N");

    private Task<HttpResponseMessage> LoginAsync(string idToken, string? nonce = null, WebApplicationFactory<Program>? api = null) =>
        (api ?? fixture.Api).CreateClient().PostAsJsonAsync($"{Base}/auth/google", new { idToken, nonce }, Json);

    private async Task<TokenDto> SuccessfulLoginAsync(string subject, string email, string? name = "Người Google")
    {
        var response = await LoginAsync(fixture.Google.IdToken(subject: subject, email: email, name: name));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await response.Content.ReadFromJsonAsync<TokenDto>(Json))!;
    }

    private HttpClient WithToken(string token)
    {
        var client = fixture.Api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return client;
    }

    // ---- Đang tắt ----

    [Fact]
    public async Task When_google_login_is_off_the_endpoint_is_404()
    {
        var response = await LoginAsync(fixture.Google.IdToken(), api: defaultFactory);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---- Đăng nhập lần đầu và các lần sau ----

    [Fact]
    public async Task A_first_login_creates_a_customer_and_returns_a_working_token()
    {
        string email = NewEmail();

        var token = await SuccessfulLoginAsync(NewSubject(), email);

        Assert.Equal(("Bearer", email, "Người Google", "Customer"), (token.TokenType, token.User.Email, token.User.DisplayName, token.User.Role));
        var me = await WithToken(token.AccessToken).GetAsync($"{Base}/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Equal(token.User.Id, (await me.Content.ReadFromJsonAsync<UserDto>(Json))!.Id);
    }

    [Fact]
    public async Task Logging_in_again_with_the_same_google_account_returns_the_same_user()
    {
        string subject = NewSubject();
        var first = await SuccessfulLoginAsync(subject, NewEmail());

        var second = await SuccessfulLoginAsync(subject, first.User.Email);

        Assert.Equal(first.User.Id, second.User.Id);
    }

    [Fact]
    public async Task The_token_is_a_normal_ticket_hub_token_so_a_google_customer_cannot_create_events()
    {
        var token = await SuccessfulLoginAsync(NewSubject(), NewEmail());

        var response = await WithToken(token.AccessToken).PostAsJsonAsync($"{Base}/events", new { name = "Sự kiện", startsAt = "2027-01-15T19:30:00", venue = "Nhà hát", price = 1 }, Json);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task A_google_only_account_cannot_log_in_with_a_password()
    {
        string email = NewEmail();
        await SuccessfulLoginAsync(NewSubject(), email);

        var response = await fixture.Api.CreateClient().PostAsJsonAsync($"{Base}/auth/login", new { email, password = "MatKhau-Doan-1" }, Json);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Changing_the_email_at_google_keeps_the_same_account_and_its_old_email()
    {
        string subject = NewSubject();
        string oldEmail = NewEmail();
        var first = await SuccessfulLoginAsync(subject, oldEmail);

        var second = await SuccessfulLoginAsync(subject, NewEmail());

        Assert.Equal((first.User.Id, oldEmail), (second.User.Id, second.User.Email));
    }

    [Fact]
    public async Task A_role_change_by_an_admin_shows_in_the_next_google_login()
    {
        string subject = NewSubject();
        string email = NewEmail();
        var first = await SuccessfulLoginAsync(subject, email);
        using (var scope = fixture.Api.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IUserRepository>().UpdateRoleAsync(first.User.Id, UserRole.Organizer);
        }

        var second = await SuccessfulLoginAsync(subject, email);

        Assert.Equal("Organizer", second.User.Role);
    }

    // ---- Bị từ chối ----

    [Fact]
    public async Task An_email_registered_with_a_password_is_409_and_that_account_stays_untouched()
    {
        string email = NewEmail();
        var register = await fixture.Api.CreateClient().PostAsJsonAsync($"{Base}/auth/register", new { email, password = "MatKhau-Manh-1", displayName = "Chủ thật" }, Json);
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);

        var google = await LoginAsync(fixture.Google.IdToken(subject: NewSubject(), email: email));

        Assert.Equal(HttpStatusCode.Conflict, google.StatusCode);
        var passwordLogin = await fixture.Api.CreateClient().PostAsJsonAsync($"{Base}/auth/login", new { email, password = "MatKhau-Manh-1" }, Json);
        Assert.Equal(HttpStatusCode.OK, passwordLogin.StatusCode);
    }

    [Fact]
    public async Task An_unverified_google_email_is_403()
    {
        var response = await LoginAsync(fixture.Google.IdToken(subject: NewSubject(), email: NewEmail(), emailVerified: false));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task A_token_for_another_application_is_401()
    {
        var response = await LoginAsync(fixture.Google.IdToken(audience: "ung-dung-khac.apps.googleusercontent.com"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_token_signed_by_someone_else_is_401()
    {
        using var attacker = new FakeGoogle(fixture.Google.KeyId);

        var response = await LoginAsync(fixture.Google.IdToken(credentials: attacker.SigningCredentials));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task An_expired_token_is_401()
    {
        var response = await LoginAsync(fixture.Google.IdToken(startedAgo: TimeSpan.FromHours(3), validFor: TimeSpan.FromHours(1)));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Garbage_instead_of_a_token_is_401()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync("khong-phai-token")).StatusCode);
    }

    [Fact]
    public async Task A_missing_or_oversized_token_is_400_before_any_validation()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await LoginAsync("")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await LoginAsync(new string('x', 9000))).StatusCode);
    }

    [Fact]
    public async Task The_nonce_must_match_when_the_client_sends_one()
    {
        string idToken = fixture.Google.IdToken(subject: NewSubject(), email: NewEmail(), nonce: "so-dung-mot-lan");

        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(idToken, nonce: "so-khac")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(idToken, nonce: "so-dung-mot-lan")).StatusCode);
    }

    [Fact]
    public async Task A_rejected_login_creates_no_account()
    {
        string email = NewEmail();

        await LoginAsync(fixture.Google.IdToken(subject: NewSubject(), email: email, audience: "ung-dung-khac"));

        using var scope = fixture.Api.Services.CreateScope();
        Assert.Null(await scope.ServiceProvider.GetRequiredService<IUserRepository>().FindByEmailAsync(email));
    }
}