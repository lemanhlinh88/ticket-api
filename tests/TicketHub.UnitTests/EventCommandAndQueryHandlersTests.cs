using Moq;
using TicketHub.Business.Events.Commands;
using TicketHub.Business.Events.Models;
using TicketHub.Business.Events.Queries;
using TicketHub.Data.Entities;
using TicketHub.Data.Repositories;

namespace TicketHub.UnitTests;

/// <summary>
/// Handler của Command và Query ở tầng Business: kiểm tra quyết định của handler (gọi hàm nào của repository, trả gì),
/// dùng Moq thay repository nên không phụ thuộc cách lưu trữ. Việc kiểm tra dữ liệu đầu vào không nằm ở đây
/// mà ở ValidationBehavior (xem ValidationBehaviorTests và MediatorPipelineTests).
/// </summary>
public class EventCommandAndQueryHandlersTests
{
    private static readonly EventDetails StoredEvent = NewStoredEvent(("Phổ thông", 350_000), ("VIP", 900_000));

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

    // ---- GetEventsQueryHandler ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetEvents_with_blank_search_returns_all_without_searching(string? search)
    {
        _repository.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([StoredEvent]);

        var events = await new GetEventsQuery.Handler(_repository.Object).Handle(new GetEventsQuery(search), CancellationToken.None);

        Assert.Equal(StoredEvent.Event.Id, Assert.Single(events).Id);
        _repository.Verify(r => r.SearchAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetEvents_searches_with_the_trimmed_keyword()
    {
        _repository.Setup(r => r.SearchAsync("hoi thao", It.IsAny<CancellationToken>())).ReturnsAsync([StoredEvent]);

        var events = await new GetEventsQuery.Handler(_repository.Object).Handle(new GetEventsQuery("  hoi thao  "), CancellationToken.None);

        Assert.Equal("Hội thảo .NET", Assert.Single(events).Name);
    }

    // ---- GetEventByIdQueryHandler ----

    [Fact]
    public async Task GetEventById_maps_every_field_and_shows_the_lowest_ticket_price()
    {
        _repository.Setup(r => r.GetByIdAsync(StoredEvent.Event.Id, It.IsAny<CancellationToken>())).ReturnsAsync(StoredEvent);

        var dto = await new GetEventByIdQuery.Handler(_repository.Object).Handle(new GetEventByIdQuery(StoredEvent.Event.Id), CancellationToken.None);

        Assert.Equal(StoredEvent.Event.Id, dto?.Id);
        Assert.Equal("Hội thảo .NET", dto?.Name);
        Assert.Equal(new DateTime(2027, 2, 20), dto?.StartsAt);
        Assert.Equal("Hà Nội", dto?.Venue);
        Assert.Equal(350_000, dto?.Price);
    }

    [Fact]
    public async Task GetEventById_shows_price_zero_when_event_has_no_ticket_type()
    {
        var withoutTickets = NewStoredEvent();
        _repository.Setup(r => r.GetByIdAsync(withoutTickets.Event.Id, It.IsAny<CancellationToken>())).ReturnsAsync(withoutTickets);

        var dto = await new GetEventByIdQuery.Handler(_repository.Object).Handle(new GetEventByIdQuery(withoutTickets.Event.Id), CancellationToken.None);

        Assert.Equal(0, dto?.Price);
    }

    [Fact]
    public async Task GetEventById_returns_null_when_event_does_not_exist()
    {
        var dto = await new GetEventByIdQuery.Handler(_repository.Object).Handle(new GetEventByIdQuery(Guid.NewGuid()), CancellationToken.None);

        Assert.Null(dto);
    }

    // ---- CreateEventCommandHandler ----

    private static readonly CreateEventCommand CreateCommand = EventTestData.Create("Đêm nhạc", new DateTime(2027, 1, 15), "Nhà hát Lớn", 800_000);

    [Fact]
    public async Task CreateEvent_saves_the_command_with_a_new_id()
    {
        EventDetails? saved = null;
        _repository
            .Setup(r => r.AddAsync(It.IsAny<EventDetails>(), It.IsAny<CancellationToken>()))
            .Callback<EventDetails, CancellationToken>((e, _) => saved = e)
            .Returns(Task.CompletedTask);

        var dto = await new CreateEventCommand.Handler(_repository.Object).Handle(CreateCommand, CancellationToken.None);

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

        var dto = await new CreateEventCommand.Handler(_repository.Object).Handle(CreateCommand, CancellationToken.None);

        var ticketType = Assert.Single(saved!.TicketTypes);
        Assert.Equal("Phổ thông", ticketType.Name);
        Assert.Equal(800_000, ticketType.Price);
        Assert.Equal("Nhà hát Lớn", saved.Venue.Name);
        Assert.Equal(800_000, dto.Price);
    }

    [Fact]
    public async Task CreateEvent_trims_spaces_around_name_and_venue()
    {
        EventDetails? saved = null;
        _repository
            .Setup(r => r.AddAsync(It.IsAny<EventDetails>(), It.IsAny<CancellationToken>()))
            .Callback<EventDetails, CancellationToken>((e, _) => saved = e)
            .Returns(Task.CompletedTask);
        var command = EventTestData.Create("  Đêm nhạc  ", new DateTime(2027, 1, 15), "  Nhà hát Lớn ", 1);

        await new CreateEventCommand.Handler(_repository.Object).Handle(command, CancellationToken.None);

        Assert.Equal("Đêm nhạc", saved?.Event.Name);
        Assert.Equal("Nhà hát Lớn", saved?.Venue.Name);
    }

    // ---- UpdateEventCommandHandler ----

    private static UpdateEventCommand UpdateCommand(Guid id) => EventTestData.Update(id, "Đêm nhạc", new DateTime(2027, 1, 15), "Nhà hát Lớn", 800_000);

    [Fact]
    public async Task UpdateEvent_returns_false_when_repository_finds_no_event()
    {
        _repository.Setup(r => r.UpdateAsync(It.IsAny<EventDetails>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var updated = await new UpdateEventCommand.Handler(_repository.Object).Handle(UpdateCommand(Guid.NewGuid()), CancellationToken.None);

        Assert.False(updated);
    }

    [Fact]
    public async Task UpdateEvent_saves_new_data_under_the_same_id()
    {
        _repository.Setup(r => r.UpdateAsync(It.IsAny<EventDetails>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var updated = await new UpdateEventCommand.Handler(_repository.Object).Handle(UpdateCommand(StoredEvent.Event.Id), CancellationToken.None);

        Assert.True(updated);
        _repository.Verify(
            r => r.UpdateAsync(
                It.Is<EventDetails>(e => e.Event.Id == StoredEvent.Event.Id && e.Event.Name == "Đêm nhạc" && e.TicketTypes.Single().Price == 800_000),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    // ---- DeleteEventCommandHandler ----

    [Fact]
    public async Task DeleteEvent_returns_false_when_event_does_not_exist()
    {
        var deleted = await new DeleteEventCommand.Handler(_repository.Object).Handle(new DeleteEventCommand(Guid.NewGuid()), CancellationToken.None);

        Assert.False(deleted);
    }

    [Fact]
    public async Task DeleteEvent_returns_true_when_repository_deleted_the_event()
    {
        var id = Guid.NewGuid();
        _repository.Setup(r => r.DeleteAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var deleted = await new DeleteEventCommand.Handler(_repository.Object).Handle(new DeleteEventCommand(id), CancellationToken.None);

        Assert.True(deleted);
    }
}