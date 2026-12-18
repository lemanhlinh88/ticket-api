using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TicketHub.Business.Auth;
using TicketHub.Business.Auth.Models;
using TicketHub.Data.Entities;
using TicketHub.Data.Repositories;

namespace TicketHub.UnitTests;

/// <summary>Thư mục giả: test đặt trước câu trả lời cho từng lần đăng nhập, còn cả chuỗi API phía sau chạy thật.</summary>
public sealed class StubDirectory : ILdapDirectory
{
    public Func<string, string, DirectoryAuthResult> Answer { get; set; } = (_, _) => new DirectoryAuthResult { Status = DirectoryAuthStatus.InvalidCredentials };

    public Task<DirectoryAuthResult> AuthenticateAsync(string username, string password, CancellationToken cancellationToken) =>
        Task.FromResult(Answer(username, password));
}

public sealed class LdapApiFixture : IDisposable
{
    private readonly TicketHubApiFactory _baseFactory = new();

    public LdapApiFixture()
    {
        Api = _baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Ldap:Enabled", "true");
            builder.UseSetting("Ldap:Host", "localhost");
            builder.UseSetting("Ldap:Security", "None");
            builder.UseSetting("Ldap:UserSearchBase", "ou=people,dc=congty,dc=vn");
            builder.UseSetting("Ldap:OrganizerGroupDn", "cn=organizers,dc=congty,dc=vn");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<ILdapDirectory>();
                services.AddSingleton<ILdapDirectory>(Directory);
            });
        });
    }

    public StubDirectory Directory { get; } = new();

    public WebApplicationFactory<Program> Api { get; }

    public void Dispose()
    {
        Api.Dispose();
        _baseFactory.Dispose();
    }
}

public class LdapApiTests(LdapApiFixture fixture, TicketHubApiFactory defaultFactory) : IClassFixture<LdapApiFixture>, IClassFixture<TicketHubApiFactory>
{
    private const string Base = "/api/v1";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static string NewEmail() => $"nv.{Guid.NewGuid():N}@congty.vn";

    private static DirectoryAuthResult Person(string externalId, string email, UserRole? role = UserRole.Organizer, string name = "Nhân Viên") => new()
    {
        Status = DirectoryAuthStatus.Authenticated,
        User = new DirectoryUser { ExternalId = externalId, Email = email, DisplayName = name, Role = role }
    };

    private static DirectoryAuthResult Answer(DirectoryAuthStatus status) => new() { Status = status };

    private Task<HttpResponseMessage> LoginAsync(string username = "an", string password = "mat-khau-1", WebApplicationFactory<Program>? api = null) =>
        (api ?? fixture.Api).CreateClient().PostAsJsonAsync($"{Base}/auth/ldap", new { username, password }, Json);

