using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TicketHub.API.Infrastructure;
using TicketHub.Business;
using TicketHub.Business.Auth;
using TicketHub.Data;
using TicketHub.Data.Entities;

namespace TicketHub.UnitTests;

/// <summary>Cấu hình xác thực (mục Jwt, Password, Seed): giá trị sai làm API dừng ngay lúc khởi động, và API dùng đúng luật kiểm tra token của <see cref="JwtOptions"/>.</summary>
public class AuthConfigurationTests
{
    private static ServiceProvider BuildProvider(IConfiguration configuration, bool withAuthentication = false)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTicketHubData(configuration);
        services.AddTicketHubBusiness(configuration);

        if (withAuthentication)
        {
            services.AddTicketHubAuthentication();
        }

        return services.BuildServiceProvider();
    }

    private static void ValidateOnStart(IConfiguration configuration)
    {
        using var provider = BuildProvider(configuration);
        provider.GetRequiredService<IStartupValidator>().Validate();
    }

    private static OptionsValidationException StartupFailure(params (string Key, string? Value)[] settings) =>
        Assert.Throws<OptionsValidationException>(() => ValidateOnStart(TestConfiguration.WithConnection(settings)));

    // ---- Jwt ----

    [Fact]
    public void Missing_signing_key_stops_startup_with_a_message_that_names_the_environment_variable()
    {
        var failure = StartupFailure(("Jwt:SigningKey", null));

        Assert.Contains("Jwt__SigningKey", failure.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Blank_signing_key_stops_startup(string key)
    {
        Assert.Contains("Jwt:SigningKey", StartupFailure(("Jwt:SigningKey", key)).Message);
    }

    [Fact]
    public void Signing_key_shorter_than_32_bytes_stops_startup()
    {
        Assert.Contains("32", StartupFailure(("Jwt:SigningKey", new string('k', 31))).Message);
    }

    [Fact]
    public void Signing_key_of_exactly_32_bytes_is_accepted()
    {
        ValidateOnStart(TestConfiguration.WithConnection(("Jwt:SigningKey", new string('k', 32))));
    }

    [Fact]
    public void Signing_key_length_is_counted_in_bytes_not_characters()
    {
        // 11 chữ "ệ" là 11 ký tự nhưng 33 byte UTF-8: đủ dài. 10 chữ thì chỉ 30 byte: chưa đủ.
        ValidateOnStart(TestConfiguration.WithConnection(("Jwt:SigningKey", new string('ệ', 11))));

        StartupFailure(("Jwt:SigningKey", new string('ệ', 10)));
    }

    [Theory]
    [InlineData("Jwt:Issuer")]
    [InlineData("Jwt:Audience")]
    public void Missing_issuer_or_audience_stops_startup(string key)
    {
        Assert.Contains(key, StartupFailure((key, "")).Message);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("1441")]
    public void Token_lifetime_out_of_range_stops_startup(string minutes)
    {
        Assert.Contains("ExpiryMinutes", StartupFailure(("Jwt:ExpiryMinutes", minutes)).Message);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("1440")]
    public void Token_lifetime_at_the_limits_is_accepted(string minutes)
    {
        ValidateOnStart(TestConfiguration.WithConnection(("Jwt:ExpiryMinutes", minutes)));
    }

    // ---- Password ----

    [Theory]
    [InlineData("3")]
    [InlineData("17")]
    public void Work_factor_out_of_range_stops_startup(string factor)
    {
        Assert.Contains("WorkFactor", StartupFailure(("Password:WorkFactor", factor)).Message);
    }

    [Fact]
    public void Work_factor_defaults_to_12_when_the_section_is_missing()
    {
        // Dựng cấu hình không có mục Password (WithConnection luôn đặt sẵn hệ số thấp cho test chạy nhanh).
        var configuration = TestConfiguration.Create(
            ("ConnectionStrings:TicketHub", TestConfiguration.FakeSqlServerConnectionString),
            ("Jwt:Issuer", TestConfiguration.FakeIssuer),
            ("Jwt:Audience", TestConfiguration.FakeAudience),
            ("Jwt:SigningKey", TestConfiguration.FakeJwtSigningKey));
        using var provider = BuildProvider(configuration);

        Assert.Equal(12, provider.GetRequiredService<IOptions<PasswordOptions>>().Value.WorkFactor);
    }

    // ---- Seed ----

    [Fact]
    public void Seed_section_is_empty_by_default()
    {
        using var provider = BuildProvider(TestConfiguration.WithConnection());

        Assert.Empty(provider.GetRequiredService<IOptions<SeedOptions>>().Value.Users);
    }

    [Fact]
    public void Valid_seed_users_pass_the_startup_check_and_are_read_in_order()
    {
        var configuration = TestConfiguration.WithConnection(
            ("Seed:Users:0:Email", "admin@x.local"), ("Seed:Users:0:DisplayName", "Admin"), ("Seed:Users:0:Role", "Admin"), ("Seed:Users:0:Password", "Dev-Mat-Khau-1"),
            ("Seed:Users:1:Email", "khach@x.local"), ("Seed:Users:1:DisplayName", "Khách"), ("Seed:Users:1:Role", "Customer"), ("Seed:Users:1:Password", "Dev-Mat-Khau-1"));
        using var provider = BuildProvider(configuration);
        provider.GetRequiredService<IStartupValidator>().Validate();

        var users = provider.GetRequiredService<IOptions<SeedOptions>>().Value.Users;
        Assert.Equal(["admin@x.local", "khach@x.local"], users.Select(u => u.Email));
    }

    [Theory]
    [InlineData("Email", "khong-phai-email")]
    [InlineData("Password", "ngan")]
    [InlineData("Role", "Superuser")]
    public void A_bad_seed_user_stops_startup_and_names_the_field(string field, string value)
    {
        (string, string?)[] user =
        [
            ("Seed:Users:0:Email", "admin@x.local"), ("Seed:Users:0:DisplayName", "Admin"), ("Seed:Users:0:Role", "Admin"), ("Seed:Users:0:Password", "Dev-Mat-Khau-1"),
            ($"Seed:Users:0:{field}", value)
        ];

        Assert.Contains($"Seed:Users:0:{field}", StartupFailure(user).Message);
    }

    // ---- Từng môi trường ----

    private static IConfiguration FromEnvironmentFile(string environment) => TestConfiguration.LoadApiSettings(environment);

    [Fact]
    public void Development_starts_with_nothing_but_its_own_settings_file()
    {
        // File Development tự có chuỗi kết nối, khóa ký và tài khoản mẫu hợp lệ: clone về là chạy được.
        ValidateOnStart(FromEnvironmentFile("Development"));
    }

    [Fact]
    public void Development_seeds_one_account_of_each_role()
    {
        var users = FromEnvironmentFile("Development").GetSection("Seed:Users").Get<List<SeedUserOptions>>()!;

        Assert.Equal(["Admin", "Customer", "Organizer"], users.Select(u => u.Role).Order());
    }

    [Fact]
    public void Development_signing_key_is_long_enough()
    {
        var key = FromEnvironmentFile("Development")["Jwt:SigningKey"];

        Assert.True(System.Text.Encoding.UTF8.GetByteCount(key!) >= JwtOptions.SigningKeyMinBytes);
    }

    [Theory]
    [InlineData("Staging")]
    [InlineData("Production")]
    public void Real_environments_refuse_to_start_until_the_signing_key_is_supplied(string environment)
    {
        var withoutKey = new ConfigurationBuilder()
            .AddConfiguration(FromEnvironmentFile(environment))
            .AddInMemoryCollection(
            [
                KeyValuePair.Create("ConnectionStrings:TicketHub", (string?)TestConfiguration.FakeSqlServerConnectionString),

                // Đã có khóa ký XML (B12) để chỉ còn thiếu đúng khóa ký JWT mà test này kiểm tra.
                KeyValuePair.Create("XmlSigning:PrivateKeyPem", (string?)TestConfiguration.FakeXmlSigningKeyPem)
            ])
            .Build();

        var failure = Assert.Throws<OptionsValidationException>(() => ValidateOnStart(withoutKey));

        Assert.Contains("Jwt:SigningKey", failure.Message);
    }

    // ---- Ghép nối ----

    [Fact]
    public void Password_hasher_token_service_and_seeder_are_registered()
    {
        using var provider = BuildProvider(TestConfiguration.WithConnection());
        using var scope = provider.CreateScope();

        Assert.IsType<BcryptPasswordHasher>(provider.GetRequiredService<IPasswordHasher>());
        Assert.IsType<JwtTokenService>(provider.GetRequiredService<ITokenService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<DevelopmentUserSeeder>());
        Assert.Same(TimeProvider.System, provider.GetRequiredService<TimeProvider>());
    }

    [Fact]
    public void Bearer_authentication_validates_with_exactly_the_rules_of_JwtOptions()
    {
        using var provider = BuildProvider(TestConfiguration.WithConnection(), withAuthentication: true);

        var bearer = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);

        Assert.False(bearer.MapInboundClaims);
        Assert.Equal((TestConfiguration.FakeIssuer, TestConfiguration.FakeAudience), (bearer.TokenValidationParameters.ValidIssuer, bearer.TokenValidationParameters.ValidAudience));
        Assert.Equal((AuthClaims.Role, AuthClaims.Name), (bearer.TokenValidationParameters.RoleClaimType, bearer.TokenValidationParameters.NameClaimType));
    }

    [Fact]
    public void A_token_issued_by_the_token_service_is_accepted_by_the_bearer_configuration()
    {
        using var provider = BuildProvider(TestConfiguration.WithConnection(), withAuthentication: true);
        var user = new User { Id = Guid.NewGuid(), Email = "a@b.vn", DisplayName = "A", Role = UserRole.Admin };
        var token = provider.GetRequiredService<ITokenService>().CreateAccessToken(user);
        var bearer = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);

        var principal = new JwtSecurityTokenHandler { MapInboundClaims = false }.ValidateToken(token.Value, bearer.TokenValidationParameters, out _);

        Assert.True(principal.IsInRole(AuthRoles.Admin));
    }
}