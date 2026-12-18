using Microsoft.Extensions.Configuration;
using TicketHub.API.Configuration;

namespace TicketHub.UnitTests;

/// <summary>Nguồn cấu hình Vault: lấy đúng khóa, thắng các nguồn khác, và khi có gì lạ thì dừng chứ không lặng lẽ bỏ qua.</summary>
public class VaultConfigurationProviderTests
{
    private const string FileConnectionString = "Server=trong-file";
    private const string VaultConnectionString = "Server=trong-vault";

    private sealed class StubReader(IReadOnlyDictionary<string, string>? secrets = null, Exception? failure = null) : IVaultSecretReader
    {
        public int Reads { get; private set; }

        public Task<IReadOnlyDictionary<string, string>> ReadAsync(CancellationToken cancellationToken)
        {
            Reads++;

            return failure is null ? Task.FromResult(secrets!) : Task.FromException<IReadOnlyDictionary<string, string>>(failure);
        }
    }

    private static Dictionary<string, string> Secrets(params (string Key, string Value)[] pairs) => pairs.ToDictionary(pair => pair.Key, pair => pair.Value);

    private static ConfigurationManager EnabledConfiguration(params (string Key, string Value)[] more)
    {
        var configuration = new ConfigurationManager();
        var values = new Dictionary<string, string?>
        {
            ["Vault:Enabled"] = "true",
            ["Vault:Address"] = "http://localhost:8200",
            ["Vault:Token"] = "token"
        };

        foreach ((string key, string value) in more)
        {
            values[key] = value;
        }

        configuration.AddInMemoryCollection(values);

        return configuration;
    }

    [Fact]
    public void A_disabled_vault_is_never_contacted_and_changes_nothing()
    {
        var reader = new StubReader(Secrets(("Jwt:SigningKey", "x")));
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Vault:Enabled"] = "false", ["Jwt:SigningKey"] = "tu-file" });

        configuration.AddVaultSecrets(_ => reader);

        Assert.Equal((0, "tu-file"), (reader.Reads, configuration["Jwt:SigningKey"]));
    }

    [Fact]
    public void A_missing_vault_section_means_vault_is_off()
    {
        var reader = new StubReader(Secrets());

        new ConfigurationManager().AddVaultSecrets(_ => reader);

        Assert.Equal(0, reader.Reads);
    }

    [Fact]
    public void Secrets_from_vault_become_configuration_values()
    {
        var configuration = EnabledConfiguration();

        configuration.AddVaultSecrets(_ => new StubReader(Secrets(("ConnectionStrings:TicketHub", VaultConnectionString), ("Jwt:SigningKey", "khoa-vault"))));

        Assert.Equal((VaultConnectionString, "khoa-vault"), (configuration.GetConnectionString("TicketHub"), configuration["Jwt:SigningKey"]));
    }

    [Fact]
    public void Vault_wins_over_the_json_files_the_environment_and_the_command_line_because_it_is_added_last()
    {
        var configuration = EnabledConfiguration();
        configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:TicketHub"] = FileConnectionString });
        configuration.AddCommandLine(["--ConnectionStrings:TicketHub=Server=tu-dong-lenh"]);

        configuration.AddVaultSecrets(_ => new StubReader(Secrets(("ConnectionStrings:TicketHub", VaultConnectionString))));

        Assert.Equal(VaultConnectionString, configuration.GetConnectionString("TicketHub"));
    }

    [Fact]
    public void Keys_a_secret_does_not_mention_keep_their_value_from_the_other_sources()
    {
        var configuration = EnabledConfiguration(("Jwt:SigningKey", "tu-file"));

        configuration.AddVaultSecrets(_ => new StubReader(Secrets(("Ldap:BindPassword", "mat-khau-vault"))));

        Assert.Equal(("tu-file", "mat-khau-vault"), (configuration["Jwt:SigningKey"], configuration["Ldap:BindPassword"]));
    }

    [Fact]
    public void The_xml_signing_private_key_can_come_from_vault()
    {
        var configuration = EnabledConfiguration();

        configuration.AddVaultSecrets(_ => new StubReader(Secrets(("XmlSigning:PrivateKeyPem", "-----BEGIN PRIVATE KEY-----\nabc\n-----END PRIVATE KEY-----"))));

        Assert.StartsWith("-----BEGIN PRIVATE KEY-----", configuration["XmlSigning:PrivateKeyPem"]);
    }

