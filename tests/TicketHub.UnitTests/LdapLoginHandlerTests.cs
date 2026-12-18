using AutoMapper;
using Microsoft.Extensions.Options;
using Moq;
using TicketHub.Business.Auth;
using TicketHub.Business.Auth.Commands;
using TicketHub.Business.Auth.Models;
using TicketHub.Data.Entities;
using TicketHub.Data.Repositories;

namespace TicketHub.UnitTests;

/// <summary>Đăng nhập bằng tài khoản công ty: thư mục đã xác thực thì tìm hoặc tạo tài khoản, đồng bộ vai trò theo nhóm rồi cấp JWT. Thư mục, repository và bộ cấp token là giả.</summary>
public class LdapLoginHandlerTests
{
    private static readonly DateTimeOffset Now = new(2027, 3, 1, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTime TokenExpiry = new(2027, 3, 1, 9, 0, 0, DateTimeKind.Utc);

    private readonly Mock<ILdapDirectory> _directory = new();
    private readonly Mock<IUserRepository> _repository = new();
    private readonly Mock<ITokenService> _tokens = new();
    private readonly IMapper _mapper = TestMapper.Create();
    private bool _enabled = true;

    private LdapLoginCommand.Handler NewHandler() => new(
        Options.Create(new LdapOptions { Enabled = _enabled }),
        _directory.Object,
        _repository.Object,
        _tokens.Object,
        _mapper,
        new FixedTimeProvider(Now));

    private static LdapLoginCommand Login(string username = "an", string password = "mat-khau-1") =>
        new(new LdapLoginModel { Username = username, Password = password });

    private static DirectoryUser Person(string externalId = "uuid-1", string? email = "An@CongTy.vn", string? name = "Nguyễn Thị An", UserRole? role = UserRole.Organizer) =>
        new() { ExternalId = externalId, Email = email, DisplayName = name, Role = role };

    private void GivenDirectoryAuthenticates(DirectoryUser person) =>
        _directory.Setup(d => d.AuthenticateAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DirectoryAuthResult { Status = DirectoryAuthStatus.Authenticated, User = person });

    private void GivenDirectoryAnswers(DirectoryAuthStatus status) =>
        _directory.Setup(d => d.AuthenticateAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DirectoryAuthResult { Status = status });

    private void GivenTokensAreIssued() =>
        _tokens.Setup(t => t.CreateAccessToken(It.IsAny<User>())).Returns(new IssuedToken("jwt-cua-toi", TokenExpiry));

    private void GivenAddResult(bool succeeds = true) =>
        _repository.Setup(r => r.TryAddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>())).ReturnsAsync(succeeds);

