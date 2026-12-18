using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TicketHub.Business.Auth;
using TicketHub.Data.Entities;

namespace TicketHub.UnitTests;

/// <summary>
/// NovellLdapDirectory nói chuyện thật với một máy chủ LDAP giả qua TCP (thư viện Novell là bên gọi), nên kiểm được cả những gì
/// được GỬI đi: có bind bằng mật khẩu khi StartTLS thất bại không, bộ lọc có bị chèn ký tự đặc biệt không.
/// </summary>
public sealed class NovellLdapDirectoryTests : IDisposable
{
    private const string Root = "dc=congty,dc=vn";
    private const string PeopleDn = "ou=people," + Root;
    private const string ReaderDn = "cn=reader," + Root;
    private const string ReaderPassword = "mat-khau-tra-cuu";
    private const string OrganizersDn = "cn=organizers,ou=groups," + Root;
    private const string AdminsDn = "cn=admins,ou=groups," + Root;

    private readonly FakeLdapServer _server = new();
    private readonly ListLogger<NovellLdapDirectory> _log = new();

    public NovellLdapDirectoryTests()
    {
        _server
            .AddEntry(ReaderDn, ReaderPassword)
            .AddEntry(UserDn("an"), "an-mat-khau", ("uid", "an"), ("mail", "an@congty.vn"), ("displayName", "Nguyễn Thị An"), ("entryUUID", "uuid-an"))
            .AddEntry(UserDn("binh"), "binh-mat-khau", ("uid", "binh"), ("mail", "binh@congty.vn"), ("displayName", "Lê Văn Bình"), ("entryUUID", "uuid-binh"))
            .AddEntry(UserDn("chi"), "chi-mat-khau", ("uid", "chi"), ("mail", "chi@congty.vn"), ("entryUUID", "uuid-chi"))
            .AddEntry(OrganizersDn, null, ("member", UserDn("an")))
            .AddEntry(AdminsDn, null, ("member", UserDn("binh")));
    }

    public void Dispose() => _server.Dispose();

    private static string UserDn(string uid) => $"uid={uid},{PeopleDn}";

    private NovellLdapDirectory NewDirectory(Action<LdapOptions>? customize = null)
    {
        var options = new LdapOptions
        {
            Enabled = true,
            Host = "127.0.0.1",
            Port = _server.Port,
            Security = LdapSecurity.None,
            TimeoutSeconds = 5,
            BindDn = ReaderDn,
            BindPassword = ReaderPassword,
            UserSearchBase = PeopleDn,
            OrganizerGroupDn = OrganizersDn,
            AdminGroupDn = AdminsDn
        };
        customize?.Invoke(options);

        return new NovellLdapDirectory(Options.Create(options), _log);
    }

    private static Task<DirectoryAuthResult> LoginAsync(NovellLdapDirectory directory, string username, string password) =>
        directory.AuthenticateAsync(username, password, CancellationToken.None);

    // ---- Đăng nhập đúng ----

    [Fact]
    public async Task A_member_of_the_organizer_group_is_authenticated_with_their_details()
    {
        var result = await LoginAsync(NewDirectory(), "an", "an-mat-khau");

        Assert.Equal(DirectoryAuthStatus.Authenticated, result.Status);
        Assert.Equal(("uuid-an", "an@congty.vn", "Nguyễn Thị An", UserRole.Organizer), (result.User!.ExternalId, result.User.Email, result.User.DisplayName, result.User.Role));
    }

    [Fact]
    public async Task A_member_of_the_admin_group_gets_the_admin_role()
    {
        var result = await LoginAsync(NewDirectory(), "binh", "binh-mat-khau");

        Assert.Equal(UserRole.Admin, result.User!.Role);
    }

    [Fact]
    public async Task Admin_wins_when_the_person_is_in_both_groups()
    {
        _server.AddValue(AdminsDn, "member", UserDn("an"));

        var result = await LoginAsync(NewDirectory(), "an", "an-mat-khau");

        Assert.Equal(UserRole.Admin, result.User!.Role);
    }

    [Fact]
    public async Task With_only_the_organizer_group_configured_nobody_becomes_an_admin()
    {
        var directory = NewDirectory(options => options.AdminGroupDn = string.Empty);

        var organizer = await LoginAsync(directory, "an", "an-mat-khau");
        var admin = await LoginAsync(directory, "binh", "binh-mat-khau");

        Assert.Equal((DirectoryAuthStatus.Authenticated, DirectoryAuthStatus.Authenticated), (organizer.Status, admin.Status));
        Assert.Equal((UserRole.Organizer, null), (organizer.User!.Role, admin.User!.Role));
    }

