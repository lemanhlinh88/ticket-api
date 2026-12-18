using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TicketHub.Business;
using TicketHub.Business.Auth;
using TicketHub.Data;

namespace TicketHub.UnitTests;

/// <summary>Cấu hình đăng nhập công ty (mục Ldap): mặc định tắt, bật mà thiếu hoặc sai thì API dừng ngay lúc khởi động.</summary>
public class LdapConfigurationTests
{
    private static readonly (string Key, string? Value)[] ValidLdap =
    [
        ("Ldap:Enabled", "true"),
        ("Ldap:Host", "ldap.congty.vn"),
        ("Ldap:UserSearchBase", "ou=people,dc=congty,dc=vn"),
        ("Ldap:OrganizerGroupDn", "cn=organizers,ou=groups,dc=congty,dc=vn")
    ];

    private static ServiceProvider BuildProvider(IConfiguration configuration)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTicketHubData(configuration);
        services.AddTicketHubBusiness(configuration);

        return services.BuildServiceProvider();
    }

    private static IConfiguration Settings(params (string Key, string? Value)[] overrides) =>
        TestConfiguration.WithConnection([.. ValidLdap, .. overrides]);

    private static string StartupFailure(IConfiguration configuration)
    {
        using var provider = BuildProvider(configuration);

        return Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IStartupValidator>().Validate()).Message;
    }

    private static List<ValidationResult> Validate(LdapOptions options) => [.. options.Validate(new ValidationContext(options))];

    private static LdapOptions Valid() => new()
    {
        Enabled = true,
        Host = "ldap.congty.vn",
        UserSearchBase = "ou=people,dc=congty,dc=vn",
        AdminGroupDn = "cn=admins,ou=groups,dc=congty,dc=vn"
    };

    [Fact]
    public void Ldap_is_off_by_default_and_needs_no_settings()
    {
        using var provider = BuildProvider(TestConfiguration.WithConnection());
        provider.GetRequiredService<IStartupValidator>().Validate();

        var ldap = provider.GetRequiredService<IOptions<LdapOptions>>().Value;

        Assert.Equal((false, LdapProvider.Ldap, LdapSecurity.StartTls, "(uid={0})", "entryUUID"), (ldap.Enabled, ldap.Provider, ldap.Security, ldap.UserFilter, ldap.ExternalIdAttribute));
    }

    [Fact]
    public void A_complete_configuration_passes_and_is_read_from_the_section()
    {
        using var provider = BuildProvider(Settings(("Ldap:Port", "636"), ("Ldap:Security", "Ssl"), ("Ldap:TimeoutSeconds", "9")));
        provider.GetRequiredService<IStartupValidator>().Validate();

        var ldap = provider.GetRequiredService<IOptions<LdapOptions>>().Value;

        Assert.Equal(("ldap.congty.vn", 636, LdapSecurity.Ssl, 9), (ldap.Host, ldap.Port, ldap.Security, ldap.TimeoutSeconds));
    }

    [Fact]
    public void Turning_it_on_without_a_host_stops_startup() => Assert.Contains("Ldap:Host", StartupFailure(Settings(("Ldap:Host", " "))));

    [Fact]
    public void Turning_it_on_without_any_group_stops_startup_because_nobody_could_log_in() =>
        Assert.Contains("OrganizerGroupDn", StartupFailure(Settings(("Ldap:OrganizerGroupDn", ""))));

    [Fact]
    public void An_admin_group_alone_is_enough() =>
        Assert.Empty(Validate(new LdapOptions { Enabled = true, Host = "h", UserSearchBase = "dc=x", AdminGroupDn = "cn=a,dc=x" }));

    [Fact]
    public void Turning_it_on_without_a_search_base_stops_startup() => Assert.Contains("UserSearchBase", StartupFailure(Settings(("Ldap:UserSearchBase", ""))));

    [Fact]
    public void A_user_filter_without_the_username_placeholder_stops_startup() =>
        Assert.Contains("{0}", StartupFailure(Settings(("Ldap:UserFilter", "(uid=an)"))));

    [Fact]
    public void A_bind_account_without_a_password_stops_startup() =>
        Assert.Contains("BindPassword", StartupFailure(Settings(("Ldap:BindDn", "cn=reader,dc=congty,dc=vn"))));

    [Fact]
    public void A_bind_account_with_a_password_passes()
    {
        using var provider = BuildProvider(Settings(("Ldap:BindDn", "cn=reader,dc=congty,dc=vn"), ("Ldap:BindPassword", "x")));

        provider.GetRequiredService<IStartupValidator>().Validate();
    }

    [Theory]
    [InlineData("Ldap:Port", "0")]
    [InlineData("Ldap:Port", "65536")]
    [InlineData("Ldap:TimeoutSeconds", "0")]
    [InlineData("Ldap:TimeoutSeconds", "61")]
    public void Numbers_out_of_range_stop_startup(string key, string value) => Assert.Contains(key, StartupFailure(Settings((key, value))));

    [Theory]
    [InlineData("ExternalIdAttribute")]
    [InlineData("EmailAttribute")]
    [InlineData("DisplayNameAttribute")]
    [InlineData("GroupMemberAttribute")]
    public void A_blank_attribute_name_stops_startup(string name) => Assert.Contains("thuộc tính LDAP", StartupFailure(Settings(($"Ldap:{name}", " "))));

    [Theory]
    [InlineData("ldap.congty.vn")]
    [InlineData("10.0.0.5")]
    public void Turning_encryption_off_for_a_remote_server_stops_startup(string host) =>
        Assert.Contains("Security", StartupFailure(Settings(("Ldap:Host", host), ("Ldap:Security", "None"))));

    [Theory]
    [InlineData("localhost")]
    [InlineData("LOCALHOST")]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public void Turning_encryption_off_is_allowed_only_for_this_machine(string host)
    {
        using var provider = BuildProvider(Settings(("Ldap:Host", host), ("Ldap:Security", "None")));

        provider.GetRequiredService<IStartupValidator>().Validate();
    }

    [Theory]
    [InlineData(LdapSecurity.Ssl)]
    [InlineData(LdapSecurity.StartTls)]
    public void Encrypted_connections_to_a_remote_server_pass(LdapSecurity security)
    {
        var options = Valid();
        options.Security = security;

        Assert.Empty(Validate(options));
    }

    [Fact]
    public void The_windows_provider_needs_no_search_base_or_filter_and_is_checked_against_the_operating_system()
    {
        var options = Valid();
        options.Provider = LdapProvider.WindowsDomain;
        options.UserSearchBase = string.Empty;
        options.UserFilter = "khong-co-cho-dat-ten";

        var errors = Validate(options);

        Assert.DoesNotContain(errors, error => error.MemberNames.Contains(nameof(LdapOptions.UserSearchBase)) || error.MemberNames.Contains(nameof(LdapOptions.UserFilter)));
        Assert.Equal(!OperatingSystem.IsWindows(), errors.Any(error => error.MemberNames.Contains(nameof(LdapOptions.Provider))));
    }

    [Fact]
    public void A_disabled_configuration_is_never_checked_further()
    {
        var options = new LdapOptions { Enabled = false, UserFilter = "sai", Security = LdapSecurity.None, Host = "ldap.congty.vn" };

        Assert.Empty(Validate(options));
    }

    // ---- Đăng ký trong DI ----

    [Fact]
    public void The_default_directory_is_the_cross_platform_ldap_one()
    {
        using var provider = BuildProvider(TestConfiguration.WithConnection());

        Assert.IsType<NovellLdapDirectory>(provider.GetRequiredService<ILdapDirectory>());
    }

    [Fact]
    public void The_windows_provider_selects_the_active_directory_directory_only_on_windows()
    {
        using var provider = BuildProvider(TestConfiguration.WithConnection(("Ldap:Provider", "WindowsDomain")));

        Assert.Equal(OperatingSystem.IsWindows() ? typeof(WindowsDomainDirectory) : typeof(NovellLdapDirectory), provider.GetRequiredService<ILdapDirectory>().GetType());
    }

    [Fact]
    public void One_directory_instance_is_shared_by_every_request()
    {
        using var provider = BuildProvider(TestConfiguration.WithConnection());

        Assert.Same(provider.GetRequiredService<ILdapDirectory>(), provider.GetRequiredService<ILdapDirectory>());
    }
}