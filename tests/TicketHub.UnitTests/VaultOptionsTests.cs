using System.ComponentModel.DataAnnotations;
using TicketHub.API.Configuration;

namespace TicketHub.UnitTests;

/// <summary>Luật kiểm tra mục Vault: chỉ kiểm khi bật; sai thì API không khởi động, nên các luật này là hàng rào cuối cùng trước khi gửi token đi.</summary>
public class VaultOptionsTests
{
    private static VaultOptions Valid() => new() { Enabled = true, Address = "https://vault.example.test:8200", Token = "token" };

    private static string[] FieldsWithErrors(VaultOptions options) =>
        options.Validate(new ValidationContext(options)).SelectMany(result => result.MemberNames).Order().ToArray();

    [Fact]
    public void A_disabled_vault_needs_nothing_else()
    {
        Assert.Empty(FieldsWithErrors(new VaultOptions()));
    }

    [Fact]
    public void A_complete_token_configuration_is_valid()
    {
        Assert.Empty(FieldsWithErrors(Valid()));
    }

    [Fact]
    public void A_complete_approle_configuration_is_valid()
    {
        var options = Valid();
        options.AuthMethod = VaultAuthMethod.AppRole;
        options.Token = string.Empty;
        options.RoleId = "role";
        options.SecretId = "secret";

        Assert.Empty(FieldsWithErrors(options));
    }

    [Theory]
    [InlineData("")]
    [InlineData("khong-phai-dia-chi")]
    [InlineData("/duong-dan")]
    [InlineData("ftp://vault.example.test")]
    public void An_unusable_address_is_rejected(string address)
    {
        var options = Valid();
        options.Address = address;

        Assert.Equal(["Address"], FieldsWithErrors(options));
    }

    [Theory]
    [InlineData("http://vault.example.test:8200")]
    [InlineData("http://10.0.0.5:8200")]
    public void Plain_http_to_another_machine_is_rejected_because_the_token_would_travel_in_clear(string address)
    {
        var options = Valid();
        options.Address = address;

        Assert.Equal(["Address"], FieldsWithErrors(options));
    }

    [Theory]
    [InlineData("http://localhost:8200")]
    [InlineData("http://127.0.0.1:8200")]
    [InlineData("http://[::1]:8200")]
    [InlineData("https://vault.example.test")]
    public void Plain_http_is_fine_only_on_this_machine_and_https_everywhere(string address)
    {
        var options = Valid();
        options.Address = address;

        Assert.Empty(FieldsWithErrors(options));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void The_token_method_needs_a_token(string token)
    {
        var options = Valid();
        options.Token = token;

        Assert.Equal(["Token"], FieldsWithErrors(options));
    }

    [Theory]
    [InlineData("", "secret")]
    [InlineData("role", "")]
    [InlineData("", "")]
    public void The_approle_method_needs_both_role_id_and_secret_id(string roleId, string secretId)
    {
        var options = Valid();
        options.AuthMethod = VaultAuthMethod.AppRole;
        options.RoleId = roleId;
        options.SecretId = secretId;

        Assert.Equal(["RoleId", "SecretId"], FieldsWithErrors(options));
    }

    [Theory]
    [InlineData("", "tickethub", "MountPoint")]
    [InlineData("secret", " ", "Path")]
    public void An_empty_mount_point_or_path_is_rejected(string mountPoint, string path, string field)
    {
        var options = Valid();
        options.MountPoint = mountPoint;
        options.Path = path;

        Assert.Equal([field], FieldsWithErrors(options));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(61)]
    public void The_timeout_must_be_between_one_and_sixty_seconds(int seconds)
    {
        var options = Valid();
        options.TimeoutSeconds = seconds;
        var results = new List<ValidationResult>();

        Assert.False(Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true));
        Assert.Contains(results, result => result.MemberNames.Contains("TimeoutSeconds"));
    }
}