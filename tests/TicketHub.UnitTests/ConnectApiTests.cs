using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TicketHub.Business.Auth;
using TicketHub.Data.Entities;

namespace TicketHub.UnitTests;

/// <summary>Token endpoint client credentials chạy qua HTTP thật (trong bộ nhớ): hai cách gửi thông tin client, mã lỗi OAuth, và việc token dịch vụ chỉ vào được chỗ dành cho dịch vụ.</summary>
public class ConnectApiTests(TicketHubApiFactory factory) : IClassFixture<TicketHubApiFactory>
{
    private const string Base = "/api/v1";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static string FormEncode(string value) => Uri.EscapeDataString(value).Replace("%20", "+");

    private static AuthenticationHeaderValue Basic(string clientId, string secret) =>
        new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{FormEncode(clientId)}:{FormEncode(secret)}")));

    private static FormUrlEncodedContent Form(params (string Key, string Value)[] fields) =>
        new(fields.Select(field => KeyValuePair.Create(field.Key, field.Value)));

    private async Task<HttpResponseMessage> RequestTokenAsync(
        AuthenticationHeaderValue? authorization, params (string Key, string Value)[] fields)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/connect/token") { Content = Form(fields) };
        request.Headers.Authorization = authorization;

        return await factory.CreateClient().SendAsync(request);
    }

    private Task<HttpResponseMessage> RequestTokenWithBasicAsync() =>
        RequestTokenAsync(Basic(TicketHubApiFactory.ServiceClientId, TicketHubApiFactory.ServiceClientSecret), ("grant_type", "client_credentials"));

    private async Task<string> ServiceTokenAsync()
    {
        var response = await RequestTokenWithBasicAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await response.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("access_token").GetString()!;
    }

    private HttpClient ClientWith(string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return client;
    }

    private static async Task<string?> ErrorOf(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("error").GetString();

    // ---- Xin token thành công ----

    [Fact]
    public async Task The_basic_header_style_returns_a_bearer_token_in_the_standard_shape()
    {
        var response = await RequestTokenWithBasicAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(("Bearer", 900), (body.GetProperty("token_type").GetString(), body.GetProperty("expires_in").GetInt32()));
        Assert.False(string.IsNullOrEmpty(body.GetProperty("access_token").GetString()));
    }

    [Fact]
    public async Task The_form_body_style_works_too()
    {
        var response = await RequestTokenAsync(null,
            ("grant_type", "client_credentials"), ("client_id", TicketHubApiFactory.ServiceClientId), ("client_secret", TicketHubApiFactory.ServiceClientSecret));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_response_with_a_token_must_not_be_cached()
    {
        var response = await RequestTokenWithBasicAsync();

        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.Contains("no-cache", response.Headers.Pragma.ToString());
    }

    [Fact]
    public async Task The_issued_token_names_the_client_and_has_the_service_role_and_the_configured_lifetime()
    {
        var token = new JwtSecurityTokenHandler().ReadJwtToken(await ServiceTokenAsync());

        Assert.Equal((TicketHubApiFactory.ServiceClientId, AuthRoles.Service), (token.Subject, token.Claims.Single(c => c.Type == AuthClaims.Role).Value));
        Assert.Equal(DateTime.UtcNow.AddMinutes(15), token.ValidTo, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task A_secret_with_spaces_plus_signs_colons_and_accents_survives_the_basic_encoding()
    {
        // Thông điệp của test: secret trong factory chứa đủ ký tự đặc biệt, và client Basic vẫn đăng nhập được.
        Assert.Equal(HttpStatusCode.OK, (await RequestTokenWithBasicAsync()).StatusCode);
    }

    // ---- Lỗi xác thực client ----

    [Fact]
    public async Task A_wrong_secret_with_basic_is_401_invalid_client_and_asks_for_basic_credentials()
    {
        var response = await RequestTokenAsync(Basic(TicketHubApiFactory.ServiceClientId, "sai-secret"), ("grant_type", "client_credentials"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("invalid_client", await ErrorOf(response));
        Assert.Contains(response.Headers.WwwAuthenticate, h => h.Scheme == "Basic");
        Assert.True(response.Headers.CacheControl!.NoStore);
    }

    [Fact]
    public async Task A_wrong_secret_in_the_body_is_401_without_a_basic_challenge()
    {
        var response = await RequestTokenAsync(null,
            ("grant_type", "client_credentials"), ("client_id", TicketHubApiFactory.ServiceClientId), ("client_secret", "sai-secret"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(response.Headers.WwwAuthenticate);
    }

    [Fact]
    public async Task An_unknown_client_looks_exactly_like_a_wrong_secret()
    {
        var wrongSecret = await RequestTokenAsync(Basic(TicketHubApiFactory.ServiceClientId, "sai-secret"), ("grant_type", "client_credentials"));
        var unknownClient = await RequestTokenAsync(Basic("khong-ton-tai", "sai-secret"), ("grant_type", "client_credentials"));

        Assert.Equal((wrongSecret.StatusCode, await wrongSecret.Content.ReadAsStringAsync()), (unknownClient.StatusCode, await unknownClient.Content.ReadAsStringAsync()));
    }

    [Theory]
    [InlineData("khong-phai-base64!!")]
    [InlineData("bm8tY29sb24=")] // "no-colon"
    public async Task A_broken_basic_header_is_401_invalid_client(string parameter)
    {
        var response = await RequestTokenAsync(new AuthenticationHeaderValue("Basic", parameter), ("grant_type", "client_credentials"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("invalid_client", await ErrorOf(response));
    }

    [Fact]
    public async Task No_credentials_at_all_is_401_invalid_client()
    {
        var response = await RequestTokenAsync(null, ("grant_type", "client_credentials"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---- Yêu cầu sai ----

    [Fact]
    public async Task Sending_credentials_in_both_the_header_and_the_body_is_400_invalid_request()
    {
        var response = await RequestTokenAsync(Basic(TicketHubApiFactory.ServiceClientId, TicketHubApiFactory.ServiceClientSecret),
            ("grant_type", "client_credentials"), ("client_id", TicketHubApiFactory.ServiceClientId));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_request", await ErrorOf(response));
    }

    [Fact]
    public async Task A_missing_grant_type_is_400_invalid_request()
    {
        var response = await RequestTokenAsync(Basic(TicketHubApiFactory.ServiceClientId, TicketHubApiFactory.ServiceClientSecret));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_request", await ErrorOf(response));
    }

    [Fact]
    public async Task Another_grant_type_is_400_unsupported_grant_type()
    {
        var response = await RequestTokenAsync(Basic(TicketHubApiFactory.ServiceClientId, TicketHubApiFactory.ServiceClientSecret), ("grant_type", "password"));

        Assert.Equal("unsupported_grant_type", await ErrorOf(response));
    }

    [Fact]
    public async Task Asking_for_a_scope_is_400_invalid_scope()
    {
        var response = await RequestTokenAsync(Basic(TicketHubApiFactory.ServiceClientId, TicketHubApiFactory.ServiceClientSecret),
            ("grant_type", "client_credentials"), ("scope", "events.read"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_scope", await ErrorOf(response));
    }

    [Fact]
    public async Task A_json_body_is_415_because_the_endpoint_only_takes_form_data()
    {
        var response = await factory.CreateClient().PostAsync("/connect/token", JsonContent.Create(new { grant_type = "client_credentials" }));

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task Get_is_405_because_tokens_are_only_issued_on_post()
    {
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await factory.CreateClient().GetAsync("/connect/token")).StatusCode);
    }

    // ---- Token dịch vụ dùng được ở đâu ----

    [Fact]
    public async Task A_service_token_gets_through_the_service_endpoint_and_is_recognised()
    {
        var response = await ClientWith(await ServiceTokenAsync()).GetAsync($"{Base}/service/ping");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(TicketHubApiFactory.ServiceClientId, (await response.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("clientId").GetString());
    }

    [Fact]
    public async Task The_service_endpoint_needs_a_token()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync($"{Base}/service/ping")).StatusCode);
    }

    [Fact]
    public async Task A_user_token_even_an_admins_cannot_use_the_service_endpoint()
    {
        var admin = new User { Id = Guid.NewGuid(), Email = "a@b.vn", DisplayName = "A", Role = UserRole.Admin };
        string adminToken = factory.Services.GetRequiredService<ITokenService>().CreateAccessToken(admin).Value;

        Assert.Equal(HttpStatusCode.Forbidden, (await ClientWith(adminToken).GetAsync($"{Base}/service/ping")).StatusCode);
    }

    [Fact]
    public async Task A_service_token_cannot_create_events_read_me_or_change_roles()
    {
        var service = ClientWith(await ServiceTokenAsync());
        var newEvent = JsonContent.Create(new { name = "Sự kiện", startsAt = "2027-01-15T19:30:00", venue = "Nhà hát", price = 1 }, options: Json);

        Assert.Equal(HttpStatusCode.Forbidden, (await service.PostAsync($"{Base}/events", newEvent)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await service.GetAsync($"{Base}/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await service.PutAsync($"{Base}/users/{Guid.NewGuid()}/role", JsonContent.Create(new { role = "Admin" }))).StatusCode);
    }

    // ---- Client của chính dự án (Duende.IdentityModel) nói chuyện với endpoint này ----

    [Fact]
    public async Task The_projects_own_token_client_gets_a_token_from_this_api_and_uses_it()
    {
        // ServiceTokenProvider dùng Duende.IdentityModel để xin token; ở đây nó được nối thẳng vào máy chủ trong bộ nhớ thay vì ra mạng.
        var bridge = new LateBoundHandler();
        using var connected = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddHttpClient(ServiceTokenProvider.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => bridge)));
        bridge.Inner = connected.Server.CreateHandler();

        string token = await connected.Services.GetRequiredService<IServiceTokenProvider>().GetAccessTokenAsync();
        var ping = await ClientWithToken(connected, token).GetAsync($"{Base}/service/ping");

        Assert.Equal(HttpStatusCode.OK, ping.StatusCode);
    }

    private static HttpClient ClientWithToken(WebApplicationFactory<Program> api, string token)
    {
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return client;
    }

    /// <summary>Chuyển request sang handler của máy chủ thử sau khi máy chủ đã dựng xong (handler chỉ có sau khi host chạy, mà cấu hình client phải khai báo trước).</summary>
    private sealed class LateBoundHandler : HttpMessageHandler
    {
        public HttpMessageHandler? Inner { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            new HttpMessageInvoker(Inner!, disposeHandler: false).SendAsync(request, cancellationToken);
    }
}