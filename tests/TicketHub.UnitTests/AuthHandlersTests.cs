using AutoMapper;
using Moq;
using TicketHub.Business.Auth;
using TicketHub.Business.Auth.Commands;
using TicketHub.Business.Auth.Models;
using TicketHub.Data.Entities;
using TicketHub.Data.Repositories;

namespace TicketHub.UnitTests;

/// <summary>Handler đăng ký, đăng nhập và đổi vai trò. Repository, bộ băm mật khẩu và bộ cấp token là giả; AutoMapper là thật.</summary>
public class AuthHandlersTests
{
    private static readonly DateTimeOffset Now = new(2027, 3, 1, 8, 0, 0, TimeSpan.Zero);

    private readonly Mock<IUserRepository> _repository = new();
    private readonly Mock<IPasswordHasher> _hasher = new();
    private readonly Mock<ITokenService> _tokens = new();
    private readonly IMapper _mapper = TestMapper.Create();

    public AuthHandlersTests()
    {
        _hasher.Setup(h => h.Hash(It.IsAny<string>())).Returns<string>(password => "HASH(" + password + ")");
    }

    // ---- Đăng ký ----

    private RegisterCommand.Handler NewRegisterHandler() => new(_repository.Object, _hasher.Object, _mapper, new FixedTimeProvider(Now));

    private static RegisterCommand Register(string email = "Nguoi.Dung@Example.com", string password = "MatKhau-Manh-1", string name = " Người Dùng ") =>
        new(new RegisterModel { Email = email, Password = password, DisplayName = name });

    [Fact]
    public async Task Register_stores_the_hash_and_never_the_plain_password()
    {
        User? stored = null;
        _repository.Setup(r => r.TryAddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()))
            .Callback<User, CancellationToken>((user, _) => stored = user).ReturnsAsync(true);

        await NewRegisterHandler().Handle(Register(password: "MatKhau-Manh-1"), CancellationToken.None);

