using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TicketHub.API.Infrastructure;
using TicketHub.Business;
using TicketHub.Business.Notifications;
using TicketHub.Data;
using TicketHub.Data.Persistence;

namespace TicketHub.UnitTests;

/// <summary>
/// Cấu hình theo Options pattern (B6): giá trị được đọc đúng từ appsettings, giá trị sai làm khởi động thất bại ngay,
/// và mỗi môi trường (Development, Staging, Production) có cấu hình đúng như thiết kế.
/// </summary>
public sealed class AppConfigurationTests : IDisposable
{
    // Tiền tố riêng chỉ dành cho test: provider biến môi trường thật chỉ đọc các biến mang tiền tố này, nên không đụng biến thật của máy.
    private const string TestVariablePrefix = "TICKETHUB_TEST_";
    private const string MaxRetryVariableName = TestVariablePrefix + "Database__MaxRetryCount";

    public void Dispose() => Environment.SetEnvironmentVariable(MaxRetryVariableName, null);

    private static ServiceProvider BuildProvider(IConfiguration configuration)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTicketHubData(configuration);
        services.AddTicketHubBusiness(configuration);
        return services.BuildServiceProvider();
    }

    /// <summary>Chạy phần kiểm tra Options lúc khởi động (việc mà host làm khi gặp ValidateOnStart).</summary>
    private static void ValidateOnStart(IConfiguration configuration)
    {
        using var provider = BuildProvider(configuration);
        provider.GetRequiredService<IStartupValidator>().Validate();
    }

    private static T Options<T>(IConfiguration configuration) where T : class
    {
        using var provider = BuildProvider(configuration);
        return provider.GetRequiredService<IOptions<T>>().Value;
    }

    // ---- Chuỗi kết nối ----

    [Fact]
    public void Missing_connection_string_stops_startup_with_a_message_that_names_the_environment_variable()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => BuildProvider(TestConfiguration.Create()));

        Assert.Contains("ConnectionStrings__TicketHub", exception.Message);
    }

    // ---- Database ----

    [Fact]
    public void Database_options_default_to_safe_values_when_the_section_is_missing()
    {
        var database = Options<DatabaseOptions>(TestConfiguration.WithConnection());

        Assert.Equal((30, 6, 30, false, false), (database.CommandTimeoutSeconds, database.MaxRetryCount, database.MaxRetryDelaySeconds, database.ApplyMigrationsOnStartup, database.SeedSampleData));
    }

    [Fact]
    public void Database_options_are_read_from_the_configuration_section()
    {
        var database = Options<DatabaseOptions>(TestConfiguration.WithConnection(
            ("Database:CommandTimeoutSeconds", "90"),
            ("Database:MaxRetryCount", "2"),
            ("Database:MaxRetryDelaySeconds", "7"),
            ("Database:ApplyMigrationsOnStartup", "true"),
            ("Database:SeedSampleData", "true")));

        Assert.Equal((90, 2, 7, true, true), (database.CommandTimeoutSeconds, database.MaxRetryCount, database.MaxRetryDelaySeconds, database.ApplyMigrationsOnStartup, database.SeedSampleData));
    }

    [Theory]
    [InlineData("Database:CommandTimeoutSeconds", "0")]
    [InlineData("Database:CommandTimeoutSeconds", "601")]
    [InlineData("Database:MaxRetryCount", "-1")]
    [InlineData("Database:MaxRetryCount", "11")]
    [InlineData("Database:MaxRetryDelaySeconds", "0")]
    [InlineData("Database:MaxRetryDelaySeconds", "121")]
    public void Out_of_range_database_option_fails_the_startup_check(string key, string value)
    {
        var exception = Assert.Throws<OptionsValidationException>(() => ValidateOnStart(TestConfiguration.WithConnection((key, value))));

        Assert.Contains(key.Split(':')[1], exception.Message);
    }

    [Fact]
    public void Valid_configuration_passes_the_startup_check()
    {
        ValidateOnStart(TestConfiguration.WithConnection());
    }

    [Fact]
    public void Configured_command_timeout_is_applied_to_the_database_context()
    {
        using var provider = BuildProvider(TestConfiguration.WithConnection(("Database:CommandTimeoutSeconds", "77")));
        using var scope = provider.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<TicketHubDbContext>();

        Assert.Equal(77, context.Database.GetCommandTimeout());
    }

    [Fact]
    public void Retry_count_zero_turns_retries_off()
    {
        using var provider = BuildProvider(TestConfiguration.WithConnection(("Database:MaxRetryCount", "0")));
        using var scope = provider.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<TicketHubDbContext>();

        Assert.False(context.Database.CreateExecutionStrategy().RetriesOnFailure);
    }

    [Fact]
    public void Positive_retry_count_turns_retries_on()
    {
        using var provider = BuildProvider(TestConfiguration.WithConnection(("Database:MaxRetryCount", "3")));
        using var scope = provider.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<TicketHubDbContext>();

        Assert.True(context.Database.CreateExecutionStrategy().RetriesOnFailure);
    }

    // ---- Webhook ----

    [Fact]
    public void Webhook_is_off_by_default()
    {
        var webhook = Options<WebhookOptions>(TestConfiguration.WithConnection());

        Assert.False(webhook.Enabled);
        Assert.Equal(5, webhook.TimeoutSeconds);
    }

    [Fact]
    public void Disabled_webhook_does_not_need_a_url()
    {
        ValidateOnStart(TestConfiguration.WithConnection(("Webhook:Enabled", "false")));
    }

    [Fact]
    public void Enabled_webhook_without_a_url_fails_the_startup_check()
    {
        var exception = Assert.Throws<OptionsValidationException>(() =>
            ValidateOnStart(TestConfiguration.WithConnection(("Webhook:Enabled", "true"))));

        Assert.Contains("Webhook:Url", exception.Message);
    }

    [Theory]
    [InlineData("không phải địa chỉ")]
    [InlineData("/duong-dan-tuong-doi")]
    [InlineData("ftp://hooks.example.test/x")]
    [InlineData("file:///etc/passwd")]
    public void Enabled_webhook_with_an_unusable_url_fails_the_startup_check(string url)
    {
        Assert.Throws<OptionsValidationException>(() =>
            ValidateOnStart(TestConfiguration.WithConnection(("Webhook:Enabled", "true"), ("Webhook:Url", url))));
    }

    [Theory]
    [InlineData("http://localhost:9000/hook")]
    [InlineData("https://hooks.example.test/tickethub")]
    public void Enabled_webhook_with_an_http_or_https_url_passes_the_startup_check(string url)
    {
        ValidateOnStart(TestConfiguration.WithConnection(("Webhook:Enabled", "true"), ("Webhook:Url", url)));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("61")]
    public void Webhook_timeout_out_of_range_fails_the_startup_check(string seconds)
    {
        Assert.Throws<OptionsValidationException>(() =>
            ValidateOnStart(TestConfiguration.WithConnection(("Webhook:TimeoutSeconds", seconds))));
    }

    // ---- Biến môi trường ghi đè file ----

    [Fact]
    public void Environment_variable_overrides_the_value_from_the_json_files()
    {
        // Biến Database__MaxRetryCount (hai dấu gạch dưới) thành khóa Database:MaxRetryCount và đứng sau file JSON nên thắng.
        Environment.SetEnvironmentVariable(MaxRetryVariableName, "1");
        var configuration = new ConfigurationBuilder()
            .AddConfiguration(TestConfiguration.LoadApiSettings("Production"))
            .AddEnvironmentVariables(TestVariablePrefix)
            .Build();

        Assert.Equal(1, configuration.GetSection("Database").Get<DatabaseOptions>()!.MaxRetryCount);
    }

    [Fact]
    public void Without_the_environment_variable_the_json_value_is_used()
    {
        var configuration = new ConfigurationBuilder()
            .AddConfiguration(TestConfiguration.LoadApiSettings("Production"))
            .AddEnvironmentVariables(TestVariablePrefix)
            .Build();

        Assert.Equal(3, configuration.GetSection("Database").Get<DatabaseOptions>()!.MaxRetryCount);
    }
    // ---- Từng môi trường ----

    [Fact]
    public void Base_file_is_safe_by_default_for_any_environment()
    {
        var configuration = TestConfiguration.LoadApiSettings(environment: null);

        var database = configuration.GetSection("Database").Get<DatabaseOptions>()!;
        Assert.False(database.ApplyMigrationsOnStartup);
        Assert.False(database.SeedSampleData);
        Assert.False(configuration.GetSection("Swagger").Get<SwaggerOptions>()!.Enabled);
        Assert.False(configuration.GetSection("Webhook").Get<WebhookOptions>()!.Enabled);
    }

    [Fact]
    public void Development_migrates_seeds_and_shows_swagger()
    {
        var configuration = TestConfiguration.LoadApiSettings("Development");

        var database = configuration.GetSection("Database").Get<DatabaseOptions>()!;
        Assert.True(database.ApplyMigrationsOnStartup);
        Assert.True(database.SeedSampleData);
        Assert.True(configuration.GetSection("Swagger").Get<SwaggerOptions>()!.Enabled);
    }

    [Fact]
    public void Staging_shows_swagger_but_never_migrates_or_seeds_on_its_own()
    {
        var configuration = TestConfiguration.LoadApiSettings("Staging");

        var database = configuration.GetSection("Database").Get<DatabaseOptions>()!;
        Assert.False(database.ApplyMigrationsOnStartup);
        Assert.False(database.SeedSampleData);
        Assert.True(configuration.GetSection("Swagger").Get<SwaggerOptions>()!.Enabled);
    }

    [Fact]
    public void Production_hides_swagger_and_never_migrates_or_seeds_on_its_own()
    {
        var configuration = TestConfiguration.LoadApiSettings("Production");

        var database = configuration.GetSection("Database").Get<DatabaseOptions>()!;
        Assert.False(database.ApplyMigrationsOnStartup);
        Assert.False(database.SeedSampleData);
        Assert.False(configuration.GetSection("Swagger").Get<SwaggerOptions>()!.Enabled);
    }

    [Fact]
    public void Production_is_quieter_than_Development_in_the_log()
    {
        var development = TestConfiguration.LoadApiSettings("Development")["Logging:LogLevel:Default"];
        var production = TestConfiguration.LoadApiSettings("Production")["Logging:LogLevel:Default"];

        Assert.Equal(("Information", "Warning"), (development, production));
    }

    [Fact]
    public void The_Development_settings_hold_a_usable_xml_signing_key_for_the_learning_machine()
    {
        var options = new TicketHub.Business.Signing.XmlSigningOptions { PrivateKeyPem = TestConfiguration.LoadApiSettings("Development")["XmlSigning:PrivateKeyPem"]! };

        Assert.Empty(options.Validate(new System.ComponentModel.DataAnnotations.ValidationContext(options)));
    }

    [Fact]
    public void Missing_xml_signing_key_stops_startup_with_a_message_that_names_the_environment_variable()
    {
        var exception = Assert.Throws<OptionsValidationException>(() => ValidateOnStart(TestConfiguration.WithConnection(("XmlSigning:PrivateKeyPem", null))));

        Assert.Contains("XmlSigning__PrivateKeyPem", exception.Message);
    }

    [Fact]
    public void A_xml_signing_key_that_is_too_short_stops_startup()
    {
        var exception = Assert.Throws<OptionsValidationException>(() =>
            ValidateOnStart(TestConfiguration.WithConnection(("XmlSigning:PrivateKeyPem", TestConfiguration.NewRsaPrivateKeyPem(1024)))));

        Assert.Contains("2048", exception.Message);
    }

    [Fact]
    public void The_xml_signer_is_one_shared_instance()
    {
        using var provider = BuildProvider(TestConfiguration.WithConnection());

        Assert.Same(
            provider.GetRequiredService<TicketHub.Business.Signing.IXmlSignatureService>(),
            provider.GetRequiredService<TicketHub.Business.Signing.IXmlSignatureService>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Staging")]
    [InlineData("Production")]
    public void Settings_files_other_than_Development_hold_no_connection_string_password_or_signing_key(string? environment)
    {
        var configuration = TestConfiguration.LoadApiSettings(environment);

        Assert.Null(configuration.GetConnectionString("TicketHub"));
        Assert.Null(configuration["Jwt:SigningKey"]);

        // Chỉ xét khóa có giá trị và tên cuối là Password: mục "Password" (cấu hình băm, có khóa WorkFactor) không phải mật khẩu.
        Assert.DoesNotContain(
            configuration.AsEnumerable(),
            pair => pair.Value is not null && pair.Key.Split(":")[^1].Equals("Password", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(configuration.GetSection("Seed:Users").GetChildren());

        // B8: secret gốc của client dịch vụ và danh sách client chỉ có ở Development; nơi khác lấy từ biến môi trường hoặc Vault.
        Assert.Null(configuration["ServiceAuth:ClientSecret"]);
        Assert.Empty(configuration.GetSection("ServiceClients:Clients").GetChildren());

        // B12: khóa riêng ký XML cũng là secret: chỉ Development có khóa riêng cho máy học.
        Assert.Null(configuration["XmlSigning:PrivateKeyPem"]);

        // B11: Vault tắt mặc định và token, SecretId không bao giờ nằm trong file dùng chung (chỉ Development mới có token của Vault dev).
        Assert.Equal(("False", string.Empty, string.Empty), (configuration["Vault:Enabled"], configuration["Vault:Token"], configuration["Vault:SecretId"]));

        // B9: tài khoản tra cứu thư mục chỉ có ở Development; nơi khác lấy mật khẩu từ biến môi trường (Ldap__BindPassword) hoặc Vault.
        Assert.Equal(string.Empty, configuration["Ldap:BindPassword"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Development")]
    [InlineData("Staging")]
    [InlineData("Production")]
    public void Settings_files_never_hold_a_webhook_url_because_it_may_be_secret(string? environment)
    {
        Assert.Null(TestConfiguration.LoadApiSettings(environment)["Webhook:Url"]);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Staging")]
    [InlineData("Production")]
    public void Every_environment_file_gives_options_that_pass_the_startup_check_once_the_secrets_are_supplied(string environment)
    {
        var configuration = new ConfigurationBuilder()
            .AddConfiguration(TestConfiguration.LoadApiSettings(environment))
            .AddInMemoryCollection(
            [
                KeyValuePair.Create("ConnectionStrings:TicketHub", (string?)TestConfiguration.FakeSqlServerConnectionString),
                KeyValuePair.Create("Jwt:SigningKey", (string?)TestConfiguration.FakeJwtSigningKey),
                KeyValuePair.Create("XmlSigning:PrivateKeyPem", (string?)TestConfiguration.FakeXmlSigningKeyPem)
            ])
            .Build();

        ValidateOnStart(configuration);
    }

    [Theory]
    [InlineData("Staging")]
    [InlineData("Production")]
    public void Real_environments_refuse_to_start_until_the_xml_signing_key_is_supplied(string environment)
    {
        var withoutXmlKey = new ConfigurationBuilder()
            .AddConfiguration(TestConfiguration.LoadApiSettings(environment))
            .AddInMemoryCollection(
            [
                KeyValuePair.Create("ConnectionStrings:TicketHub", (string?)TestConfiguration.FakeSqlServerConnectionString),
                KeyValuePair.Create("Jwt:SigningKey", (string?)TestConfiguration.FakeJwtSigningKey)
            ])
            .Build();

        var failure = Assert.Throws<OptionsValidationException>(() => ValidateOnStart(withoutXmlKey));

        Assert.Contains("XmlSigning:PrivateKeyPem", failure.Message);
    }
}