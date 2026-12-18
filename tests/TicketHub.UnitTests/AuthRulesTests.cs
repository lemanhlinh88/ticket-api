using System.ComponentModel.DataAnnotations;
using TicketHub.Business.Auth.Commands;
using TicketHub.Business.Auth.Models;

namespace TicketHub.UnitTests;

/// <summary>
/// Luật kiểm tra dữ liệu đăng ký, đăng nhập và đổi vai trò. Kiểm qua phương thức Validate công khai của từng lệnh
/// (đúng đường mà ValidationBehavior đi), không mở lớp nội bộ AuthRules ra cho test.
/// </summary>
public class AuthRulesTests
{
    private static RegisterModel ValidRegistration() => new() { Email = "nguoi.dung@example.com", Password = "MatKhau-Manh-1", DisplayName = "Người Dùng" };

    private static string[] Fields(IValidatableObject command) =>
        command.Validate(new ValidationContext(command)).SelectMany(r => r.MemberNames).ToArray();

    private static string[] RegisterErrorFields(RegisterModel model) => Fields(new RegisterCommand(model));

    private static string[] RoleErrorFields(string role, Guid? id = null, Guid? actingUserId = null) =>
        Fields(new UpdateUserRoleCommand(id ?? Guid.NewGuid(), new UpdateUserRoleModel { Role = role }, actingUserId ?? Guid.NewGuid()));

    // ---- Đăng ký ----

    [Fact]
    public void Valid_registration_has_no_errors()
    {
        Assert.Empty(RegisterErrorFields(ValidRegistration()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("khong-phai-email")]
    [InlineData("thieu-ten-mien@")]
    [InlineData("@thieu-ten.vn")]
    [InlineData("co khoang trang@example.com")]
    public void Registration_with_a_bad_email_is_reported_on_Email(string email)
    {
        var model = ValidRegistration();
        model.Email = email;

        Assert.Equal(["Email"], RegisterErrorFields(model));
    }

    [Fact]
    public void Registration_with_an_email_longer_than_the_column_is_reported_on_Email()
    {
        var model = ValidRegistration();
        model.Email = new string('a', 250) + "@b.vn";

        Assert.Equal(["Email"], RegisterErrorFields(model));
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("1234567", false)]
    [InlineData("12345678", true)]
    public void Password_needs_at_least_eight_characters(string password, bool accepted)
    {
        var model = ValidRegistration();
        model.Password = password;

        Assert.Equal(accepted, !RegisterErrorFields(model).Contains("Password"));
    }

    [Theory]
    [InlineData(128, true)]
    [InlineData(129, false)]
    public void Password_is_capped_at_128_characters(int length, bool accepted)
    {
        var model = ValidRegistration();
        model.Password = new string('x', length);

        Assert.Equal(accepted, !RegisterErrorFields(model).Contains("Password"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Registration_without_a_display_name_is_reported_on_DisplayName(string name)
    {
        var model = ValidRegistration();
        model.DisplayName = name;

        Assert.Equal(["DisplayName"], RegisterErrorFields(model));
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void Display_name_is_capped_at_the_column_length(int length, bool accepted)
    {
        var model = ValidRegistration();
        model.DisplayName = new string('a', length);

        Assert.Equal(accepted, !RegisterErrorFields(model).Contains("DisplayName"));
    }

    [Fact]
    public void Every_bad_field_is_reported_at_once()
    {
        Assert.Equal(["Email", "Password", "DisplayName"], RegisterErrorFields(new RegisterModel()));
    }

    // ---- Đăng nhập ----

    [Fact]
    public void Login_with_both_fields_is_accepted_whatever_the_password_strength()
    {
        // Không kiểm tra độ mạnh khi đăng nhập: tài khoản cũ có thể có mật khẩu theo luật cũ, và luật không nên lộ cho người dò.
        Assert.Empty(Fields(new LoginCommand(new LoginModel { Email = "a@b.vn", Password = "1" })));
    }

    [Theory]
    [InlineData("", "MatKhau-Manh-1", "Email")]
    [InlineData("   ", "MatKhau-Manh-1", "Email")]
    [InlineData("a@b.vn", "", "Password")]
    public void Login_missing_a_field_is_reported(string email, string password, string field)
    {
        Assert.Equal([field], Fields(new LoginCommand(new LoginModel { Email = email, Password = password })));
    }

    [Fact]
    public void Login_with_an_absurdly_long_password_is_rejected_before_it_is_hashed()
    {
        var command = new LoginCommand(new LoginModel { Email = "a@b.vn", Password = new string('x', 1_000_000) });

        Assert.Equal(["Password"], Fields(command));
    }

    // ---- Đổi vai trò ----

    [Theory]
    [InlineData("Customer")]
    [InlineData("organizer")]
    [InlineData("ADMIN")]
    [InlineData("  Admin  ")]
    public void Role_names_are_accepted_in_any_case(string role)
    {
        Assert.Empty(RoleErrorFields(role));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Superuser")]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("Admin,Customer")]
    public void Unknown_role_names_numbers_and_lists_are_rejected(string role)
    {
        Assert.Equal(["Role"], RoleErrorFields(role));
    }

    [Fact]
    public void An_invalid_role_error_lists_the_allowed_roles()
    {
        var command = new UpdateUserRoleCommand(Guid.NewGuid(), new UpdateUserRoleModel { Role = "Superuser" }, Guid.NewGuid());

        var error = Assert.Single(command.Validate(new ValidationContext(command)));

        Assert.Contains("Customer", error.ErrorMessage);
        Assert.Contains("Organizer", error.ErrorMessage);
        Assert.Contains("Admin", error.ErrorMessage);
    }

    [Fact]
    public void Changing_your_own_role_is_rejected()
    {
        var me = Guid.NewGuid();

        Assert.Equal(["Id"], RoleErrorFields("Customer", id: me, actingUserId: me));
    }

    [Fact]
    public void Changing_somebody_elses_role_is_accepted()
    {
        Assert.Empty(RoleErrorFields("Organizer", id: Guid.NewGuid(), actingUserId: Guid.NewGuid()));
    }
}