    [Fact]
    public async Task With_only_the_admin_group_configured_organizers_have_no_role()
    {
        var directory = NewDirectory(options => options.OrganizerGroupDn = string.Empty);

        var organizer = await LoginAsync(directory, "an", "an-mat-khau");
        var admin = await LoginAsync(directory, "binh", "binh-mat-khau");

        Assert.Equal((null, UserRole.Admin), (organizer.User!.Role, admin.User!.Role));
    }

    [Fact]
    public async Task A_correct_password_without_any_group_is_authenticated_but_has_no_role()
    {
        var result = await LoginAsync(NewDirectory(), "chi", "chi-mat-khau");

        Assert.Equal((DirectoryAuthStatus.Authenticated, null), (result.Status, result.User!.Role));
    }

    [Fact]
    public async Task A_missing_display_name_comes_back_as_null()
    {
        var result = await LoginAsync(NewDirectory(), "chi", "chi-mat-khau");

        Assert.Null(result.User!.DisplayName);
    }

    [Fact]
    public async Task Lookup_can_be_anonymous_when_no_bind_account_is_configured()
    {
        var result = await LoginAsync(NewDirectory(options => (options.BindDn, options.BindPassword) = (string.Empty, string.Empty)), "an", "an-mat-khau");

        Assert.Equal(DirectoryAuthStatus.Authenticated, result.Status);
        Assert.Equal([UserDn("an")], _server.Binds);
    }

    [Fact]
    public async Task The_password_is_checked_by_binding_as_the_user_so_the_service_account_never_sees_it()
    {
        await LoginAsync(NewDirectory(), "an", "an-mat-khau");

        Assert.Equal([ReaderDn, UserDn("an")], _server.Binds);
    }

    // ---- Từ chối ----

    [Fact]
    public async Task A_wrong_password_is_rejected()
    {
        var result = await LoginAsync(NewDirectory(), "an", "sai-mat-khau");

        Assert.Equal(DirectoryAuthStatus.InvalidCredentials, result.Status);
    }

    [Fact]
    public async Task An_unknown_user_is_rejected_and_nobody_is_asked_to_check_a_password()
    {
        var result = await LoginAsync(NewDirectory(), "khong-co", "bat-ky");

        Assert.Equal(DirectoryAuthStatus.InvalidCredentials, result.Status);
        Assert.Equal([ReaderDn], _server.Binds);
    }

    [Theory]
    [InlineData("", "mat-khau")]
    [InlineData("an", "")]
    public async Task An_empty_username_or_password_is_rejected_before_any_connection_is_made(string username, string password)
    {
        var result = await LoginAsync(NewDirectory(), username, password);

        Assert.Equal((DirectoryAuthStatus.InvalidCredentials, 0), (result.Status, _server.ConnectionCount));
    }

    [Theory]
    [InlineData("a*")]
    [InlineData("an)(uid=*")]
    [InlineData("*)(uid=*))(|(uid=*")]
    [InlineData("an\\")]
    public async Task Filter_characters_in_the_username_are_sent_as_plain_text_and_match_nobody(string username)
    {
        var result = await LoginAsync(NewDirectory(), username, "bat-ky");

        Assert.Equal(DirectoryAuthStatus.InvalidCredentials, result.Status);
        Assert.Equal([$"{PeopleDn}|2|eq:uid={username}"], _server.Searches);
    }

    [Fact]
    public async Task A_filter_that_matches_two_people_is_treated_as_a_misconfiguration_not_a_guess()
    {
        _server.AddEntry($"uid=an,ou=contractors,{Root}", "khac", ("uid", "an"), ("mail", "an@ngoai.vn"), ("entryUUID", "uuid-an-2"));

        var result = await LoginAsync(NewDirectory(options => options.UserSearchBase = Root), "an", "an-mat-khau");

        Assert.Equal(DirectoryAuthStatus.Unavailable, result.Status);
    }

    // ---- Thư mục không dùng được ----

    [Fact]
    public async Task A_directory_that_is_not_listening_is_reported_as_unavailable()
    {
        var directory = NewDirectory();
        _server.Dispose();

        var result = await LoginAsync(directory, "an", "an-mat-khau");

        Assert.Equal(DirectoryAuthStatus.Unavailable, result.Status);
    }

    [Fact]
    public async Task A_directory_that_stops_answering_is_given_up_on_after_the_time_limit()
    {
        _server.HangOnSearch = true;
        var directory = NewDirectory(options => options.TimeoutSeconds = 1);
        var stopwatch = Stopwatch.StartNew();

        var result = await LoginAsync(directory, "an", "an-mat-khau");

        Assert.Equal(DirectoryAuthStatus.Unavailable, result.Status);
        Assert.InRange(stopwatch.Elapsed, TimeSpan.FromMilliseconds(800), TimeSpan.FromSeconds(4));
    }

