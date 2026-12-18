using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using TicketHub.Business.Auth;
using TicketHub.Business.Auth.Models;
using TicketHub.Data.Entities;
using TicketHub.Data.Repositories;

namespace TicketHub.UnitTests;

/// <summary>
/// Kiểm tra từ đầu đến cuối qua HTTP: đăng ký, đăng nhập, cấp và kiểm tra token, phân quyền theo vai trò.
/// Mỗi test dùng email riêng nên có thể dùng chung một cơ sở dữ liệu.
/// </summary>
public class AuthApiTests(TicketHubApiFactory factory) : IClassFixture<TicketHubApiFactory>
{
    private const string Password = "MatKhau-Manh-1";
    private const string Base = "/api/v1";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static string NewEmail() => $"user.{Guid.NewGuid():N}@example.com";

    private static JsonContent Body(object value) => JsonContent.Create(value, options: Json);

    private HttpClient Anonymous() => factory.CreateClient();

    private HttpClient WithToken(string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return client;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) => (await response.Content.ReadFromJsonAsync<T>(Json))!;

    private async Task<UserDto> RegisterAsync(string email, string password = Password)
    {
        var response = await Anonymous().PostAsync($"{Base}/auth/register", Body(new { email, password, displayName = "Người Dùng" }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        return await ReadAsync<UserDto>(response);
    }

    private async Task<TokenDto> LoginAsync(string email, string password = Password)
    {
        var response = await Anonymous().PostAsync($"{Base}/auth/login", Body(new { email, password }));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return await ReadAsync<TokenDto>(response);
    }

    /// <summary>Tạo tài khoản qua API thật rồi nâng vai trò thẳng trong database (như người quản trị làm bằng SQL), trả về token đăng nhập.</summary>
    private async Task<TokenDto> SignedInAsync(UserRole role)
    {
        string email = NewEmail();
        var user = await RegisterAsync(email);

        if (role != UserRole.Customer)
        {
            using var scope = factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IUserRepository>().UpdateRoleAsync(user.Id, role);
        }

        return await LoginAsync(email);
    }

    /// <summary>Các trường ý nghĩa của ProblemDetails. Bỏ traceId vì nó khác nhau ở mỗi request (mã truy vết, không tiết lộ gì về tài khoản).</summary>
    private static async Task<string> MeaningfulPartsAsync(HttpResponseMessage response)
    {
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Json);

        return string.Join("|", problem.EnumerateObject().Where(p => p.Name != "traceId").Select(p => $"{p.Name}={p.Value}"));
    }

    private static object NewEvent(string name = "Đêm nhạc") => new { name, startsAt = "2027-01-15T19:30:00", venue = "Nhà hát Lớn", price = 500_000 };

    // ---- Xem sự kiện: ai cũng được ----

    [Fact]
    public async Task Anyone_can_read_events_without_logging_in()
    {
        var response = await Anonymous().GetAsync($"{Base}/events");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Swagger_is_off_outside_Development_because_the_flag_is_off()
    {
        var response = await Anonymous().GetAsync("/swagger/v1/swagger.json");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---- Thay đổi sự kiện: cần token đúng vai trò ----

    [Fact]
    public async Task Creating_an_event_without_a_token_is_401_and_asks_for_a_bearer_token()
    {
        var response = await Anonymous().PostAsync($"{Base}/events", Body(NewEvent()));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(response.Headers.WwwAuthenticate, h => h.Scheme == "Bearer");
    }

    [Fact]
    public async Task Authentication_comes_before_validation_so_a_logged_out_caller_learns_nothing_about_the_rules()
    {
        var response = await Anonymous().PostAsync($"{Base}/events", Body(new { name = "" }));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("khong-phai-token")]
    [InlineData("a.b.c")]
    public async Task A_garbage_token_is_401(string token)
    {
        var response = await WithToken(token).PostAsync($"{Base}/events", Body(NewEvent()));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_customer_cannot_create_update_or_delete_events()
    {
        var customer = WithToken((await SignedInAsync(UserRole.Customer)).AccessToken);
        var id = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.Forbidden, (await customer.PostAsync($"{Base}/events", Body(NewEvent()))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.PutAsync($"{Base}/events/{id}", Body(NewEvent()))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.DeleteAsync($"{Base}/events/{id}")).StatusCode);
    }

    [Theory]
    [InlineData(UserRole.Organizer)]
    [InlineData(UserRole.Admin)]
    public async Task Organizers_and_admins_can_create_update_and_delete_events(UserRole role)
    {
        var client = WithToken((await SignedInAsync(role)).AccessToken);

        var created = await client.PostAsync($"{Base}/events", Body(NewEvent()));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsync($"{Base}/events/{id}", Body(NewEvent("Đã sửa")))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Base}/events/{id}")).StatusCode);
    }

    [Fact]
    public async Task A_logged_in_caller_with_bad_data_gets_400_not_401()
    {
        var organizer = WithToken((await SignedInAsync(UserRole.Organizer)).AccessToken);

        var response = await organizer.PostAsync($"{Base}/events", Body(new { name = "" }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---- Token giả hoặc hết hạn ----

    private JwtOptions JwtSettings() => factory.Services.GetRequiredService<IOptions<JwtOptions>>().Value;

    private string TokenIssuedAt(DateTimeOffset now, UserRole role = UserRole.Admin)
    {
        var service = new JwtTokenService(Options.Create(JwtSettings()), new FixedTimeProvider(now));
        var user = new User { Id = Guid.NewGuid(), Email = NewEmail(), DisplayName = "Giả", Role = role };

        return service.CreateAccessToken(user).Value;
    }

    [Fact]
    public async Task An_expired_token_is_401()
    {
        var expired = TokenIssuedAt(DateTimeOffset.UtcNow.AddHours(-3));

        var response = await WithToken(expired).PostAsync($"{Base}/events", Body(NewEvent()));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_fresh_token_from_the_same_service_is_accepted()
    {
        var fresh = TokenIssuedAt(DateTimeOffset.UtcNow, UserRole.Organizer);

        var response = await WithToken(fresh).PostAsync($"{Base}/events", Body(NewEvent()));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task A_token_claiming_admin_but_signed_with_another_key_is_401()
    {
        var forged = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            JwtSettings().Issuer,
            JwtSettings().Audience,
            [new System.Security.Claims.Claim("sub", Guid.NewGuid().ToString()), new System.Security.Claims.Claim("role", "Admin")],
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes("khoa-cua-ke-tan-cong-0123456789-0123456789-0123456789")), SecurityAlgorithms.HmacSha256)));

        var response = await WithToken(forged).PostAsync($"{Base}/events", Body(NewEvent()));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task An_unsigned_token_claiming_admin_is_401()
    {
        var header = Base64UrlEncoder.Encode("{\"alg\":\"none\",\"typ\":\"JWT\"}");
        var payload = Base64UrlEncoder.Encode(
            $"{{\"sub\":\"{Guid.NewGuid()}\",\"role\":\"Admin\",\"iss\":\"{JwtSettings().Issuer}\",\"aud\":\"{JwtSettings().Audience}\",\"exp\":{DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()}}}");

        var response = await WithToken($"{header}.{payload}.").PostAsync($"{Base}/events", Body(NewEvent()));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_token_with_a_tampered_role_is_401()
    {
        var parts = (await SignedInAsync(UserRole.Customer)).AccessToken.Split('.');
        var payload = Encoding.UTF8.GetString(Base64UrlEncoder.DecodeBytes(parts[1])).Replace("Customer", "Admin");
        var tampered = $"{parts[0]}.{Base64UrlEncoder.Encode(payload)}.{parts[2]}";

        var response = await WithToken(tampered).PostAsync($"{Base}/events", Body(NewEvent()));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---- Đăng ký ----

    [Fact]
    public async Task Register_returns_the_new_customer_and_never_any_password_data()
    {
        string email = NewEmail();

        var response = await Anonymous().PostAsync($"{Base}/auth/register", Body(new { email, password = Password, displayName = "Người Dùng" }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        string text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("$2", text);
        Assert.DoesNotContain("passwordHash", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Password, text);
        var user = JsonSerializer.Deserialize<UserDto>(text, Json)!;
        Assert.Equal((email, "Người Dùng", "Customer"), (user.Email, user.DisplayName, user.Role));
    }

    [Fact]
    public async Task Register_ignores_a_role_the_caller_tries_to_choose()
    {
        string email = NewEmail();

        var response = await Anonymous().PostAsync($"{Base}/auth/register", Body(new { email, password = Password, displayName = "Kẻ gian", role = "Admin" }));

        Assert.Equal("Customer", (await ReadAsync<UserDto>(response)).Role);
    }

    [Fact]
    public async Task Registering_the_same_email_again_is_409_even_with_different_case_or_spaces()
    {
        string email = NewEmail();
        await RegisterAsync(email);

        var again = await Anonymous().PostAsync($"{Base}/auth/register", Body(new { email = $"  {email.ToUpperInvariant()} ", password = Password, displayName = "Trùng" }));

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task Register_with_bad_data_is_400_with_an_error_per_field()
    {
        var response = await Anonymous().PostAsync($"{Base}/auth/register", Body(new { email = "khong-phai-email", password = "123", displayName = "" }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("errors");
        Assert.Equal(["DisplayName", "Email", "Password"], errors.EnumerateObject().Select(e => e.Name).Order());
    }

    [Fact]
    public async Task A_400_never_echoes_the_password_back()
    {
        var response = await Anonymous().PostAsync($"{Base}/auth/register", Body(new { email = "khong-phai-email", password = "mat-khau-bi-mat", displayName = "A" }));

        Assert.DoesNotContain("mat-khau-bi-mat", await response.Content.ReadAsStringAsync());
    }

    // ---- Đăng nhập ----

    [Fact]
    public async Task Login_returns_a_bearer_token_for_the_right_password()
    {
        string email = NewEmail();
        await RegisterAsync(email);

        var token = await LoginAsync(email);

        Assert.Equal(("Bearer", email, "Customer"), (token.TokenType, token.User.Email, token.User.Role));
        Assert.True(token.ExpiresAt > DateTime.UtcNow.AddMinutes(50));
        Assert.NotEmpty(token.AccessToken);
    }

    [Fact]
    public async Task Login_accepts_the_email_in_any_case()
    {
        string email = NewEmail();
        await RegisterAsync(email);

        var token = await LoginAsync(email.ToUpperInvariant());

        Assert.Equal(email, token.User.Email);
    }

    [Fact]
    public async Task Wrong_password_and_unknown_email_look_exactly_the_same_to_the_caller()
    {
        string email = NewEmail();
        await RegisterAsync(email);

        var wrongPassword = await Anonymous().PostAsync($"{Base}/auth/login", Body(new { email, password = "sai-mat-khau" }));
        var unknownEmail = await Anonymous().PostAsync($"{Base}/auth/login", Body(new { email = NewEmail(), password = "sai-mat-khau" }));

        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized), (wrongPassword.StatusCode, unknownEmail.StatusCode));
        Assert.Equal(await MeaningfulPartsAsync(wrongPassword), await MeaningfulPartsAsync(unknownEmail));
    }

    [Fact]
    public async Task Login_without_a_password_is_400()
    {
        var response = await Anonymous().PostAsync($"{Base}/auth/login", Body(new { email = NewEmail(), password = "" }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---- Me ----

    [Fact]
    public async Task Me_returns_the_logged_in_user_from_the_token()
    {
        string email = NewEmail();
        var registered = await RegisterAsync(email);
        var token = await LoginAsync(email);

        var response = await WithToken(token.AccessToken).GetAsync($"{Base}/auth/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var me = await ReadAsync<UserDto>(response);
        Assert.Equal((registered.Id, email, "Customer"), (me.Id, me.Email, me.Role));
    }

    [Fact]
    public async Task Me_without_a_token_is_401()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Anonymous().GetAsync($"{Base}/auth/me")).StatusCode);
    }

    // ---- Đổi vai trò ----

    [Fact]
    public async Task Only_an_admin_may_change_roles()
    {
        var target = await RegisterAsync(NewEmail());
        string url = $"{Base}/users/{target.Id}/role";

        Assert.Equal(HttpStatusCode.Unauthorized, (await Anonymous().PutAsync(url, Body(new { role = "Organizer" }))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await WithToken((await SignedInAsync(UserRole.Customer)).AccessToken).PutAsync(url, Body(new { role = "Organizer" }))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await WithToken((await SignedInAsync(UserRole.Organizer)).AccessToken).PutAsync(url, Body(new { role = "Organizer" }))).StatusCode);
    }

    [Fact]
    public async Task A_new_role_takes_effect_at_the_next_login_while_the_old_token_keeps_its_old_role()
    {
        string email = NewEmail();
        var target = await RegisterAsync(email);
        var oldToken = (await LoginAsync(email)).AccessToken;
        var admin = WithToken((await SignedInAsync(UserRole.Admin)).AccessToken);

        var changed = await admin.PutAsync($"{Base}/users/{target.Id}/role", Body(new { role = "organizer" }));

        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await WithToken(oldToken).PostAsync($"{Base}/events", Body(NewEvent()))).StatusCode);
        var newToken = await LoginAsync(email);
        Assert.Equal("Organizer", newToken.User.Role);
        Assert.Equal(HttpStatusCode.Created, (await WithToken(newToken.AccessToken).PostAsync($"{Base}/events", Body(NewEvent()))).StatusCode);
    }

    [Fact]
    public async Task Changing_the_role_of_an_unknown_user_is_404()
    {
        var admin = WithToken((await SignedInAsync(UserRole.Admin)).AccessToken);

        var response = await admin.PutAsync($"{Base}/users/{Guid.NewGuid()}/role", Body(new { role = "Organizer" }));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("Superuser")]
    [InlineData("1")]
    [InlineData("")]
    public async Task Changing_to_a_role_that_does_not_exist_is_400(string role)
    {
        var admin = WithToken((await SignedInAsync(UserRole.Admin)).AccessToken);
        var target = await RegisterAsync(NewEmail());

        var response = await admin.PutAsync($"{Base}/users/{target.Id}/role", Body(new { role }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task An_admin_cannot_change_their_own_role()
    {
        var adminToken = await SignedInAsync(UserRole.Admin);

        var response = await WithToken(adminToken.AccessToken).PutAsync($"{Base}/users/{adminToken.User.Id}/role", Body(new { role = "Customer" }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}