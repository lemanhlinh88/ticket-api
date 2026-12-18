using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Text.Json;
using System.Xml;
using Microsoft.Extensions.DependencyInjection;
using TicketHub.Business.Auth.Models;
using TicketHub.Data.Entities;
using TicketHub.Data.Repositories;

namespace TicketHub.UnitTests;

/// <summary>Tập tin cấu hình vé ký số (B12) qua HTTP từ đầu đến cuối: ai được xuất bản, ai được kiểm tra, và chữ ký tạo ở đây kiểm tra được cả bên trong lẫn bên ngoài API.</summary>
public class TicketConfigApiTests(TicketHubApiFactory factory) : IClassFixture<TicketHubApiFactory>
{
    private const string Password = "MatKhau-Manh-1";
    private const string Base = "/api/v1";
    private const string ConfigBase = Base + "/ticket-configs";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private async Task<HttpClient> ClientAsync(UserRole? role)
    {
        if (role is null)
        {
            return factory.CreateClient();
        }

        string email = $"cau.hinh.{Guid.NewGuid():N}@example.com";
        var anonymous = factory.CreateClient();

        var registered = await anonymous.PostAsync($"{Base}/auth/register", JsonContent.Create(new { email, password = Password, displayName = "Người dùng" }, options: Json));
        var user = (await registered.Content.ReadFromJsonAsync<UserDto>(Json))!;

        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IUserRepository>().UpdateRoleAsync(user.Id, role.Value);
        }