    [Fact]
    public void Environment_variable_style_keys_with_double_underscores_are_accepted()
    {
        var configuration = EnabledConfiguration();

        configuration.AddVaultSecrets(_ => new StubReader(Secrets(("Jwt__SigningKey", "khoa-vault"))));

        Assert.Equal("khoa-vault", configuration["Jwt:SigningKey"]);
    }

    [Fact]
    public void The_same_key_written_two_ways_stops_startup_instead_of_guessing_which_one_wins()
    {
        var configuration = EnabledConfiguration();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            configuration.AddVaultSecrets(_ => new StubReader(Secrets(("Jwt:SigningKey", "mot"), ("Jwt__SigningKey", "hai")))));

        Assert.Contains("Jwt:SigningKey", exception.Message);
    }

    [Fact]
    public void Keys_are_matched_without_regard_to_case()
    {
        var configuration = EnabledConfiguration();

        configuration.AddVaultSecrets(_ => new StubReader(Secrets(("jwt:signingkey", "khoa-vault"))));

        Assert.Equal("khoa-vault", configuration["Jwt:SigningKey"]);
    }

    [Theory]
    [InlineData("Swagger:Enabled")]
    [InlineData("Database:SeedSampleData")]
    [InlineData("Jwt:SigninKey")]
    [InlineData("Vault:Token")]
    public void A_key_outside_the_allowed_list_stops_startup_and_is_named_in_the_message(string key)
    {
        var configuration = EnabledConfiguration();

        var exception = Assert.Throws<InvalidOperationException>(() => configuration.AddVaultSecrets(_ => new StubReader(Secrets((key, "gia-tri")))));

        Assert.Contains(key, exception.Message);
        Assert.DoesNotContain("gia-tri", exception.Message);
    }

    [Fact]
    public void An_unknown_key_blocks_the_good_ones_too_so_nothing_is_half_applied()
    {
        var configuration = EnabledConfiguration();

        Assert.Throws<InvalidOperationException>(() =>
            configuration.AddVaultSecrets(_ => new StubReader(Secrets(("Jwt:SigningKey", "khoa-vault"), ("Swagger:Enabled", "false")))));

        Assert.Null(configuration["Jwt:SigningKey"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_secret_value_stops_startup(string value)
    {
        var configuration = EnabledConfiguration();

        var exception = Assert.Throws<InvalidOperationException>(() => configuration.AddVaultSecrets(_ => new StubReader(Secrets(("Jwt:SigningKey", value)))));

        Assert.Contains("Jwt:SigningKey", exception.Message);
    }

    [Fact]
    public void When_vault_cannot_be_read_startup_stops_instead_of_falling_back_to_the_files()
    {
        var configuration = EnabledConfiguration(("Jwt:SigningKey", "tu-file"));

        var exception = Assert.Throws<InvalidOperationException>(() =>
            configuration.AddVaultSecrets(_ => new StubReader(failure: new InvalidOperationException("Không kết nối được Vault"))));

        Assert.Contains("Không kết nối được Vault", exception.Message);
    }

    [Fact]
    public void An_invalid_vault_section_stops_startup_before_any_request_is_made()
    {
        var reader = new StubReader(Secrets());
        var configuration = EnabledConfiguration(("Vault:Address", "http://vault.example.test:8200"));

        var exception = Assert.Throws<InvalidOperationException>(() => configuration.AddVaultSecrets(_ => reader));

        Assert.Equal((0, true), (reader.Reads, exception.Message.Contains("Vault:Address", StringComparison.Ordinal)));
    }

    [Fact]
    public void The_options_given_to_the_reader_come_from_the_vault_section()
    {
        VaultOptions? seen = null;
        var configuration = EnabledConfiguration(("Vault:MountPoint", "kv"), ("Vault:Path", "ung-dung"), ("Vault:TimeoutSeconds", "9"));

        configuration.AddVaultSecrets(options =>
        {
            seen = options;

            return new StubReader(Secrets());
        });

        Assert.Equal(("kv", "ung-dung", 9), (seen!.MountPoint, seen.Path, seen.TimeoutSeconds));
    }
}