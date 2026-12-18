using Moq;
using TicketHub.Business.Events.Handlers;
using TicketHub.Business.Events.Models;
using TicketHub.Data.Entities;
using TicketHub.Data.Repositories;

namespace TicketHub.UnitTests;

/// <summary>
/// Handler ở tầng Business: kiểm tra quyết định của handler (gọi hàm nào của repository, trả gì),
/// dùng Moq thay repository nên không phụ thuộc cách lưu trữ.
/// </summary>
public class EventHandlersTests
{
    private static readonly EventDetails StoredEvent = NewStoredEvent(("Phổ thông", 350_000), ("VIP", 900_000));

    private static readonly SaveEventRequest Request = new("Đêm nhạc", new DateTime(2027, 1, 15), "Nhà hát Lớn", 800_000);

    private readonly Mock<IEventRepository> _repository = new();

    private static EventDetails NewStoredEvent(params (string Name, decimal Price)[] ticketTypes)
    {
        var venue = new Venue { Id = Guid.NewGuid(), Name = "Hà Nội" };
        var item = new Event { Id = Guid.NewGuid(), Name = "Hội thảo .NET", StartsAt = new DateTime(2027, 2, 20), VenueId = venue.Id };

        return new EventDetails
        {
            Event = item,
            Venue = venue,
            TicketTypes = ticketTypes
                .Select(t => new TicketType { Id = Guid.NewGuid(), EventId = item.Id, Name = t.Name, Price = t.Price })
                .ToList()
        };
    }

    // ---- GetEventsHandler ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetEvents_with_blank_search_returns_all_without_searching(string? search)
    {
        _repository.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([StoredEvent]);

        var events = await new GetEventsHandler(_repository.Object).HandleAsync(search);

        Assert.Equal(StoredEvent.Event.Id, Assert.Single(events).Id);
        _repository.Verify(r => r.SearchAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetEvents_searches_with_the_trimmed_keyword()
    {
        _repository.Setup(r => r.SearchAsync("hoi thao", It.IsAny<CancellationToken>())).ReturnsAsync([StoredEvent]);

        var events = await new GetEventsHandler(_repository.Object).HandleAsync("  hoi thao  ");

        Assert.Equal("Hội thảo .NET", Assert.Single(events).Name);
    }

    // ---- GetEventByIdHandler ----

    [Fact]
    public async Task GetEventById_maps_every_field_and_shows_the_lowest_ticket_price()
    {
        _repository.Setup(r => r.GetByIdAsync(StoredEvent.Event.Id, It.IsAny<CancellationToken>())).ReturnsAsync(StoredEvent);

        var dto = await new GetEventByIdHandler(_repository.Object).HandleAsync(StoredEvent.Event.Id);

        Assert.Equal(new EventDto(StoredEvent.Event.Id, "Hội thảo .NET", new DateTime(2027, 2, 20), "Hà Nội", 350_000), dto);
    }

    [Fact]
    public async Task GetEventById_shows_price_zero_when_event_has_no_ticket_type()
    {
        var withoutTickets = NewStoredEvent();
        _repository.Setup(r => r.GetByIdAsync(withoutTickets.Event.Id, It.IsAny<CancellationToken>())).ReturnsAsync(withoutTickets);

        var dto = await new GetEventByIdHandler(_repository.Object).HandleAsync(withoutTickets.Event.Id);

        Assert.Equal(0, dto?.Price);
    }

    [Fact]
    public async Task GetEventById_returns_null_when_event_does_not_exist()
    {
        var dto = await new GetEventByIdHandler(_repository.Object).HandleAsync(Guid.NewGuid());

        Assert.Null(dto);
    }

    // ---- CreateEventHandler ----

    [Fact]
    public async Task CreateEvent_saves_the_request_with_a_new_id()
    {
        EventDetails? saved = null;
        _repository
            .Setup(r => r.AddAsync(It.IsAny<EventDetails>(), It.IsAny<CancellationToken>()))
            .Callback<EventDetails, CancellationToken>((e, _) => saved = e)
            .Returns(Task.CompletedTask);

        var dto = await new CreateEventHandler(_repository.Object).HandleAsync(Request);

        Assert.NotEqual(Guid.Empty, dto.Id);
        Assert.Equal(dto.Id, saved?.Event.Id);
        Assert.Equal("Đêm nhạc", saved?.Event.Name);
    }

    [Fact]
    public async Task CreateEvent_stores_the_price_as_the_default_ticket_type_and_the_venue_by_name()
    {
        EventDetails? saved = null;
        _repository
            .Setup(r => r.AddAsync(It.IsAny<EventDetails>(), It.IsAny<CancellationToken>()))
            .Callback<EventDetails, CancellationToken>((e, _) => saved = e)
            .Returns(Task.CompletedTask);

        var dto = await new CreateEventHandler(_repository.Object).HandleAsync(Request);

        var ticketType = Assert.Single(saved!.TicketTypes);
        Assert.Equal("Phổ thông", ticketType.Name);
        Assert.Equal(800_000, ticketType.Price);
        Assert.Equal("Nhà hát Lớn", saved.Venue.Name);
        Assert.Equal(800_000, dto.Price);
    }

    // ---- UpdateEventHandler ----

    [Fact]
    public async Task UpdateEvent_returns_false_when_repository_finds_no_event()
    {
        _repository.Setup(r => r.UpdateAsync(It.IsAny<EventDetails>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var updated = await new UpdateEventHandler(_repository.Object).HandleAsync(Guid.NewGuid(), Request);

        Assert.False(updated);
    }

    [Fact]
    public async Task UpdateEvent_saves_new_data_under_the_same_id()
    {
        _repository.Setup(r => r.UpdateAsync(It.IsAny<EventDetails>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var updated = await new UpdateEventHandler(_repository.Object).HandleAsync(StoredEvent.Event.Id, Request);

        Assert.True(updated);
        _repository.Verify(
            r => r.UpdateAsync(
                It.Is<EventDetails>(e => e.Event.Id == StoredEvent.Event.Id && e.Event.Name == "Đêm nhạc" && e.TicketTypes.Single().Price == 800_000),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    // ---- DeleteEventHandler ----

    [Fact]
    public async Task DeleteEvent_returns_false_when_event_does_not_exist()
    {
        var deleted = await new DeleteEventHandler(_repository.Object).HandleAsync(Guid.NewGuid());

        Assert.False(deleted);
    }

    [Fact]
    public async Task DeleteEvent_returns_true_when_repository_deleted_the_event()
    {
        var id = Guid.NewGuid();
        _repository.Setup(r => r.DeleteAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var deleted = await new DeleteEventHandler(_repository.Object).HandleAsync(id);

        Assert.True(deleted);
    }
}