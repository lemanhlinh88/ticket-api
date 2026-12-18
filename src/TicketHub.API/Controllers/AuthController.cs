using Asp.Versioning;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TicketHub.API.Infrastructure;
using TicketHub.Business.Auth;
using TicketHub.Business.Auth.Commands;
using TicketHub.Business.Auth.Models;

namespace TicketHub.API.Controllers;

/// <summary>
/// Đăng ký, đăng nhập và xem thông tin người đang đăng nhập (đường dẫn bắt đầu bằng /api/v1/auth).
/// Cũng chỉ nhận request, gửi qua MediatR và đổi kết quả thành mã HTTP, giống <see cref="EventsController"/>.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/auth")]
public class AuthController(ISender sender) : ControllerBase
{
    /// <summary>POST /api/v1/auth/register — đăng ký tài khoản Khách. Email đã dùng thì 409; dữ liệu sai thì 400.</summary>
    [HttpPost("register")]
    [AllowAnonymous]
    public async Task<ActionResult<UserDto>> Register([FromBody] RegisterModel model, CancellationToken cancellationToken)
    {
        UserDto? user = await sender.Send(new RegisterCommand(model), cancellationToken);

        if (user is null)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "Email này đã được đăng ký.");
        }

        return StatusCode(StatusCodes.Status201Created, user);
    }

    /// <summary>
    /// POST /api/v1/auth/login — trả access token. Email không tồn tại và mật khẩu sai cùng nhận 401 với cùng một thông báo.
    /// </summary>
    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<ActionResult<TokenDto>> Login([FromBody] LoginModel model, CancellationToken cancellationToken)
    {
        TokenDto? token = await sender.Send(new LoginCommand(model), cancellationToken);

        if (token is null)
        {
            return Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Email hoặc mật khẩu không đúng.");
        }

        return Ok(token);
    }

    /// <summary>GET /api/v1/auth/me — thông tin người đang đăng nhập, đọc từ token (không hỏi database). Không có token hợp lệ thì 401.</summary>
    [HttpGet("me")]
    [Authorize]
    public ActionResult<UserDto> Me()
    {
        if (!User.TryGetId(out Guid id))
        {
            return Unauthorized();
        }

        return Ok(new UserDto
        {
            Id = id,
            Email = User.FindFirst(AuthClaims.Email)?.Value ?? string.Empty,
            DisplayName = User.FindFirst(AuthClaims.Name)?.Value ?? string.Empty,
            Role = User.FindFirst(AuthClaims.Role)?.Value ?? string.Empty
        });
    }
}