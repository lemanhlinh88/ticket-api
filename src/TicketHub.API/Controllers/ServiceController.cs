using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TicketHub.Business.Auth;

namespace TicketHub.API.Controllers;

/// <summary>Endpoint dành cho dịch vụ khác (token client credentials). Người dùng, kể cả Admin, không vào được.</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/service")]
[Authorize(Roles = AuthRoles.Service)]
public class ServiceController : ControllerBase
{
    /// <summary>GET /api/v1/service/ping — cho dịch vụ kiểm tra token của mình dùng được, và biết API nhận ra mình là ai.</summary>
    [HttpGet("ping")]
    public ActionResult<object> Ping() => Ok(new { clientId = User.FindFirst(AuthClaims.ClientId)?.Value });
}