        var login = await anonymous.PostAsync($"{Base}/auth/login", JsonContent.Create(new { email, password = Password }, options: Json));
        var token = (await login.Content.ReadFromJsonAsync<TokenDto>(Json))!;

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);

        return client;
    }

    private static async Task<Guid> CreateEventAsync(HttpClient organizer)
    {
        var created = await organizer.PostAsync(
            $"{Base}/events",
            JsonContent.Create(
                new
                {
                    name = "Đêm nhạc Trịnh",
                    startsAt = "2027-03-20T19:30:00",
                    venue = "Nhà hát Lớn",
                    price = 500_000,
                    ticketTypes = new[] { new { name = "Phổ thông", price = 500_000, quantity = 100 }, new { name = "VIP", price = 1_250_000, quantity = 20 } }
                },
                options: Json));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        return (await created.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("id").GetGuid();
    }

    private static async Task<string> SignedConfigAsync(HttpClient organizer, Guid eventId)
    {
        var response = await organizer.GetAsync($"{ConfigBase}/events/{eventId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return await response.Content.ReadAsStringAsync();
    }

    private static async Task<JsonElement> VerifyAsync(HttpClient client, string xml)
    {
        var response = await client.PostAsync($"{ConfigBase}/verify", JsonContent.Create(new { xml }, options: Json));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return await response.Content.ReadFromJsonAsync<JsonElement>(Json);
    }

    // ---- Xuất bản ----

    [Fact]
    public async Task An_organizer_gets_the_signed_config_as_xml()
    {
        var organizer = await ClientAsync(UserRole.Organizer);
        Guid eventId = await CreateEventAsync(organizer);

        var response = await organizer.GetAsync($"{ConfigBase}/events/{eventId}");

        Assert.Equal((HttpStatusCode.OK, "application/xml"), (response.StatusCode, response.Content.Headers.ContentType!.MediaType));
    }

    [Fact]
    public async Task The_exported_document_describes_the_event_and_ends_with_a_signature()
    {
        var organizer = await ClientAsync(UserRole.Organizer);
        Guid eventId = await CreateEventAsync(organizer);

        var document = new XmlDocument();
        document.LoadXml(await SignedConfigAsync(organizer, eventId));

        Assert.Equal(
            (eventId.ToString(), 2, "Signature"),
            (document.DocumentElement!.GetElementsByTagName("event")[0]!.Attributes!["id"]!.Value,
                document.GetElementsByTagName("ticketType").Count,
                document.DocumentElement.LastChild!.LocalName));
    }

    [Fact]
    public async Task The_exported_document_verifies_through_the_api()
    {
        var organizer = await ClientAsync(UserRole.Organizer);
        Guid eventId = await CreateEventAsync(organizer);

        var result = await VerifyAsync(organizer, await SignedConfigAsync(organizer, eventId));

        Assert.Equal(
            (true, "Valid", eventId, "Đêm nhạc Trịnh"),
            (result.GetProperty("isValid").GetBoolean(), result.GetProperty("status").GetString(), result.GetProperty("eventId").GetGuid(), result.GetProperty("eventName").GetString()));
    }

    [Fact]
    public async Task The_exported_document_verifies_outside_the_api_with_the_published_public_key()
    {
        var organizer = await ClientAsync(UserRole.Organizer);
        Guid eventId = await CreateEventAsync(organizer);
        string xml = await SignedConfigAsync(organizer, eventId);
        var published = await factory.CreateClient().GetFromJsonAsync<JsonElement>($"{ConfigBase}/public-key", Json);

        using var outsider = RSA.Create();
        outsider.ImportFromPem(published.GetProperty("publicKeyPem").GetString());
        var document = new XmlDocument { PreserveWhitespace = true };
        document.LoadXml(xml);
        var signedXml = new SignedXml(document);
        signedXml.LoadXml((XmlElement)document.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl)[0]!);

        Assert.True(signedXml.CheckSignature(outsider));
    }

    [Fact]
    public async Task Exporting_an_unknown_event_gives_404()
    {
        var organizer = await ClientAsync(UserRole.Organizer);

        var response = await organizer.GetAsync($"{ConfigBase}/events/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Exporting_needs_a_login()
    {
        var response = await (await ClientAsync(null)).GetAsync($"{ConfigBase}/events/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_customer_cannot_export()
    {
        var response = await (await ClientAsync(UserRole.Customer)).GetAsync($"{ConfigBase}/events/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // ---- Kiểm tra ----

    [Fact]
    public async Task A_tampered_document_is_reported_invalid_with_a_200()
    {
        var organizer = await ClientAsync(UserRole.Organizer);
        Guid eventId = await CreateEventAsync(organizer);
        string tampered = (await SignedConfigAsync(organizer, eventId)).Replace("Nhà hát Lớn", "Sân khấu giả", StringComparison.Ordinal);

        var result = await VerifyAsync(organizer, tampered);

        Assert.Equal((false, "InvalidSignature"), (result.GetProperty("isValid").GetBoolean(), result.GetProperty("status").GetString()));
    }

    [Fact]
    public async Task A_customer_can_verify_a_document()
    {
        var organizer = await ClientAsync(UserRole.Organizer);
        string xml = await SignedConfigAsync(organizer, await CreateEventAsync(organizer));

        var result = await VerifyAsync(await ClientAsync(UserRole.Customer), xml);

        Assert.True(result.GetProperty("isValid").GetBoolean());
    }

    [Fact]
    public async Task A_service_account_can_verify_a_document()
    {
        var organizer = await ClientAsync(UserRole.Organizer);
        string xml = await SignedConfigAsync(organizer, await CreateEventAsync(organizer));
        var service = factory.CreateClient();
        string basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Uri.EscapeDataString(TicketHubApiFactory.ServiceClientId)}:{Uri.EscapeDataString(TicketHubApiFactory.ServiceClientSecret).Replace("%20", "+")}"));
        using var tokenRequest = new HttpRequestMessage(HttpMethod.Post, "/connect/token")
        {
            Content = new FormUrlEncodedContent([KeyValuePair.Create("grant_type", "client_credentials")])
        };
        tokenRequest.Headers.Authorization = new AuthenticationHeaderValue("Basic", basic);
        var token = (await (await service.SendAsync(tokenRequest)).Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("access_token").GetString()!;
        service.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var result = await VerifyAsync(service, xml);

        Assert.True(result.GetProperty("isValid").GetBoolean());
    }

    [Fact]
    public async Task Verifying_needs_a_login()
    {
        var response = await (await ClientAsync(null)).PostAsync($"{ConfigBase}/verify", JsonContent.Create(new { xml = "<a/>" }, options: Json));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_blank_body_is_a_400(string xml)
    {
        var response = await (await ClientAsync(UserRole.Customer)).PostAsync($"{ConfigBase}/verify", JsonContent.Create(new { xml }, options: Json));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_document_with_an_external_entity_is_reported_not_well_formed_over_http()
    {
        string xxe = "<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY xxe SYSTEM \"file:///C:/Windows/win.ini\">]><ticketConfig xmlns=\"urn:tickethub:ticket-config:1\">&xxe;</ticketConfig>";

        var result = await VerifyAsync(await ClientAsync(UserRole.Customer), xxe);

        Assert.Equal((false, "NotWellFormed"), (result.GetProperty("isValid").GetBoolean(), result.GetProperty("status").GetString()));
    }

    // ---- Khóa công khai ----

    [Fact]
    public async Task The_public_key_is_available_without_logging_in()
    {
        var response = await (await ClientAsync(null)).GetAsync($"{ConfigBase}/public-key");
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Json);

        Assert.Equal(
            (HttpStatusCode.OK, "RSA-SHA256", true, true),
            (response.StatusCode,
                body.GetProperty("algorithm").GetString(),
                body.GetProperty("publicKeyPem").GetString()!.StartsWith("-----BEGIN PUBLIC KEY-----", StringComparison.Ordinal),
                body.GetProperty("keyId").GetString()!.Length == 16));
    }

    [Fact]
    public async Task The_public_key_response_never_contains_private_key_material()
    {
        string body = await (await (await ClientAsync(null)).GetAsync($"{ConfigBase}/public-key")).Content.ReadAsStringAsync();

        Assert.DoesNotContain("PRIVATE", body, StringComparison.Ordinal);
    }
}