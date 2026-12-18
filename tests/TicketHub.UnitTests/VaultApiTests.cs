using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.IdentityModel.Tokens;
using TicketHub.Business.Auth.Models;

namespace TicketHub.UnitTests;

/// <summary>API dựng với Vault bật (Vault giả) và khóa ký JWT CHỈ có trong Vault, khác khóa trong cấu hình thường.</summary>
public sealed class VaultApiFactory : TicketHubApiFactory
{
    /// <summary>Khác hẳn <see cref="TestConfiguration.FakeJwtSigningKey"/>, dài hơn 32 byte.</summary>
    public const string VaultOnlySigningKey = "khoa-ky-chi-co-trong-vault-0123456789-abcdefghijklmnop";

    public FakeVaultServer Vault { get; } = new();

    public VaultApiFactory()
    {
        Vault.Data["Jwt:SigningKey"] = VaultOnlySigningKey;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        builder.UseSetting("Vault:Enabled", "true");
        builder.UseSetting("Vault:Address", Vault.Address);
        builder.UseSetting("Vault:Token", FakeVaultServer.ValidToken);
        builder.UseSetting("Vault:TimeoutSeconds", "3");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing)
        {
            Vault.Dispose();
        }
    }
}

/// <summary>Từ đầu đến cuối: secret ở Vault thật sự là thứ API dùng để ký và kiểm tra token (không phải giá trị trong file cấu hình).</summary>
public class VaultApiTests(VaultApiFactory factory) : IClassFixture<VaultApiFactory>
{
    private const string Password = "MatKhau-Manh-1";
    private const string Base = "/api/v1";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private async Task<string> NewAccessTokenAsync()
    {
        string email = $"vault.{Guid.NewGuid():N}@example.com";
        var client = factory.CreateClient();

        await client.PostAsync($"{Base}/auth/register", JsonContent.Create(new { email, password = Password, displayName = "Người Dùng" }, options: Json));
        var login = await client.PostAsync($"{Base}/auth/login", JsonContent.Create(new { email, password = Password }, options: Json));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        return (await login.Content.ReadFromJsonAsync<TokenDto>(Json))!.AccessToken;
    }

    private static string Sign(string headerAndPayload, string key) =>
        Base64UrlEncoder.Encode(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.ASCII.GetBytes(headerAndPayload)));

    private static string ForgedAdminToken(string signingKey)
    {
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)), SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            TestConfiguration.FakeIssuer,
            TestConfiguration.FakeAudience,
            [new Claim("sub", Guid.NewGuid().ToString()), new Claim("role", "Admin"), new Claim("email", "gia.mao@example.com")],
            expires: DateTime.UtcNow.AddMinutes(10),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private async Task<HttpStatusCode> MeWithAsync(string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return (await client.GetAsync($"{Base}/auth/me")).StatusCode;
    }

    [Fact]
    public async Task The_api_read_its_secret_from_vault_when_it_started()
    {
        await NewAccessTokenAsync();

        Assert.Contains(factory.Vault.Requests, request => request is ("GET", "/v1/secret/data/tickethub", FakeVaultServer.ValidToken));
    }

    [Fact]
    public async Task Tokens_are_signed_with_the_key_from_vault_and_not_the_key_in_the_settings()
    {
        string[] parts = (await NewAccessTokenAsync()).Split('.');
        string headerAndPayload = $"{parts[0]}.{parts[1]}";

        Assert.Equal((true, false), (parts[2] == Sign(headerAndPayload, VaultApiFactory.VaultOnlySigningKey), parts[2] == Sign(headerAndPayload, TestConfiguration.FakeJwtSigningKey)));
    }

    [Fact]
    public async Task A_token_signed_with_the_key_from_vault_is_accepted()
    {
        Assert.Equal(HttpStatusCode.OK, await MeWithAsync(await NewAccessTokenAsync()));
    }

    [Fact]
    public async Task A_forged_admin_token_signed_with_the_old_settings_key_is_rejected()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, await MeWithAsync(ForgedAdminToken(TestConfiguration.FakeJwtSigningKey)));
    }
}