        Assert.Equal("HASH(MatKhau-Manh-1)", stored!.PasswordHash);
    }

    [Fact]
    public async Task Register_normalizes_the_email_and_trims_the_display_name()
    {
        User? stored = null;
        _repository.Setup(r => r.TryAddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()))
            .Callback<User, CancellationToken>((user, _) => stored = user).ReturnsAsync(true);

        await NewRegisterHandler().Handle(Register(email: "  Nguoi.Dung@Example.COM "), CancellationToken.None);

        Assert.Equal(("nguoi.dung@example.com", "Người Dùng"), (stored!.Email, stored.DisplayName));
    }

    [Fact]
    public async Task Register_always_creates_a_customer_and_stamps_the_creation_time()
    {
        User? stored = null;
        _repository.Setup(r => r.TryAddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()))
            .Callback<User, CancellationToken>((user, _) => stored = user).ReturnsAsync(true);

        await NewRegisterHandler().Handle(Register(), CancellationToken.None);

        Assert.Equal((UserRole.Customer, Now.UtcDateTime), (stored!.Role, stored.CreatedAt));
        Assert.NotEqual(Guid.Empty, stored.Id);
    }

    [Fact]
    public async Task Register_returns_the_new_user_without_any_password_data()
    {
        _repository.Setup(r => r.TryAddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var dto = await NewRegisterHandler().Handle(Register(), CancellationToken.None);

        Assert.Equal(("nguoi.dung@example.com", "Người Dùng", "Customer"), (dto!.Email, dto.DisplayName, dto.Role));
        Assert.DoesNotContain(typeof(UserDto).GetProperties(), p => p.Name.Contains("Password", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Register_returns_null_when_the_email_is_already_taken()
    {
        _repository.Setup(r => r.TryAddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var dto = await NewRegisterHandler().Handle(Register(), CancellationToken.None);

        Assert.Null(dto);
    }

    // ---- Đăng nhập ----

    private LoginCommand.Handler NewLoginHandler() => new(_repository.Object, _hasher.Object, _tokens.Object, _mapper);

    private static LoginCommand Login(string email = "nguoi.dung@example.com", string password = "MatKhau-Manh-1") =>
        new(new LoginModel { Email = email, Password = password });

    private static User StoredUser() => new()
    {
        Id = Guid.NewGuid(), Email = "nguoi.dung@example.com", DisplayName = "Người Dùng", PasswordHash = "HASH(MatKhau-Manh-1)", Role = UserRole.Organizer
    };

    [Fact]
    public async Task Login_with_the_right_password_returns_the_token_and_the_user()
    {
        var user = StoredUser();
        var expiresAt = Now.UtcDateTime.AddMinutes(60);
        _repository.Setup(r => r.FindByEmailAsync(user.Email, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        _hasher.Setup(h => h.Verify("MatKhau-Manh-1", user.PasswordHash)).Returns(true);
        _tokens.Setup(t => t.CreateAccessToken(user)).Returns(new IssuedToken("token-gia", expiresAt));

        var result = await NewLoginHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal(("token-gia", "Bearer", expiresAt), (result!.AccessToken, result.TokenType, result.ExpiresAt));
        Assert.Equal((user.Id, "Organizer"), (result.User.Id, result.User.Role));
    }

    [Fact]
    public async Task Login_looks_the_account_up_by_the_normalized_email()
    {
        var user = StoredUser();
        _repository.Setup(r => r.FindByEmailAsync(user.Email, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        _hasher.Setup(h => h.Verify(It.IsAny<string>(), It.IsAny<string?>())).Returns(true);
        _tokens.Setup(t => t.CreateAccessToken(user)).Returns(new IssuedToken("t", Now.UtcDateTime));

        var result = await NewLoginHandler().Handle(Login(email: "  NGUOI.Dung@EXAMPLE.com "), CancellationToken.None);

        Assert.NotNull(result);
    }

    [Fact]
    public async Task Login_with_a_wrong_password_returns_null_and_issues_no_token()
    {
        var user = StoredUser();
        _repository.Setup(r => r.FindByEmailAsync(user.Email, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        _hasher.Setup(h => h.Verify(It.IsAny<string>(), user.PasswordHash)).Returns(false);

        var result = await NewLoginHandler().Handle(Login(password: "sai-mat-khau"), CancellationToken.None);

        Assert.Null(result);
        _tokens.Verify(t => t.CreateAccessToken(It.IsAny<User>()), Times.Never);
    }

    [Fact]
    public async Task Login_with_an_unknown_email_returns_null_but_still_runs_a_password_check_so_timing_does_not_give_it_away()
    {
        _repository.Setup(r => r.FindByEmailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((User?)null);

        var result = await NewLoginHandler().Handle(Login(), CancellationToken.None);

        Assert.Null(result);
        _hasher.Verify(h => h.Verify("MatKhau-Manh-1", null), Times.Once);
        _tokens.Verify(t => t.CreateAccessToken(It.IsAny<User>()), Times.Never);
    }

    [Fact]
    public async Task Login_never_issues_a_token_for_an_unknown_email_even_if_the_hasher_wrongly_says_yes()
    {
        _repository.Setup(r => r.FindByEmailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((User?)null);
        _hasher.Setup(h => h.Verify(It.IsAny<string>(), It.IsAny<string?>())).Returns(true);

        var result = await NewLoginHandler().Handle(Login(), CancellationToken.None);

        Assert.Null(result);
    }

    // ---- Đổi vai trò ----

    private static UpdateUserRoleCommand ChangeRole(Guid id, string role, Guid? actingUserId = null) =>
        new(id, new UpdateUserRoleModel { Role = role }, actingUserId ?? Guid.NewGuid());

    [Theory]
    [InlineData("Organizer", UserRole.Organizer)]
    [InlineData("admin", UserRole.Admin)]
    [InlineData(" CUSTOMER ", UserRole.Customer)]
    public async Task UpdateRole_saves_the_parsed_role(string text, UserRole expected)
    {
        var id = Guid.NewGuid();
        _repository.Setup(r => r.UpdateRoleAsync(id, expected, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var updated = await new UpdateUserRoleCommand.Handler(_repository.Object).Handle(ChangeRole(id, text), CancellationToken.None);

        Assert.True(updated);
        _repository.Verify(r => r.UpdateRoleAsync(id, expected, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task UpdateRole_returns_false_when_the_user_does_not_exist()
    {
        _repository.Setup(r => r.UpdateRoleAsync(It.IsAny<Guid>(), It.IsAny<UserRole>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var updated = await new UpdateUserRoleCommand.Handler(_repository.Object).Handle(ChangeRole(Guid.NewGuid(), "Admin"), CancellationToken.None);

        Assert.False(updated);
    }
}