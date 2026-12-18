using System.Reflection;
using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using TicketHub.API.Controllers;
using TicketHub.Business.Auth;
using TicketHub.Business.Auth.Commands;
using TicketHub.Business.Auth.Models;

namespace TicketHub.UnitTests;

/// <summary>
/// AuthController và UsersController: đổi kết quả của MediatR thành mã HTTP và lấy danh tính người gọi từ token.
/// Có thêm nhóm test khóa chặt các thuộc tính phân quyền: gỡ nhầm một [Authorize] là test đỏ ngay.
/// </summary>
public class AuthControllersTests
{
    private readonly Mock<ISender> _sender = new();

    private static ControllerContext ContextFor(params Claim[] claims) => new()
    {
        HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType: "Test", nameType: AuthClaims.Name, roleType: AuthClaims.Role))
        }
    };

    private static Claim[] SignedInAs(Guid id, string role = "Customer") =>
    [
        new(AuthClaims.Subject, id.ToString()),
        new(AuthClaims.Email, "nguoi.dung@example.com"),
        new(AuthClaims.Name, "Người Dùng"),
        new(AuthClaims.Role, role)
    ];

    private AuthController NewAuthController(params Claim[] claims) => new(_sender.Object) { ControllerContext = ContextFor(claims) };

    private UsersController NewUsersController(params Claim[] claims) => new(_sender.Object) { ControllerContext = ContextFor(claims) };

    // ---- POST register ----

    [Fact]
    public async Task Register_returns_201_with_the_new_user()
    {
        var user = new UserDto { Id = Guid.NewGuid(), Email = "a@b.vn", DisplayName = "A", Role = "Customer" };
        _sender.Setup(s => s.Send(It.IsAny<RegisterCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(user);

        var result = await NewAuthController().Register(new RegisterModel(), CancellationToken.None);

        var created = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal((StatusCodes.Status201Created, user), (created.StatusCode, created.Value));
    }

    [Fact]
    public async Task Register_wraps_the_model_in_a_command()
    {
        var model = new RegisterModel { Email = "a@b.vn" };
        _sender.Setup(s => s.Send(It.IsAny<RegisterCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(new UserDto());

        await NewAuthController().Register(model, CancellationToken.None);

        _sender.Verify(s => s.Send(It.Is<RegisterCommand>(c => ReferenceEquals(c.Model, model)), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Register_returns_409_when_the_email_is_taken()
    {
        _sender.Setup(s => s.Send(It.IsAny<RegisterCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync((UserDto?)null);

        var result = await NewAuthController().Register(new RegisterModel(), CancellationToken.None);

        var problem = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status409Conflict, problem.StatusCode);
    }

    // ---- POST login ----

    [Fact]
    public async Task Login_returns_200_with_the_token()
    {
        var token = new TokenDto { AccessToken = "abc" };
        _sender.Setup(s => s.Send(It.IsAny<LoginCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(token);

        var result = await NewAuthController().Login(new LoginModel(), CancellationToken.None);

        Assert.Same(token, Assert.IsType<OkObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task Login_returns_401_for_wrong_credentials()
    {
        _sender.Setup(s => s.Send(It.IsAny<LoginCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync((TokenDto?)null);

        var result = await NewAuthController().Login(new LoginModel(), CancellationToken.None);

        Assert.Equal(StatusCodes.Status401Unauthorized, Assert.IsType<ObjectResult>(result.Result).StatusCode);
    }

    // ---- GET me ----

    [Fact]
    public void Me_returns_the_identity_stored_in_the_token()
    {
        var id = Guid.NewGuid();

        var result = NewAuthController(SignedInAs(id, "Organizer")).Me();

        var user = Assert.IsType<UserDto>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal((id, "nguoi.dung@example.com", "Người Dùng", "Organizer"), (user.Id, user.Email, user.DisplayName, user.Role));
    }

    [Fact]
    public void Me_returns_401_when_the_token_has_no_usable_user_id()
    {
        var result = NewAuthController(new Claim(AuthClaims.Subject, "khong-phai-guid")).Me();

        Assert.IsType<UnauthorizedResult>(result.Result);
    }

    // ---- PUT users/{id}/role ----

    [Fact]
    public async Task UpdateRole_returns_204_and_sends_the_target_the_role_and_the_acting_admin_taken_from_the_token()
    {
        var admin = Guid.NewGuid();
        var target = Guid.NewGuid();
        var model = new UpdateUserRoleModel { Role = "Organizer" };
        _sender.Setup(s => s.Send(It.IsAny<UpdateUserRoleCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var result = await NewUsersController(SignedInAs(admin, "Admin")).UpdateRole(target, model, CancellationToken.None);

        Assert.IsType<NoContentResult>(result);
        _sender.Verify(
            s => s.Send(It.Is<UpdateUserRoleCommand>(c => c.Id == target && c.ActingUserId == admin && ReferenceEquals(c.Model, model)), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task UpdateRole_returns_404_when_the_user_does_not_exist()
    {
        _sender.Setup(s => s.Send(It.IsAny<UpdateUserRoleCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var result = await NewUsersController(SignedInAs(Guid.NewGuid(), "Admin")).UpdateRole(Guid.NewGuid(), new UpdateUserRoleModel(), CancellationToken.None);

        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task UpdateRole_returns_401_and_sends_nothing_when_the_token_has_no_user_id()
    {
        var result = await NewUsersController().UpdateRole(Guid.NewGuid(), new UpdateUserRoleModel(), CancellationToken.None);

        Assert.IsType<UnauthorizedResult>(result);
        _sender.Verify(s => s.Send(It.IsAny<UpdateUserRoleCommand>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ---- Khóa chặt phân quyền ----

    private static AuthorizeAttribute? AuthorizeOn(Type controller, string method) =>
        controller.GetMethod(method)!.GetCustomAttribute<AuthorizeAttribute>();

    [Theory]
    [InlineData(nameof(EventsController.GetAll))]
    [InlineData(nameof(EventsController.Get))]
    public void Reading_events_needs_no_login(string method)
    {
        Assert.Null(AuthorizeOn(typeof(EventsController), method));
        Assert.Null(typeof(EventsController).GetCustomAttribute<AuthorizeAttribute>());
    }

    [Theory]
    [InlineData(nameof(EventsController.Create))]
    [InlineData(nameof(EventsController.Update))]
    [InlineData(nameof(EventsController.Delete))]
    public void Changing_events_needs_an_organizer_or_an_admin_and_nobody_else(string method)
    {
        var authorize = AuthorizeOn(typeof(EventsController), method);

        Assert.NotNull(authorize);
        Assert.Equal(new[] { "Admin", "Organizer" }, authorize.Roles!.Split(',').Order());
    }

    [Fact]
    public void Managing_users_is_for_admins_only()
    {
        var authorize = typeof(UsersController).GetCustomAttribute<AuthorizeAttribute>();

        Assert.Equal(AuthRoles.Admin, authorize?.Roles);
    }

    [Theory]
    [InlineData(nameof(AuthController.Register))]
    [InlineData(nameof(AuthController.Login))]
    public void Register_and_login_are_open_to_anonymous_callers(string method)
    {
        Assert.NotNull(typeof(AuthController).GetMethod(method)!.GetCustomAttribute<AllowAnonymousAttribute>());
    }

    [Fact]
    public void Me_is_open_to_every_user_role_but_not_to_service_accounts()
    {
        var authorize = AuthorizeOn(typeof(AuthController), nameof(AuthController.Me));

        Assert.NotNull(authorize);
        Assert.Equal(AuthRoles.AnyUser, authorize.Roles);
        Assert.DoesNotContain(AuthRoles.Service, authorize.Roles!.Split(","));
    }
}