using Asp.Versioning;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TicketHub.Business.Auth;
using TicketHub.Business.TicketConfigs;
using TicketHub.Business.TicketConfigs.Queries;

namespace TicketHub.API.Controllers;

/// <summary>
/// Tập tin cấu hình vé đã ký số XML (B12), đường dẫn bắt đầu bằng /api/v1/ticket-configs.
/// Xuất bản đã ký chỉ dành cho Ban tổ chức và Admin; kiểm tra chữ ký cần đăng nhập (kể cả tài khoản dịch vụ); khóa công khai thì ai cũng lấy được.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/ticket-configs")]
public class TicketConfigsController(ISender sender) : ControllerBase
{
    /// <summary>Kích thước tối đa của thân request kiểm tra chữ ký. Lớn hơn mức này bị từ chối ngay, trước khi đọc nội dung.</summary>
    private const long MaxVerifyRequestBytes = 1_048_576;

    /// <summary>GET /api/v1/ticket-configs/events/{eventId} — tập tin XML cấu hình vé của sự kiện, đã ký. Không có sự kiện thì 404.</summary>
    [HttpGet("events/{eventId:guid}")]
    [Authorize(Roles = AuthRoles.OrganizerOrAdmin)]
    [Produces("application/xml")]
    public async Task<IActionResult> Get(Guid eventId, CancellationToken cancellationToken)
    {
        string? xml = await sender.Send(new GetSignedTicketConfigQuery(eventId), cancellationToken);

        return xml is null ? NotFound() : Content(xml, "application/xml; charset=utf-8");
    }

    /// <summary>
    /// POST /api/v1/ticket-configs/verify — kiểm tra chữ ký. Luôn trả 200 kèm kết quả (isValid, status, message); tài liệu sai là kết quả chứ không phải lỗi request.
    /// Thiếu nội dung thì 400.
    /// </summary>
    [HttpPost("verify")]
    [Authorize]
    [RequestSizeLimit(MaxVerifyRequestBytes)]
    public async Task<ActionResult<TicketConfigVerificationDto>> Verify([FromBody] VerifyTicketConfigModel model, CancellationToken cancellationToken)
    {
        return Ok(await sender.Send(new VerifyTicketConfigQuery(model), cancellationToken));
    }

    /// <summary>GET /api/v1/ticket-configs/public-key — khóa công khai (PEM) để bên ngoài tự kiểm tra chữ ký. Ai cũng gọi được.</summary>
    [HttpGet("public-key")]
    [AllowAnonymous]
    public async Task<ActionResult<SigningPublicKeyDto>> GetPublicKey(CancellationToken cancellationToken)
    {
        return Ok(await sender.Send(new GetSigningPublicKeyQuery(), cancellationToken));
    }
}