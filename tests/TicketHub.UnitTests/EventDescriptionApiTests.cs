using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TicketHub.Business.Auth.Models;
using TicketHub.Data.Entities;
using TicketHub.Data.Repositories;

namespace TicketHub.UnitTests;

/// <summary>
/// Mô tả HTML của sự kiện (B10) qua HTTP từ đầu đến cuối: payload XSS gửi lên không bao giờ được lưu hay trả về,
/// ở cả tạo và sửa, và cả khi đọc lại từ database bằng một request khác.
/// </summary>
public class EventDescriptionApiTests(TicketHubApiFactory factory) : IClassFixture<TicketHubApiFactory>
{
    private const string Password = "MatKhau-Manh-1";
    private const string Base = "/api/v1";
    private const string XssDescription = "<p>Chào</p><script>alert(1)</script><img src=\"https://ok.example/a.png\" onerror=\"alert(2)\"><a href=\"javascript:alert(3)\">bấm</a>";
    private const string SafeDescription = "<p>Chào</p><img src=\"https://ok.example/a.png\"><a>bấm</a>";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private async Task<HttpClient> OrganizerAsync()
    {
        string email = $"to.chuc.{Guid.NewGuid():N}@example.com";
        var anonymous = factory.CreateClient();

        var registered = await anonymous.PostAsync($"{Base}/auth/register", JsonContent.Create(new { email, password = Password, displayName = "Ban tổ chức" }, options: Json));
        var user = (await registered.Content.ReadFromJsonAsync<UserDto>(Json))!;

        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IUserRepository>().UpdateRoleAsync(user.Id, UserRole.Organizer);
        }

        var login = await anonymous.PostAsync($"{Base}/auth/login", JsonContent.Create(new { email, password = Password }, options: Json));
        var token = (await login.Content.ReadFromJsonAsync<TokenDto>(Json))!;

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);

        return client;
    }

    private static JsonContent EventBody(string? description) =>
        JsonContent.Create(new { name = "Đêm nhạc", startsAt = "2027-01-15T19:30:00", venue = "Nhà hát Lớn", price = 500_000, description }, options: Json);

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>(Json);

    private async Task<string> DescriptionOfAsync(HttpClient client, Guid id)
    {
        var read = await client.GetAsync($"{Base}/events/{id}");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);

        return (await ReadAsync(read)).GetProperty("description").GetString()!;
    }

    private static async Task<Guid> IdOfAsync(HttpResponseMessage created) => (await ReadAsync(created)).GetProperty("id").GetGuid();

    [Fact]
    public async Task A_description_with_script_is_sanitized_in_the_create_response_and_when_read_back()
    {
        var organizer = await OrganizerAsync();

        var created = await organizer.PostAsync($"{Base}/events", EventBody(XssDescription));

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await ReadAsync(created);
        Assert.Equal(SafeDescription, body.GetProperty("description").GetString());
        Assert.Equal(SafeDescription, await DescriptionOfAsync(factory.CreateClient(), body.GetProperty("id").GetGuid()));
    }

    [Fact]
    public async Task A_description_sanitized_on_update_is_what_gets_stored()
    {
        var organizer = await OrganizerAsync();
        var id = await IdOfAsync(await organizer.PostAsync($"{Base}/events", EventBody("<p>Cũ</p>")));

        var updated = await organizer.PutAsync($"{Base}/events/{id}", EventBody(XssDescription));

        Assert.Equal(HttpStatusCode.NoContent, updated.StatusCode);
        Assert.Equal(SafeDescription, await DescriptionOfAsync(factory.CreateClient(), id));
    }

    [Fact]
    public async Task An_update_that_leaves_the_description_out_keeps_the_stored_one()
    {
        var organizer = await OrganizerAsync();
        var id = await IdOfAsync(await organizer.PostAsync($"{Base}/events", EventBody("<p>Giữ lại</p>")));

        await organizer.PutAsync($"{Base}/events/{id}", EventBody(null));

        Assert.Equal("<p>Giữ lại</p>", await DescriptionOfAsync(factory.CreateClient(), id));
    }

    [Fact]
    public async Task An_update_with_an_empty_description_clears_it()
    {
        var organizer = await OrganizerAsync();
        var id = await IdOfAsync(await organizer.PostAsync($"{Base}/events", EventBody("<p>Sẽ xóa</p>")));

        await organizer.PutAsync($"{Base}/events/{id}", EventBody(string.Empty));

        Assert.Equal(string.Empty, await DescriptionOfAsync(factory.CreateClient(), id));
    }

    [Fact]
    public async Task The_events_list_also_carries_only_sanitized_descriptions()
    {
        var organizer = await OrganizerAsync();
        var id = await IdOfAsync(await organizer.PostAsync($"{Base}/events", EventBody(XssDescription)));

        var list = await ReadAsync(await factory.CreateClient().GetAsync($"{Base}/events"));

        Assert.Equal(SafeDescription, list.EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == id).GetProperty("description").GetString());
    }

    [Fact]
    public async Task A_description_over_the_limit_is_400_naming_the_field()
    {
        var organizer = await OrganizerAsync();

        var response = await organizer.PostAsync($"{Base}/events", EventBody(new string('a', 20_001)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadAsync(response)).GetProperty("errors").TryGetProperty("Description", out _));
    }
}