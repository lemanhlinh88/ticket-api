using System.Net.Http.Json;
using System.Text.Json;

namespace TicketHub.UnitTests;

/// <summary>Tài liệu Swagger: có nút Authorize kiểu Bearer, và chỉ endpoint cần đăng nhập mới hiện ổ khóa.</summary>
public class SwaggerSecurityTests(TicketHubApiFactory factory) : IClassFixture<TicketHubApiFactory>
{
    private async Task<JsonElement> LoadDocumentAsync()
    {
        // Swagger tắt ở môi trường Testing (đúng mặc định); bật riêng cho các test này.
        using var swaggerFactory = factory.WithWebHostBuilder(builder => builder.UseSetting("Swagger:Enabled", "true"));
        var response = await swaggerFactory.CreateClient().GetAsync("/swagger/v1/swagger.json");
        response.EnsureSuccessStatusCode();

        return (await response.Content.ReadFromJsonAsync<JsonElement>())!;
    }

    private static bool RequiresBearer(JsonElement document, string path, string method)
    {
        var operation = document.GetProperty("paths").GetProperty(path).GetProperty(method);

        return operation.TryGetProperty("security", out var security)
            && security.EnumerateArray().Any(requirement => requirement.EnumerateObject().Any(p => p.Name == "Bearer"));
    }

    [Fact]
    public async Task Document_declares_a_bearer_jwt_scheme_for_the_Authorize_button()
    {
        var scheme = (await LoadDocumentAsync()).GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer");

        Assert.Equal(("http", "bearer", "JWT"), (scheme.GetProperty("type").GetString(), scheme.GetProperty("scheme").GetString(), scheme.GetProperty("bearerFormat").GetString()));
    }

    [Theory]
    [InlineData("/api/v{version}/events", "post")]
    [InlineData("/api/v{version}/events/{id}", "put")]
    [InlineData("/api/v{version}/events/{id}", "delete")]
    [InlineData("/api/v{version}/auth/me", "get")]
    [InlineData("/api/v{version}/users/{id}/role", "put")]
    [InlineData("/api/v{version}/service/ping", "get")]
    public async Task Endpoints_that_need_a_login_show_the_lock(string path, string method)
    {
        Assert.True(RequiresBearer(await LoadDocumentAsync(), path, method));
    }

    [Theory]
    [InlineData("/api/v{version}/events", "get")]
    [InlineData("/api/v{version}/events/{id}", "get")]
    [InlineData("/api/v{version}/auth/register", "post")]
    [InlineData("/api/v{version}/auth/login", "post")]
    [InlineData("/api/v{version}/auth/google", "post")]
    [InlineData("/api/v{version}/auth/ldap", "post")]
    [InlineData("/connect/token", "post")]
    public async Task Endpoints_anyone_can_call_show_no_lock(string path, string method)
    {
        Assert.False(RequiresBearer(await LoadDocumentAsync(), path, method));
    }
}