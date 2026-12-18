using AutoMapper;
using Microsoft.Extensions.Options;
using Moq;
using TicketHub.Business.Auth;
using TicketHub.Business.Auth.Commands;
using TicketHub.Business.Auth.Models;
using TicketHub.Data.Entities;
using TicketHub.Data.Persistence.Configurations;
using TicketHub.Data.Repositories;

namespace TicketHub.UnitTests;

/// <summary>Đăng nhập bằng Google: id_token đã kiểm tra thì tìm hoặc tạo tài khoản rồi cấp JWT. Trình kiểm tra id_token, repository và bộ cấp token là giả.</summary>
public class GoogleLoginHandlerTests
{
    private static readonly DateTimeOffset Now = new(2027, 3, 1, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTime TokenExpiry = new(2027, 3, 1, 9, 0, 0, DateTimeKind.Utc);

    private readonly Mock<IGoogleTokenValidator> _validator = new();
    private readonly Mock<IUserRepository> _repository = new();
    private readonly Mock<ITokenService> _tokens = new();
    private readonly IMapper _mapper = TestMapper.Create();
    private bool _enabled = true;

    private GoogleLoginCommand.Handler NewHandler() => new(
        Options.Create(new GoogleOptions { Enabled = _enabled, ClientId = FakeGoogle.ClientId }),
        _validator.Object,
        _repository.Object,
        _tokens.Object,
        _mapper,
        new FixedTimeProvider(Now));

    private static GoogleLoginCommand Login(string idToken = "id-token", string? nonce = null) => new(new GoogleLoginModel { IdToken = idToken, Nonce = nonce });

    private static ExternalIdentity Identity(string subject = "1001", string email = "Nguoi.Dung@Example.com", bool verified = true, string? name = "Người Dùng") =>
        new() { Subject = subject, Email = email, EmailVerified = verified, Name = name };

    private void GivenValidToken(ExternalIdentity identity) =>
        _validator.Setup(v => v.ValidateAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(identity);

    private void GivenTokensAreIssued() =>
        _tokens.Setup(t => t.CreateAccessToken(It.IsAny<User>())).Returns(new IssuedToken("jwt-cua-toi", TokenExpiry));

    private void GivenAddResult(bool succeeds = true) =>
        _repository.Setup(r => r.TryAddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>())).ReturnsAsync(succeeds);

    // ---- Chưa bật / token không dùng được ----

    [Fact]
    public async Task When_the_feature_is_off_nothing_is_validated_or_stored()
    {
        _enabled = false;

        var result = await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal(GoogleLoginStatus.Disabled, result.Status);
        _validator.VerifyNoOtherCalls();
        _repository.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task An_invalid_token_is_rejected_without_touching_the_database()
    {
        _validator.Setup(v => v.ValidateAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync((ExternalIdentity?)null);

        var result = await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal(GoogleLoginStatus.InvalidToken, result.Status);
        _repository.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task The_token_and_nonce_from_the_client_are_passed_to_the_validator()
    {
        GivenValidToken(Identity());
        GivenAddResult();
        GivenTokensAreIssued();

        await NewHandler().Handle(Login("token-tu-google", "nonce-cua-client"), CancellationToken.None);

        _validator.Verify(v => v.ValidateAsync("token-tu-google", "nonce-cua-client", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task An_unverified_email_is_refused_even_though_the_token_is_valid()
    {
        GivenValidToken(Identity(verified: false));

        var result = await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal(GoogleLoginStatus.EmailNotVerified, result.Status);
        _repository.Verify(r => r.TryAddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task An_email_longer_than_the_column_is_treated_as_an_invalid_token()
    {
        GivenValidToken(Identity(email: new string('a', UserConfiguration.EmailMaxLength) + "@example.com"));

        var result = await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal(GoogleLoginStatus.InvalidToken, result.Status);
    }

    [Fact]
    public async Task A_subject_longer_than_the_column_is_treated_as_an_invalid_token()
    {
        GivenValidToken(Identity(subject: new string('1', UserConfiguration.GoogleSubjectMaxLength + 1)));

        var result = await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal(GoogleLoginStatus.InvalidToken, result.Status);
    }

    // ---- Người đã có tài khoản ----

    [Fact]
    public async Task A_known_google_account_logs_in_without_creating_anything()
    {
        var existing = new User { Id = Guid.NewGuid(), Email = "da.co@example.com", DisplayName = "Đã Có", Role = UserRole.Organizer, GoogleSubject = "1001" };
        GivenValidToken(Identity(subject: "1001"));
        _repository.Setup(r => r.FindByGoogleSubjectAsync("1001", It.IsAny<CancellationToken>())).ReturnsAsync(existing);
        _tokens.Setup(t => t.CreateAccessToken(existing)).Returns(new IssuedToken("jwt-cua-toi", TokenExpiry));

        var result = await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal((GoogleLoginStatus.Success, "jwt-cua-toi", "Organizer"), (result.Status, result.Token!.AccessToken, result.Token.User.Role));
        _repository.Verify(r => r.TryAddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Logging_in_keeps_the_stored_email_even_when_google_now_reports_another_one()
    {
        // Nhận ra người dùng theo "sub": đổi email ở Google không tạo tài khoản mới và không làm mất tài khoản cũ.
        var existing = new User { Id = Guid.NewGuid(), Email = "cu@example.com", DisplayName = "Người Cũ", GoogleSubject = "1001" };
        GivenValidToken(Identity(subject: "1001", email: "moi@example.com"));
        _repository.Setup(r => r.FindByGoogleSubjectAsync("1001", It.IsAny<CancellationToken>())).ReturnsAsync(existing);
        _tokens.Setup(t => t.CreateAccessToken(existing)).Returns(new IssuedToken("jwt", TokenExpiry));

        var result = await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal("cu@example.com", result.Token!.User.Email);
    }

    // ---- Lần đăng nhập đầu tiên ----

    [Fact]
    public async Task A_first_login_creates_a_customer_linked_to_the_google_subject_with_no_password()
    {
        GivenValidToken(Identity(subject: "1001", email: "  Nguoi.Dung@Example.com "));
        GivenTokensAreIssued();
        User? added = null;
        _repository.Setup(r => r.TryAddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()))
            .Callback<User, CancellationToken>((user, _) => added = user).ReturnsAsync(true);

        var result = await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal(GoogleLoginStatus.Success, result.Status);
        Assert.Equal(("nguoi.dung@example.com", "1001", null, UserRole.Customer, Now.UtcDateTime), (added!.Email, added.GoogleSubject, added.PasswordHash, added.Role, added.CreatedAt));
    }

    [Fact]
    public async Task A_first_login_returns_the_token_and_the_new_user()
    {
        GivenValidToken(Identity());
        GivenTokensAreIssued();
        GivenAddResult();

        var result = await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal(("jwt-cua-toi", TokenExpiry, "nguoi.dung@example.com", "Customer"), (result.Token!.AccessToken, result.Token.ExpiresAt, result.Token.User.Email, result.Token.User.Role));
    }

    [Theory]
    [InlineData("  Người Dùng  ", "nguoi.dung@example.com", "Người Dùng")]
    [InlineData(null, "nguoi.dung@example.com", "nguoi.dung")]
    [InlineData("   ", "nguoi.dung@example.com", "nguoi.dung")]
    public async Task The_display_name_comes_from_google_or_falls_back_to_the_start_of_the_email(string? googleName, string email, string expected)
    {
        GivenValidToken(Identity(email: email, name: googleName));
        GivenTokensAreIssued();
        User? added = null;
        _repository.Setup(r => r.TryAddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()))
            .Callback<User, CancellationToken>((user, _) => added = user).ReturnsAsync(true);

        await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal(expected, added!.DisplayName);
    }

    [Fact]
    public async Task A_display_name_longer_than_the_column_is_cut_to_fit()
    {
        GivenValidToken(Identity(name: new string('Ơ', UserConfiguration.DisplayNameMaxLength + 20)));
        GivenTokensAreIssued();
        User? added = null;
        _repository.Setup(r => r.TryAddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()))
            .Callback<User, CancellationToken>((user, _) => added = user).ReturnsAsync(true);

        await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal(UserConfiguration.DisplayNameMaxLength, added!.DisplayName.Length);
    }

    // ---- Email đã thuộc người khác ----

    [Fact]
    public async Task An_email_already_registered_with_a_password_is_not_merged_into_the_google_login()
    {
        // Nếu tự gộp, kẻ gian đăng ký trước bằng email của nạn nhân (email đăng ký chưa xác minh) sẽ giữ được quyền vào tài khoản mà nạn nhân tưởng là của mình.
        GivenValidToken(Identity());
        GivenAddResult(succeeds: false);

        var result = await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal(GoogleLoginStatus.EmailInUse, result.Status);
        Assert.Null(result.Token);
        _tokens.Verify(t => t.CreateAccessToken(It.IsAny<User>()), Times.Never);
    }

    [Fact]
    public async Task Two_simultaneous_first_logins_of_the_same_person_both_succeed()
    {
        // Request kia đã tạo xong giữa lúc ta kiểm tra và lúc thêm: thêm thất bại vì trùng email, nhưng tìm lại theo "sub" thì có.
        var created = new User { Id = Guid.NewGuid(), Email = "nguoi.dung@example.com", DisplayName = "Người Dùng", GoogleSubject = "1001" };
        GivenValidToken(Identity(subject: "1001"));
        GivenAddResult(succeeds: false);
        _repository.SetupSequence(r => r.FindByGoogleSubjectAsync("1001", It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null)
            .ReturnsAsync(created);
        _tokens.Setup(t => t.CreateAccessToken(created)).Returns(new IssuedToken("jwt", TokenExpiry));

        var result = await NewHandler().Handle(Login(), CancellationToken.None);

        Assert.Equal((GoogleLoginStatus.Success, created.Id), (result.Status, result.Token!.User.Id));
    }

    // ---- Kiểm tra dữ liệu gửi lên ----

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void An_empty_id_token_fails_validation(string idToken)
    {
        var errors = Login(idToken).Validate(new System.ComponentModel.DataAnnotations.ValidationContext(Login(idToken))).ToList();

        Assert.Equal(nameof(GoogleLoginModel.IdToken), errors.Single().MemberNames.Single());
    }

    [Fact]
    public void An_oversized_id_token_fails_validation()
    {
        var command = Login(new string('x', AuthRulesLimits.IdTokenMaxLength + 1));

        Assert.NotEmpty(command.Validate(new System.ComponentModel.DataAnnotations.ValidationContext(command)));
    }

    [Fact]
    public void An_oversized_nonce_fails_validation()
    {
        var command = Login(nonce: new string('n', AuthRulesLimits.NonceMaxLength + 1));

        Assert.Equal(nameof(GoogleLoginModel.Nonce), command.Validate(new System.ComponentModel.DataAnnotations.ValidationContext(command)).Single().MemberNames.Single());
    }

    [Fact]
    public void A_normal_request_passes_validation()
    {
        var command = Login("a.b.c", "nonce");

        Assert.Empty(command.Validate(new System.ComponentModel.DataAnnotations.ValidationContext(command)));
    }
}

/// <summary>Giới hạn của <c>AuthRules</c> (lớp internal): test nhắc lại bằng số cố định để một lần sửa giới hạn phải sửa cả test, không âm thầm đổi hành vi.</summary>
internal static class AuthRulesLimits
{
    public const int IdTokenMaxLength = 8192;
    public const int NonceMaxLength = 256;
}