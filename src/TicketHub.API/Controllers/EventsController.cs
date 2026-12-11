using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using TicketHub.API.Models;
using TicketHub.API.Services;

namespace TicketHub.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/events")]
public class EventsController(IEventStore store) : ControllerBase
{
    [HttpGet]
    public ActionResult<IReadOnlyList<EventDto>> GetAll() => Ok(store.GetAll());

    [HttpGet("{id:guid}")]
    public ActionResult<EventDto> Get(Guid id) =>
        store.Get(id) is { } item ? Ok(item) : NotFound();

    [HttpPost]
    public ActionResult<EventDto> Create(CreateEventRequest request)
    {
        var item = store.Create(request);
        return CreatedAtAction(nameof(Get), new { id = item.Id, version = "1.0" }, item);
    }

    [HttpPut("{id:guid}")]
    public IActionResult Update(Guid id, CreateEventRequest request) =>
        store.Update(id, request) ? NoContent() : NotFound();

    [HttpDelete("{id:guid}")]
    public IActionResult Delete(Guid id) =>
        store.Delete(id) ? NoContent() : NotFound();
}