    private async Task<TokenDto> SuccessfulLoginAsync(string externalId, string email, UserRole? role = UserRole.Organizer)
    {
        fixture.Directory.Answer = (_, _) => Person(externalId, email, role);
        var response = await LoginAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await response.Content.ReadFromJsonAsync<TokenDto>(Json))!;
    }

    private HttpClient WithToken(string token)
    {
        var client = fixture.Api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return client;
    }

    [Fact]
    public async Task When_the_feature_is_off_the_endpoint_is_404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await LoginAsync(api: defaultFactory)).StatusCode);
    }

    [Fact]
    public async Task An_organizer_logs_in_and_the_token_works_everywhere_an_organizer_token_should()
    {
        string email = NewEmail();

        var token = await SuccessfulLoginAsync(Guid.NewGuid().ToString(), email);

        Assert.Equal(("Bearer", email, "Organizer"), (token.TokenType, token.User.Email, token.User.Role));
        Assert.Equal(HttpStatusCode.OK, (await WithToken(token.AccessToken).GetAsync($"{Base}/auth/me")).StatusCode);
        var created = await WithToken(token.AccessToken).PostAsJsonAsync($"{Base}/events", new { name = "Sự kiện công ty", startsAt = "2027-01-15T19:30:00", venue = "Nhà hát", price = 1 }, Json);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    }

    [Fact]
    public async Task A_member_of_the_admin_group_logs_in_as_admin()
    {
        var token = await SuccessfulLoginAsync(Guid.NewGuid().ToString(), NewEmail(), UserRole.Admin);

        Assert.Equal("Admin", token.User.Role);
    }

    [Fact]
    public async Task The_company_account_has_no_password_so_the_normal_login_cannot_be_used_on_it()
    {
        string email = NewEmail();
        await SuccessfulLoginAsync(Guid.NewGuid().ToString(), email);

        var response = await fixture.Api.CreateClient().PostAsJsonAsync($"{Base}/auth/login", new { email, password = "MatKhau-Doan-1" }, Json);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Logging_in_again_returns_the_same_account()
    {
        string externalId = Guid.NewGuid().ToString();
        string email = NewEmail();
        var first = await SuccessfulLoginAsync(externalId, email);

        var second = await SuccessfulLoginAsync(externalId, email);

        Assert.Equal(first.User.Id, second.User.Id);
    }

    [Fact]
    public async Task A_change_of_group_in_the_directory_shows_in_the_next_login()
    {
        string externalId = Guid.NewGuid().ToString();
        string email = NewEmail();
        await SuccessfulLoginAsync(externalId, email, UserRole.Organizer);

        var promoted = await SuccessfulLoginAsync(externalId, email, UserRole.Admin);

        Assert.Equal("Admin", promoted.User.Role);
    }

    [Fact]
    public async Task Someone_outside_every_group_is_403_and_gets_no_account()
    {
        string email = NewEmail();
        fixture.Directory.Answer = (_, _) => Person(Guid.NewGuid().ToString(), email, role: null);

        var response = await LoginAsync();

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        using var scope = fixture.Api.Services.CreateScope();
        Assert.Null(await scope.ServiceProvider.GetRequiredService<IUserRepository>().FindByEmailAsync(email));
    }

    [Fact]
    public async Task Wrong_credentials_are_401()
    {
        fixture.Directory.Answer = (_, _) => Answer(DirectoryAuthStatus.InvalidCredentials);

        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync()).StatusCode);
    }

    [Fact]
    public async Task A_directory_that_cannot_be_reached_is_503_so_the_client_knows_to_retry()
    {
        fixture.Directory.Answer = (_, _) => Answer(DirectoryAuthStatus.Unavailable);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await LoginAsync()).StatusCode);
    }

    [Fact]
    public async Task An_email_registered_with_a_password_is_409_and_that_account_stays_untouched()
    {
        string email = NewEmail();
        var register = await fixture.Api.CreateClient().PostAsJsonAsync($"{Base}/auth/register", new { email, password = "MatKhau-Manh-1", displayName = "Chủ thật" }, Json);
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        fixture.Directory.Answer = (_, _) => Person(Guid.NewGuid().ToString(), email);

        var response = await LoginAsync();

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var passwordLogin = await fixture.Api.CreateClient().PostAsJsonAsync($"{Base}/auth/login", new { email, password = "MatKhau-Manh-1" }, Json);
        Assert.Equal(HttpStatusCode.OK, passwordLogin.StatusCode);
    }

    [Theory]
    [InlineData("", "mat-khau-1")]
    [InlineData("an*", "mat-khau-1")]
    [InlineData("an)(uid=*", "mat-khau-1")]
    [InlineData("an", "")]
    public async Task Bad_input_is_400_and_never_reaches_the_directory(string username, string password)
    {
        bool called = false;
        fixture.Directory.Answer = (_, _) =>
        {
            called = true;

            return Answer(DirectoryAuthStatus.InvalidCredentials);
        };

        var response = await LoginAsync(username, password);

        Assert.Equal((HttpStatusCode.BadRequest, false), (response.StatusCode, called));
    }

    [Fact]
    public async Task The_username_and_password_reach_the_directory_exactly_as_typed()
    {
        string? seenUser = null;
        string? seenPassword = null;
        fixture.Directory.Answer = (user, password) =>
        {
            (seenUser, seenPassword) = (user, password);

            return Answer(DirectoryAuthStatus.InvalidCredentials);
        };

        await LoginAsync("nguyen.van-a", "  Mật khẩu có dấu và khoảng trắng  ");

        Assert.Equal(("nguyen.van-a", "  Mật khẩu có dấu và khoảng trắng  "), (seenUser, seenPassword));
    }
}