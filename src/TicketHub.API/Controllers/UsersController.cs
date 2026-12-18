using Asp.Versioning;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TicketHub.API.Infrastructure;
using TicketHub.Business.Auth;
using TicketHub.Business.Auth.Commands;
using TicketHub.Business.Auth.Models;

namespace TicketHub.API.Controllers;

/// <summary>Quản lý người dùng, chỉ dành cho Admin (đường dẫn bắt đầu bằng /api/v1/users).</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/users")]
[Authorize(Roles = AuthRoles.Admin)]
public class UsersController(ISender sender) : ControllerBase
{
    /// <summary>
    /// PUT /api/v1/users/{id}/role — đổi vai trò (Customer, Organizer, Admin). Không có người dùng thì 404; vai trò sai hoặc
    /// tự đổi vai trò của chính mình thì 400. Vai trò mới có hiệu lực ở lần đăng nhập sau của người đó.
    /// </summary>
    [HttpPut("{id:guid}/role")]
    public async Task<IActionResult> UpdateRole(Guid id, [FromBody] UpdateUserRoleModel model, CancellationToken cancellationToken)
    {
        // Id người thực hiện lấy từ token, không từ dữ liệu client gửi.
        if (!User.TryGetId(out Guid actingUserId))
        {
            return Unauthorized();
        }

        bool updated = await sender.Send(new UpdateUserRoleCommand(id, model, actingUserId), cancellationToken);

        return updated ? NoContent() : NotFound();
    }
}