    private static User ExistingAccount(UserRole role) => new()
    {
        Id = Guid.NewGuid(),
        Email = "an@congty.vn",
        DisplayName = "Nguyễn Thị An",
        PasswordHash = null,
        LdapId = "uuid-1",
        Role = role,
        CreatedAt = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc)
    };

    // ---- Chưa bật / thư mục từ chối ----

    [Fact]
    public async Task When_the_feature_is_off_the_directory_is_never_contacted()
    {
        _enabled = false;

        var result = await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal(LdapLoginStatus.Disabled, result.Status);
        _directory.VerifyNoOtherCalls();
        _repository.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Wrong_credentials_are_rejected_without_touching_the_database()
    {
        GivenDirectoryAnswers(DirectoryAuthStatus.InvalidCredentials);

        var result = await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal(LdapLoginStatus.InvalidCredentials, result.Status);
        _repository.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task An_unreachable_directory_is_reported_as_unavailable_and_not_as_a_wrong_password()
    {
        GivenDirectoryAnswers(DirectoryAuthStatus.Unavailable);

        var result = await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal(LdapLoginStatus.DirectoryUnavailable, result.Status);
        _repository.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task The_username_password_and_cancellation_token_are_passed_to_the_directory_as_given()
    {
        GivenDirectoryAnswers(DirectoryAuthStatus.InvalidCredentials);
        using var source = new CancellationTokenSource();

        await NewHandler().Handle(Login("nguyen.an", "Mat-Khau-Chinh-Xac"), source.Token);

        _directory.Verify(d => d.AuthenticateAsync("nguyen.an", "Mat-Khau-Chinh-Xac", source.Token), Times.Once);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_directory_answer_without_an_identifier_is_a_server_side_misconfiguration(string externalId)
    {
        GivenDirectoryAuthenticates(Person(externalId: externalId));

        var result = await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal(LdapLoginStatus.DirectoryUnavailable, result.Status);
        _repository.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task An_identifier_longer_than_the_column_is_a_server_side_misconfiguration()
    {
        GivenDirectoryAuthenticates(Person(externalId: new string('x', 256)));

        var result = await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal(LdapLoginStatus.DirectoryUnavailable, result.Status);
    }

    [Fact]
    public async Task A_status_of_authenticated_without_a_person_is_treated_as_unavailable()
    {
        GivenDirectoryAnswers(DirectoryAuthStatus.Authenticated);

        var result = await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal(LdapLoginStatus.DirectoryUnavailable, result.Status);
    }

    // ---- Đúng mật khẩu nhưng không được phép ----

    [Fact]
    public async Task Someone_outside_the_allowed_groups_is_refused_and_no_account_is_created()
    {
        GivenDirectoryAuthenticates(Person(role: null));

        var result = await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal(LdapLoginStatus.NotAuthorized, result.Status);
        _repository.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("khong-phai-email")]
    [InlineData("co khoang@congty.vn")]
    public async Task Someone_without_a_usable_email_in_the_directory_is_refused(string? email)
    {
        GivenDirectoryAuthenticates(Person(email: email));

        var result = await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal(LdapLoginStatus.NotAuthorized, result.Status);
        _repository.VerifyNoOtherCalls();
    }

    // ---- Lần đăng nhập đầu tiên ----

    [Fact]
    public async Task The_first_login_creates_an_account_without_a_password_and_issues_a_token()
    {
        GivenDirectoryAuthenticates(Person());
        GivenTokensAreIssued();
        GivenAddResult();
        User? added = null;
        _repository.Setup(r => r.TryAddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>())).Callback<User, CancellationToken>((user, _) => added = user).ReturnsAsync(true);

        var result = await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal(LdapLoginStatus.Success, result.Status);
        Assert.Equal(("jwt-cua-toi", TokenExpiry), (result.Token!.AccessToken, result.Token.ExpiresAt));
        Assert.Equal(("an@congty.vn", "Nguyễn Thị An", null, "uuid-1", UserRole.Organizer), (added!.Email, added.DisplayName, added.PasswordHash, added.LdapId, added.Role));
        Assert.Equal(Now.UtcDateTime, added.CreatedAt);
    }

    [Fact]
    public async Task The_new_account_takes_its_role_from_the_group()
    {
        GivenDirectoryAuthenticates(Person(role: UserRole.Admin));
        GivenTokensAreIssued();
        User? added = null;
        _repository.Setup(r => r.TryAddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>())).Callback<User, CancellationToken>((user, _) => added = user).ReturnsAsync(true);

        await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal(UserRole.Admin, added!.Role);
    }

    [Fact]
    public async Task A_missing_display_name_falls_back_to_the_part_of_the_email_before_the_at_sign()
    {
        GivenDirectoryAuthenticates(Person(name: null));
        GivenTokensAreIssued();
        User? added = null;
        _repository.Setup(r => r.TryAddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>())).Callback<User, CancellationToken>((user, _) => added = user).ReturnsAsync(true);

        await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal("an", added!.DisplayName);
    }

    [Fact]
    public async Task A_long_display_name_from_the_directory_is_trimmed_and_cut_to_fit_the_column()
    {
        GivenDirectoryAuthenticates(Person(name: "  " + new string('a', 150) + "  "));
        GivenTokensAreIssued();
        User? added = null;
        _repository.Setup(r => r.TryAddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>())).Callback<User, CancellationToken>((user, _) => added = user).ReturnsAsync(true);

        await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal(new string('a', 100), added!.DisplayName);
    }

    [Fact]
    public async Task An_email_that_already_belongs_to_another_account_is_a_conflict_and_not_a_merge()
    {
        GivenDirectoryAuthenticates(Person());
        GivenAddResult(succeeds: false);

        var result = await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal(LdapLoginStatus.EmailInUse, result.Status);
        _tokens.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Two_first_logins_at_the_same_moment_both_succeed()
    {
        // Request kia đã tạo xong: TryAdd báo trùng nhưng tìm lại theo mã định danh thì thấy tài khoản.
        var created = ExistingAccount(UserRole.Organizer);
        GivenDirectoryAuthenticates(Person());
        GivenTokensAreIssued();
        GivenAddResult(succeeds: false);
        _repository.SetupSequence(r => r.FindByLdapIdAsync("uuid-1", It.IsAny<CancellationToken>())).ReturnsAsync((User?)null).ReturnsAsync(created);

        var result = await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal((LdapLoginStatus.Success, created.Id), (result.Status, result.Token!.User.Id));
    }

    // ---- Người đã có tài khoản ----

    [Fact]
    public async Task A_returning_user_with_an_unchanged_role_gets_a_token_and_nothing_is_written()
    {
        var existing = ExistingAccount(UserRole.Organizer);
        GivenDirectoryAuthenticates(Person());
        GivenTokensAreIssued();
        _repository.Setup(r => r.FindByLdapIdAsync("uuid-1", It.IsAny<CancellationToken>())).ReturnsAsync(existing);

        var result = await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal((LdapLoginStatus.Success, existing.Id), (result.Status, result.Token!.User.Id));
        _repository.Verify(r => r.TryAddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
        _repository.Verify(r => r.UpdateRoleAsync(It.IsAny<Guid>(), It.IsAny<UserRole>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Moving_a_person_to_another_group_changes_their_role_at_the_next_login()
    {
        var existing = ExistingAccount(UserRole.Organizer);
        GivenDirectoryAuthenticates(Person(role: UserRole.Admin));
        GivenTokensAreIssued();
        _repository.Setup(r => r.FindByLdapIdAsync("uuid-1", It.IsAny<CancellationToken>())).ReturnsAsync(existing);
        User? tokenFor = null;
        _tokens.Setup(t => t.CreateAccessToken(It.IsAny<User>())).Callback<User>(user => tokenFor = user).Returns(new IssuedToken("jwt-cua-toi", TokenExpiry));

        var result = await NewHandler().Handle(Login(), CancellationToken.None);

        _repository.Verify(r => r.UpdateRoleAsync(existing.Id, UserRole.Admin, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal((UserRole.Admin, "Admin"), (tokenFor!.Role, result.Token!.User.Role));
    }
}