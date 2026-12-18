using System.IdentityModel.Tokens.Jwt;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using TicketHub.Business;
using TicketHub.Business.Auth;
using TicketHub.Data;

namespace TicketHub.UnitTests;

/// <summary>Cấu hình đăng nhập Google và client credentials (mục Google, ServiceClients, ServiceAuth): sai thì API dừng ngay lúc khởi động.</summary>
public class OidcConfigurationTests
{
    private const string ValidHash = "$2a$04$bamgiacuasecretkhongthatabcdefghijklmnopqrstuvwxyz01234";

    private static ServiceProvider BuildProvider(IConfiguration configuration)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTicketHubData(configuration);
        services.AddTicketHubBusiness(configuration);

        return services.BuildServiceProvider();
    }

    private static void ValidateOnStart(IConfiguration configuration)
    {
        using var provider = BuildProvider(configuration);
        provider.GetRequiredService<IStartupValidator>().Validate();
    }

    private static OptionsValidationException StartupFailure(params (string Key, string? Value)[] settings) =>
        Assert.Throws<OptionsValidationException>(() => ValidateOnStart(TestConfiguration.WithConnection(settings)));

    // ---- Google ----

    [Fact]
    public void Google_is_off_by_default_and_needs_no_settings()
    {
        using var provider = BuildProvider(TestConfiguration.WithConnection());
        provider.GetRequiredService<IStartupValidator>().Validate();

        var google = provider.GetRequiredService<IOptions<GoogleOptions>>().Value;

        Assert.Equal((false, GoogleOptions.DefaultAuthority), (google.Enabled, google.Authority));
    }

    [Fact]
    public void Turning_google_on_without_a_client_id_stops_startup()
    {
        Assert.Contains("Google:ClientId", StartupFailure(("Google:Enabled", "true")).Message);
        Assert.Contains("Google:ClientId", StartupFailure(("Google:Enabled", "true"), ("Google:ClientId", "  ")).Message);
    }

    [Fact]
    public void Google_with_a_client_id_passes()
    {
        ValidateOnStart(TestConfiguration.WithConnection(("Google:Enabled", "true"), ("Google:ClientId", FakeGoogle.ClientId)));
    }

    [Theory]
    [InlineData("http://accounts.google.com")]
    [InlineData("accounts.google.com")]
    [InlineData("")]
    [InlineData("ftp://accounts.google.com")]
    public void A_google_authority_that_is_not_https_stops_startup_even_when_the_feature_is_off(string authority)
    {
        Assert.Contains("Authority", StartupFailure(("Google:Authority", authority)).Message);
    }

    [Fact]
    public void The_discovery_address_is_built_from_the_authority_with_or_without_a_trailing_slash()
    {
        var expected = new Uri("https://accounts.google.com/.well-known/openid-configuration");

        Assert.Equal(expected, new GoogleOptions { Authority = "https://accounts.google.com" }.GetMetadataAddress());
        Assert.Equal(expected, new GoogleOptions { Authority = "https://accounts.google.com/" }.GetMetadataAddress());
    }

    [Fact]
    public void The_discovery_manager_is_registered_as_a_singleton_pointing_at_the_configured_authority()
    {
        using var provider = BuildProvider(TestConfiguration.WithConnection(("Google:Authority", "https://auth.example.com")));

        var manager = provider.GetRequiredService<IConfigurationManager<OpenIdConnectConfiguration>>();

        Assert.Same(manager, provider.GetRequiredService<IConfigurationManager<OpenIdConnectConfiguration>>());
        Assert.IsType<ConfigurationManager<OpenIdConnectConfiguration>>(manager);
    }

    // ---- ServiceClients ----

    [Fact]
    public void There_are_no_service_clients_by_default()
    {
        using var provider = BuildProvider(TestConfiguration.WithConnection());
        provider.GetRequiredService<IStartupValidator>().Validate();

        var settings = provider.GetRequiredService<IOptions<ServiceClientsOptions>>().Value;

        Assert.Equal((15, 0), (settings.TokenExpiryMinutes, settings.Clients.Count));
    }

    [Fact]
    public void A_valid_service_client_is_read_from_configuration()
    {
        var configuration = TestConfiguration.WithConnection(("ServiceClients:Clients:0:ClientId", "bao-cao"), ("ServiceClients:Clients:0:SecretHash", ValidHash));
        using var provider = BuildProvider(configuration);
        provider.GetRequiredService<IStartupValidator>().Validate();

        var client = provider.GetRequiredService<IOptions<ServiceClientsOptions>>().Value.Clients.Single();

        Assert.Equal(("bao-cao", ValidHash), (client.ClientId, client.SecretHash));
    }

    [Theory]
    [InlineData("")]
    [InlineData("co khoang trang")]
    [InlineData("co:hai:cham")]
    public void A_client_id_that_is_empty_or_breaks_basic_auth_stops_startup(string clientId)
    {
        Assert.Contains("ClientId", StartupFailure(("ServiceClients:Clients:0:ClientId", clientId), ("ServiceClients:Clients:0:SecretHash", ValidHash)).Message);
    }

    [Fact]
    public void Two_clients_with_the_same_id_stop_startup()
    {
        var failure = StartupFailure(
            ("ServiceClients:Clients:0:ClientId", "bao-cao"), ("ServiceClients:Clients:0:SecretHash", ValidHash),
            ("ServiceClients:Clients:1:ClientId", "bao-cao"), ("ServiceClients:Clients:1:SecretHash", ValidHash));

        Assert.Contains("trùng", failure.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("secret-goc-quen-bam")]
    public void A_secret_that_is_not_a_bcrypt_hash_stops_startup(string secretHash)
    {
        // Bắt lỗi dán nhầm secret gốc vào chỗ của chuỗi băm.
        Assert.Contains("SecretHash", StartupFailure(("ServiceClients:Clients:0:ClientId", "bao-cao"), ("ServiceClients:Clients:0:SecretHash", secretHash)).Message);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("61")]
    public void A_service_token_lifetime_out_of_range_stops_startup(string minutes)
    {
        Assert.Contains("TokenExpiryMinutes", StartupFailure(("ServiceClients:TokenExpiryMinutes", minutes)).Message);
    }

    // ---- ServiceAuth ----

    [Fact]
    public void Service_auth_is_off_by_default_and_the_provider_is_registered_as_a_singleton()
    {
        using var provider = BuildProvider(TestConfiguration.WithConnection());
        provider.GetRequiredService<IStartupValidator>().Validate();

        Assert.False(provider.GetRequiredService<IOptions<ServiceAuthOptions>>().Value.Enabled);
        Assert.Same(provider.GetRequiredService<IServiceTokenProvider>(), provider.GetRequiredService<IServiceTokenProvider>());
    }

    [Theory]
    [InlineData("ServiceAuth:Authority")]
    [InlineData("ServiceAuth:ClientId")]
    [InlineData("ServiceAuth:ClientSecret")]
    public void Turning_service_auth_on_needs_every_setting(string missing)
    {
        (string, string?)[] all =
        [
            ("ServiceAuth:Enabled", "true"), ("ServiceAuth:Authority", "http://localhost:5180"),
            ("ServiceAuth:ClientId", "bao-cao"), ("ServiceAuth:ClientSecret", "mot-secret-thu")
        ];

        var failure = StartupFailure([..all.Where(setting => setting.Item1 != missing), (missing, null)]);

        Assert.Contains(missing.Split(":")[1], failure.Message);
    }

    [Theory]
    [InlineData("khong-phai-url")]
    [InlineData("ftp://localhost")]
    public void A_service_auth_authority_must_be_an_http_or_https_url(string authority)
    {
        var failure = StartupFailure(
            ("ServiceAuth:Enabled", "true"), ("ServiceAuth:Authority", authority), ("ServiceAuth:ClientId", "bao-cao"), ("ServiceAuth:ClientSecret", "mot-secret-thu"));

        Assert.Contains("Authority", failure.Message);
    }

    [Fact]
    public void The_token_endpoint_is_the_authority_plus_connect_token()
    {
        Assert.Equal(new Uri("http://localhost:5180/connect/token"), new ServiceAuthOptions { Authority = "http://localhost:5180/" }.GetTokenEndpoint());
    }

    // ---- Từng môi trường ----

    [Fact]
    public void Development_has_a_service_client_whose_secret_matches_its_stored_hash()
    {
        // Bảo đảm cặp "secret gốc ở phía client" và "chuỗi băm ở phía máy chủ" trong appsettings.Development.json không bao giờ lệch nhau.
        var configuration = TestConfiguration.LoadApiSettings("Development");
        var service = configuration.GetSection(ServiceAuthOptions.SectionName).Get<ServiceAuthOptions>()!;
        var server = configuration.GetSection(ServiceClientsOptions.SectionName).Get<ServiceClientsOptions>()!.Clients.Single(c => c.ClientId == service.ClientId);
        var hasher = new BcryptPasswordHasher(Options.Create(new PasswordOptions { WorkFactor = 4 }));

        Assert.True(hasher.Verify(service.ClientSecret, server.SecretHash));
        Assert.NotEqual(service.ClientSecret, server.SecretHash);
    }

    [Fact]
    public void Development_points_service_auth_at_the_local_api()
    {
        var service = TestConfiguration.LoadApiSettings("Development").GetSection(ServiceAuthOptions.SectionName).Get<ServiceAuthOptions>()!;

        Assert.Equal((true, new Uri("http://localhost:5180/connect/token")), (service.Enabled, service.GetTokenEndpoint()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Development")]
    [InlineData("Staging")]
    [InlineData("Production")]
    public void Google_stays_off_in_every_settings_file_until_someone_turns_it_on(string? environment)
    {
        var google = TestConfiguration.LoadApiSettings(environment).GetSection(GoogleOptions.SectionName).Get<GoogleOptions>()!;

        Assert.False(google.Enabled);
    }

    [Fact]
    public void A_service_token_validates_against_the_same_rules_as_user_tokens_through_the_di_container()
    {
        using var provider = BuildProvider(TestConfiguration.WithConnection());
        var tokens = provider.GetRequiredService<ITokenService>();
        var parameters = provider.GetRequiredService<IOptions<JwtOptions>>().Value.CreateValidationParameters();

        var principal = new JwtSecurityTokenHandler { MapInboundClaims = false }
            .ValidateToken(tokens.CreateServiceToken("bao-cao", TimeSpan.FromMinutes(5)).Value, parameters, out _);

        Assert.True(principal.IsInRole(AuthRoles.Service));
    }
}