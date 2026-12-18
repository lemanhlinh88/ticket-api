using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using TicketHub.Business.Events.Handlers;
using TicketHub.Business.Events.Models;

namespace TicketHub.API.Controllers;

/// <summary>
/// API sự kiện. Mọi đường dẫn bắt đầu bằng /api/v1/events (ghép từ [Route] bên dưới và [ApiVersion]).
/// Controller chỉ nhận request, gọi handler ở TicketHub.Business, rồi đổi kết quả thành mã HTTP.
/// Mỗi action nhận đúng handler nó cần qua [FromServices], nên controller không phải giữ 5 handler trong constructor.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/events")]
public class EventsController : ControllerBase
{
    /// <summary>
    /// GET /api/v1/events — lấy danh sách sự kiện.
    /// GET /api/v1/events?search=hoi thao — chỉ lấy sự kiện có tên hoặc địa điểm khớp từ khóa.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<EventDto>>> GetAll(
        [FromQuery] string? search,
        [FromServices] GetEventsHandler handler,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<EventDto> events = await handler.HandleAsync(search, cancellationToken);

        return Ok(events);
    }

    /// <summary>GET /api/v1/events/{id} — lấy một sự kiện theo id.</summary>
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<EventDto>> Get(Guid id, [FromServices] GetEventByIdHandler handler, CancellationToken cancellationToken)
    {
        EventDto? item = await handler.HandleAsync(id, cancellationToken);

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

    /// <summary>POST /api/v1/events — tạo sự kiện mới.</summary>
    [HttpPost]
    public async Task<ActionResult<EventDto>> Create(SaveEventRequest request, [FromServices] CreateEventHandler handler, CancellationToken cancellationToken)
    {
        EventDto item = await handler.HandleAsync(request, cancellationToken);

        // 201 Created, kèm header Location trỏ tới GET /api/v1/events/{id} của sự kiện vừa tạo.
        return CreatedAtAction(nameof(Get), new { id = item.Id, version = "1.0" }, item);
    }

    /// <summary>PUT /api/v1/events/{id} — sửa toàn bộ thông tin một sự kiện.</summary>
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, SaveEventRequest request, [FromServices] UpdateEventHandler handler, CancellationToken cancellationToken)
    {
        bool updated = await handler.HandleAsync(id, request, cancellationToken);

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
    public async Task<IActionResult> Delete(Guid id, [FromServices] DeleteEventHandler handler, CancellationToken cancellationToken)
    {
        bool deleted = await handler.HandleAsync(id, cancellationToken);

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