    [Fact]
    public async Task A_directory_that_never_answers_a_bind_is_given_up_on_after_the_time_limit()
    {
        _server.HangOnBind = true;
        var directory = NewDirectory(options => options.TimeoutSeconds = 1);
        var stopwatch = Stopwatch.StartNew();

        var result = await LoginAsync(directory, "an", "an-mat-khau");

        Assert.Equal(DirectoryAuthStatus.Unavailable, result.Status);
        Assert.InRange(stopwatch.Elapsed, TimeSpan.FromMilliseconds(800), TimeSpan.FromSeconds(4));
    }

    [Fact]
    public async Task A_directory_that_accepts_connections_and_drops_them_is_given_up_on_after_the_time_limit()
    {
        _server.DropConnections = true;
        var directory = NewDirectory(options => options.TimeoutSeconds = 1);
        var stopwatch = Stopwatch.StartNew();

        var result = await LoginAsync(directory, "an", "an-mat-khau");

        Assert.Equal(DirectoryAuthStatus.Unavailable, result.Status);
        Assert.InRange(stopwatch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(4));
    }

    [Fact]
    public async Task Cancelling_while_the_directory_is_silent_stops_the_wait_straight_away()
    {
        _server.HangOnBind = true;
        using var cancelAfterAMoment = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var stopwatch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => NewDirectory().AuthenticateAsync("an", "an-mat-khau", cancelAfterAMoment.Token));

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task Log_lines_never_contain_the_username_the_passwords_or_any_dn()
    {
        await LoginAsync(NewDirectory(options => options.BindPassword = "sai"), "an", "an-mat-khau");
        _server.HangOnSearch = true;
        await LoginAsync(NewDirectory(options => options.TimeoutSeconds = 1), "binh", "binh-mat-khau");

        string logged = string.Join(" ", _log.Entries.Select(entry => entry.Message));

        Assert.NotEmpty(_log.Entries);
        Assert.DoesNotContain("an-mat-khau", logged);
        Assert.DoesNotContain("binh", logged);
        Assert.DoesNotContain("uid=", logged);
        Assert.DoesNotContain("dc=", logged);
        Assert.DoesNotContain(ReaderPassword, logged);
    }

    [Fact]
    public async Task A_wrong_service_account_password_is_a_server_side_problem_not_a_login_failure()
    {
        var result = await LoginAsync(NewDirectory(options => options.BindPassword = "sai"), "an", "an-mat-khau");

        Assert.Equal(DirectoryAuthStatus.Unavailable, result.Status);
    }

    [Fact]
    public async Task A_mistyped_group_dn_is_a_misconfiguration_and_never_makes_everyone_a_member()
    {
        var result = await LoginAsync(NewDirectory(options => options.AdminGroupDn = $"cn=khong-co,ou=groups,{Root}"), "an", "an-mat-khau");

        Assert.Equal(DirectoryAuthStatus.Unavailable, result.Status);
    }

    [Fact]
    public async Task When_starttls_is_refused_no_password_is_ever_sent()
    {
        var result = await LoginAsync(NewDirectory(options => options.Security = LdapSecurity.StartTls), "an", "an-mat-khau");

        Assert.Equal((DirectoryAuthStatus.Unavailable, 0), (result.Status, _server.Binds.Count));
    }

    [Fact]
    public async Task A_failed_tls_handshake_for_ldaps_is_reported_as_unavailable()
    {
        var result = await LoginAsync(NewDirectory(options => options.Security = LdapSecurity.Ssl), "an", "an-mat-khau");

        Assert.Equal((DirectoryAuthStatus.Unavailable, 0), (result.Status, _server.Binds.Count));
    }

    [Fact]
    public async Task Cancelling_the_request_is_not_swallowed_as_a_directory_failure()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => NewDirectory().AuthenticateAsync("an", "an-mat-khau", cancelled.Token));
    }

    // ---- Mã định danh ----

    [Fact]
    public async Task An_active_directory_object_guid_is_turned_into_a_guid_string()
    {
        var guid = Guid.NewGuid();
        _server.AddBytes(UserDn("an"), "objectGUID", guid.ToByteArray());

        var result = await LoginAsync(NewDirectory(options => options.ExternalIdAttribute = "objectGUID"), "an", "an-mat-khau");

        Assert.Equal(guid.ToString(), result.User!.ExternalId);
    }

    [Fact]
    public async Task An_object_guid_of_the_wrong_length_gives_no_identifier()
    {
        _server.AddBytes(UserDn("an"), "objectGUID", [1, 2, 3]);

        var result = await LoginAsync(NewDirectory(options => options.ExternalIdAttribute = "objectGUID"), "an", "an-mat-khau");

        Assert.Equal(string.Empty, result.User!.ExternalId);
    }

    [Fact]
    public async Task A_missing_identifier_attribute_gives_no_identifier()
    {
        var result = await LoginAsync(NewDirectory(options => options.ExternalIdAttribute = "employeeNumber"), "an", "an-mat-khau");

        Assert.Equal(string.Empty, result.User!.ExternalId);
    }
}