using Asp.Versioning;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TicketHub.Business.Auth;
using TicketHub.Business.Events.Commands;
using TicketHub.Business.Events.Models;
using TicketHub.Business.Events.Queries;

namespace TicketHub.API.Controllers;

/// <summary>
/// API sự kiện. Mọi đường dẫn bắt đầu bằng /api/v1/events (ghép từ [Route] bên dưới và [ApiVersion]).
/// Controller chỉ nhận request, gói thành Command hoặc Query rồi gửi qua MediatR (<see cref="ISender"/>), và đổi kết quả thành mã HTTP.
/// Việc kiểm tra dữ liệu và ghi log nằm ở Pipeline Behavior, nghiệp vụ nằm ở handler (TicketHub.Business).
/// Xem sự kiện (GET) ai cũng được; tạo, sửa, xóa cần token của Ban tổ chức hoặc Admin (B7): không có token thì 401, sai vai trò thì 403.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/events")]
public class EventsController(ISender sender) : ControllerBase
{
    /// <summary>
    /// GET /api/v1/events — lấy danh sách sự kiện.
    /// GET /api/v1/events?search=hoi thao — chỉ lấy sự kiện có tên hoặc địa điểm khớp từ khóa.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<EventDto>>> GetAll([FromQuery] string? search, CancellationToken cancellationToken)
    {
        IReadOnlyList<EventDto> events = await sender.Send(new GetEventsQuery(search), cancellationToken);

        return Ok(events);
    }

    /// <summary>GET /api/v1/events/{id} — lấy một sự kiện theo id.</summary>
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<EventDto>> Get(Guid id, CancellationToken cancellationToken)
    {
        EventDto? item = await sender.Send(new GetEventByIdQuery(id), cancellationToken);

        if (item is null)
        {
            // Không có sự kiện mang id này: 404 Not Found.
            return NotFound();
        }
        else
        {
            // Tìm thấy: 200 OK kèm dữ liệu.
            return Ok(item);
        }
    }

    /// <summary>POST /api/v1/events — tạo sự kiện mới. Dữ liệu sai thì trả 400 kèm lỗi theo từng trường.</summary>
    [HttpPost]
    [Authorize(Roles = AuthRoles.OrganizerOrAdmin)]
    public async Task<ActionResult<EventDto>> Create(CreateEventModel model, CancellationToken cancellationToken)
    {
        EventDto item = await sender.Send(new CreateEventCommand(model), cancellationToken);

        // 201 Created, kèm header Location trỏ tới GET /api/v1/events/{id} của sự kiện vừa tạo.
        return CreatedAtAction(nameof(Get), new { id = item.Id, version = "1.0" }, item);
    }

    /// <summary>PUT /api/v1/events/{id} — sửa thông tin một sự kiện. Dữ liệu sai thì trả 400 kèm lỗi theo từng trường.</summary>
    [HttpPut("{id:guid}")]
    [Authorize(Roles = AuthRoles.OrganizerOrAdmin)]
    public async Task<IActionResult> Update(Guid id, UpdateEventModel model, CancellationToken cancellationToken)
    {
        bool updated = await sender.Send(new UpdateEventCommand(id, model), cancellationToken);

        if (updated)
        {
            // Sửa thành công: 204 No Content (không cần trả lại dữ liệu).
            return NoContent();
        }
        else
        {
            // Không có sự kiện mang id này: 404 Not Found.
            return NotFound();
        }
    }

    /// <summary>DELETE /api/v1/events/{id} — xóa một sự kiện.</summary>
    [HttpDelete("{id:guid}")]
    [Authorize(Roles = AuthRoles.OrganizerOrAdmin)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        bool deleted = await sender.Send(new DeleteEventCommand(id), cancellationToken);

        if (deleted)
        {
            // Xóa thành công: 204 No Content.
            return NoContent();
        }
        else
        {
            // Không có sự kiện mang id này: 404 Not Found.
            return NotFound();
        }
    }
}