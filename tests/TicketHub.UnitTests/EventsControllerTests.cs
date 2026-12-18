using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using TicketHub.API.Controllers;
using TicketHub.Business.Events.Commands;
using TicketHub.Business.Events.Models;
using TicketHub.Business.Events.Queries;

namespace TicketHub.UnitTests;

/// <summary>
/// EventsController: chỉ kiểm tra việc đổi kết quả của MediatR thành mã HTTP và việc gói request đúng Command hoặc Query.
/// Nghiệp vụ và kiểm tra dữ liệu nằm ở handler và behavior nên đã có test riêng.
/// </summary>
public class EventsControllerTests
{
    private readonly Mock<ISender> _sender = new();
    private readonly EventsController _controller;

    public EventsControllerTests() => _controller = new EventsController(_sender.Object);

    private static EventDto SampleEvent() => new() { Id = Guid.NewGuid(), Name = "Đêm nhạc", Venue = "Nhà hát Lớn", Price = 500_000 };

    // ---- GET /events ----

    [Fact]
    public async Task GetAll_returns_200_with_the_events_from_the_query()
    {
        EventDto[] events = [SampleEvent(), SampleEvent()];
        _sender.Setup(s => s.Send(It.IsAny<GetEventsQuery>(), It.IsAny<CancellationToken>())).ReturnsAsync(events);

        var result = await _controller.GetAll(search: null, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        Assert.Same(events, ok.Value);
    }

    [Fact]
    public async Task GetAll_passes_the_search_keyword_into_the_query()
    {
        _sender.Setup(s => s.Send(It.IsAny<GetEventsQuery>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<EventDto>());

        await _controller.GetAll("hoi thao", CancellationToken.None);

        _sender.Verify(s => s.Send(It.Is<GetEventsQuery>(q => q.Search == "hoi thao"), It.IsAny<CancellationToken>()), Times.Once);
    }

    // ---- GET /events/{id} ----

    [Fact]
    public async Task Get_returns_200_with_the_event_when_found()
    {
        var item = SampleEvent();
        _sender.Setup(s => s.Send(It.Is<GetEventByIdQuery>(q => q.Id == item.Id), It.IsAny<CancellationToken>())).ReturnsAsync(item);

        var result = await _controller.Get(item.Id, CancellationToken.None);

        Assert.Same(item, Assert.IsType<OkObjectResult>(result.Result).Value);
    }

    [Fact]
    public async Task Get_returns_404_when_the_event_does_not_exist()
    {
        _sender.Setup(s => s.Send(It.IsAny<GetEventByIdQuery>(), It.IsAny<CancellationToken>())).ReturnsAsync((EventDto?)null);

        var result = await _controller.Get(Guid.NewGuid(), CancellationToken.None);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    // ---- POST /events ----

    [Fact]
    public async Task Create_returns_201_with_the_created_event_and_a_link_to_it()
    {
        var created = SampleEvent();
        _sender.Setup(s => s.Send(It.IsAny<CreateEventCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(created);

        var result = await _controller.Create(new CreateEventModel(), CancellationToken.None);

        var response = Assert.IsType<CreatedAtActionResult>(result.Result);
        Assert.Equal(StatusCodes.Status201Created, response.StatusCode);
        Assert.Equal(nameof(EventsController.Get), response.ActionName);
        Assert.Equal(created.Id, response.RouteValues?["id"]);
        Assert.Equal("1.0", response.RouteValues?["version"]);
        Assert.Same(created, response.Value);
    }

    [Fact]
    public async Task Create_sends_the_request_body_inside_the_command()
    {
        var model = new CreateEventModel { Name = "Đêm nhạc" };
        _sender.Setup(s => s.Send(It.IsAny<CreateEventCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(SampleEvent());

        await _controller.Create(model, CancellationToken.None);

        _sender.Verify(s => s.Send(It.Is<CreateEventCommand>(c => ReferenceEquals(c.Model, model)), It.IsAny<CancellationToken>()), Times.Once);
    }

    // ---- PUT /events/{id} ----

    [Fact]
    public async Task Update_returns_204_when_the_event_was_updated()
    {
        _sender.Setup(s => s.Send(It.IsAny<UpdateEventCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var result = await _controller.Update(Guid.NewGuid(), new UpdateEventModel(), CancellationToken.None);

        Assert.IsType<NoContentResult>(result);
    }

    [Fact]
    public async Task Update_returns_404_when_the_event_does_not_exist()
    {
        _sender.Setup(s => s.Send(It.IsAny<UpdateEventCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var result = await _controller.Update(Guid.NewGuid(), new UpdateEventModel(), CancellationToken.None);

        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task Update_takes_the_id_from_the_route_and_the_data_from_the_body()
    {
        var id = Guid.NewGuid();
        var model = new UpdateEventModel { Name = "Đổi tên" };
        _sender.Setup(s => s.Send(It.IsAny<UpdateEventCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        await _controller.Update(id, model, CancellationToken.None);

        _sender.Verify(
            s => s.Send(It.Is<UpdateEventCommand>(c => c.Id == id && ReferenceEquals(c.Model, model)), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    // ---- DELETE /events/{id} ----

    [Fact]
    public async Task Delete_returns_204_when_the_event_was_deleted()
    {
        var id = Guid.NewGuid();
        _sender.Setup(s => s.Send(It.Is<DeleteEventCommand>(c => c.Id == id), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var result = await _controller.Delete(id, CancellationToken.None);

        Assert.IsType<NoContentResult>(result);
    }

    [Fact]
    public async Task Delete_returns_404_when_the_event_does_not_exist()
    {
        _sender.Setup(s => s.Send(It.IsAny<DeleteEventCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var result = await _controller.Delete(Guid.NewGuid(), CancellationToken.None);

        Assert.IsType<NotFoundResult>(result);
    }
}