using AutoMapper;
using Moq;
using TicketHub.Business.Events.Commands;
using TicketHub.Business.Events.Models;
using TicketHub.Business.Events.Queries;
using TicketHub.Business.Notifications;
using TicketHub.Data.Entities;
using TicketHub.Data.Repositories;
using static TicketHub.UnitTests.EventTestData;

namespace TicketHub.UnitTests;

/// <summary>
/// Handler của Command và Query ở tầng Business: kiểm tra quyết định của handler (gọi hàm nào của repository, trả gì),
/// dùng Moq thay repository và AutoMapper thật. Việc kiểm tra dữ liệu đầu vào nằm ở ValidationBehavior
/// (xem EventRulesTests, ValidationBehaviorTests, MediatorPipelineTests), cách map nằm ở EventProfileTests.
/// </summary>
public class EventCommandAndQueryHandlersTests
{
    private static readonly IMapper Mapper = TestMapper.Create();

    private readonly Mock<IEventRepository> _repository = new();
    private readonly Mock<IEventNotifier> _notifier = new();

    private static EventDetails NewStoredEvent(params (string Name, decimal Price)[] ticketTypes)
    {
        var venue = new Venue { Id = Guid.NewGuid(), Name = "Hà Nội" };
        var item = new Event { Id = Guid.NewGuid(), Name = "Hội thảo .NET", StartsAt = new DateTime(2027, 2, 20), VenueId = venue.Id };

        return new EventDetails
        {
            Event = item,
            Venue = venue,
            TicketTypes = ticketTypes
                .Select(t => new TicketType { Id = Guid.NewGuid(), EventId = item.Id, Name = t.Name, Price = t.Price, Quantity = 50 })
                .ToList()
        };
    }

    private EventDetails StoredEvent { get; } = NewStoredEvent(("Phổ thông", 350_000), ("VIP", 900_000));

    // ---- GetEventsQuery.Handler ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetEvents_with_blank_search_returns_all_without_searching(string? search)
    {
        _repository.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([StoredEvent]);

        var events = await new GetEventsQuery.Handler(_repository.Object, Mapper).Handle(new GetEventsQuery(search), CancellationToken.None);

        Assert.Equal(StoredEvent.Event.Id, Assert.Single(events).Id);
        _repository.Verify(r => r.SearchAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetEvents_searches_with_the_trimmed_keyword()
    {
        _repository.Setup(r => r.SearchAsync("hoi thao", It.IsAny<CancellationToken>())).ReturnsAsync([StoredEvent]);

        var events = await new GetEventsQuery.Handler(_repository.Object, Mapper).Handle(new GetEventsQuery("  hoi thao  "), CancellationToken.None);

        Assert.Equal("Hội thảo .NET", Assert.Single(events).Name);
    }

    [Fact]
    public async Task GetEvents_returns_empty_list_when_nothing_matches()
    {
        _repository.Setup(r => r.SearchAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);

        var events = await new GetEventsQuery.Handler(_repository.Object, Mapper).Handle(new GetEventsQuery("không có"), CancellationToken.None);

        Assert.Empty(events);
    }

    // ---- GetEventByIdQuery.Handler ----

    [Fact]
    public async Task GetEventById_maps_every_field_and_shows_the_lowest_ticket_price()
    {
        _repository.Setup(r => r.GetByIdAsync(StoredEvent.Event.Id, It.IsAny<CancellationToken>())).ReturnsAsync(StoredEvent);

        var dto = await new GetEventByIdQuery.Handler(_repository.Object, Mapper).Handle(new GetEventByIdQuery(StoredEvent.Event.Id), CancellationToken.None);

        Assert.Equal(StoredEvent.Event.Id, dto?.Id);
        Assert.Equal("Hội thảo .NET", dto?.Name);
        Assert.Equal(new DateTime(2027, 2, 20), dto?.StartsAt);
        Assert.Equal("Hà Nội", dto?.Venue);
        Assert.Equal(350_000, dto?.Price);
    }

    [Fact]
    public async Task GetEventById_lists_every_ticket_type()
    {
        _repository.Setup(r => r.GetByIdAsync(StoredEvent.Event.Id, It.IsAny<CancellationToken>())).ReturnsAsync(StoredEvent);

        var dto = await new GetEventByIdQuery.Handler(_repository.Object, Mapper).Handle(new GetEventByIdQuery(StoredEvent.Event.Id), CancellationToken.None);

        Assert.Equal(["Phổ thông", "VIP"], dto!.TicketTypes.Select(t => t.Name));
    }

    [Fact]
    public async Task GetEventById_shows_price_zero_when_event_has_no_ticket_type()
    {
        var withoutTickets = NewStoredEvent();
        _repository.Setup(r => r.GetByIdAsync(withoutTickets.Event.Id, It.IsAny<CancellationToken>())).ReturnsAsync(withoutTickets);

        var dto = await new GetEventByIdQuery.Handler(_repository.Object, Mapper).Handle(new GetEventByIdQuery(withoutTickets.Event.Id), CancellationToken.None);

        Assert.Equal(0, dto?.Price);
    }

    [Fact]
    public async Task GetEventById_returns_null_when_event_does_not_exist()
    {
        var dto = await new GetEventByIdQuery.Handler(_repository.Object, Mapper).Handle(new GetEventByIdQuery(Guid.NewGuid()), CancellationToken.None);

        Assert.Null(dto);
    }

    // ---- CreateEventCommand.Handler ----

    private async Task<(EventDetails Saved, EventDto Result)> CreateAsync(CreateEventCommand command)
    {
        EventDetails? saved = null;
        _repository
            .Setup(r => r.AddAsync(It.IsAny<EventDetails>(), It.IsAny<CancellationToken>()))
            .Callback<EventDetails, CancellationToken>((e, _) => saved = e)
            .Returns(Task.CompletedTask);

        var dto = await new CreateEventCommand.Handler(_repository.Object, Mapper, _notifier.Object).Handle(command, CancellationToken.None);

        return (saved!, dto);
    }

    [Fact]
    public async Task CreateEvent_saves_the_command_with_a_new_id()
    {
        var (saved, dto) = await CreateAsync(Create("Đêm nhạc", new DateTime(2027, 1, 15), "Nhà hát Lớn", 800_000));

        Assert.NotEqual(Guid.Empty, dto.Id);
        Assert.Equal(dto.Id, saved.Event.Id);
        Assert.Equal("Đêm nhạc", saved.Event.Name);
    }

    [Fact]
    public async Task CreateEvent_stores_the_price_as_the_default_ticket_type_and_the_venue_by_name()
    {
        var (saved, dto) = await CreateAsync(Create("Đêm nhạc", new DateTime(2027, 1, 15), "Nhà hát Lớn", 800_000));

        var ticketType = Assert.Single(saved.TicketTypes);
        Assert.Equal("Phổ thông", ticketType.Name);
        Assert.Equal(800_000, ticketType.Price);
        Assert.Equal("Nhà hát Lớn", saved.Venue.Name);
        Assert.Equal(800_000, dto.Price);
    }

    [Fact]
    public async Task CreateEvent_trims_spaces_around_name_and_venue()
    {
        var (saved, _) = await CreateAsync(Create("  Đêm nhạc  ", new DateTime(2027, 1, 15), "  Nhà hát Lớn ", 1));

        Assert.Equal("Đêm nhạc", saved.Event.Name);
        Assert.Equal("Nhà hát Lớn", saved.Venue.Name);
    }

    [Fact]
    public async Task CreateEvent_with_a_ticket_type_list_saves_exactly_that_list()
    {
        var command = Create("Đêm nhạc", new DateTime(2027, 1, 15), "Nhà hát Lớn", 0, [Ticket("Phổ thông", 500_000, 200), Ticket("VIP", 1_200_000, 20)]);

        var (saved, dto) = await CreateAsync(command);

        Assert.Equal([("Phổ thông", 500_000m, 200), ("VIP", 1_200_000m, 20)], saved.TicketTypes.Select(t => (t.Name, t.Price, t.Quantity)));
        Assert.Equal(500_000, dto.Price);
        Assert.Equal(2, dto.TicketTypes.Count);
    }

    [Fact]
    public async Task CreateEvent_tells_the_notifier_about_the_created_event_after_saving_it()
    {
        var order = new List<string>();
        _repository
            .Setup(r => r.AddAsync(It.IsAny<EventDetails>(), It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("saved"))
            .Returns(Task.CompletedTask);
        _notifier
            .Setup(n => n.EventCreatedAsync(It.IsAny<EventDto>(), It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("notified"))
            .Returns(Task.CompletedTask);

        var dto = await new CreateEventCommand.Handler(_repository.Object, Mapper, _notifier.Object)
            .Handle(Create("Đêm nhạc", new DateTime(2027, 1, 15), "Nhà hát Lớn", 800_000), CancellationToken.None);

        Assert.Equal(["saved", "notified"], order);
        _notifier.Verify(n => n.EventCreatedAsync(dto, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateEvent_does_not_notify_when_saving_fails()
    {
        _repository
            .Setup(r => r.AddAsync(It.IsAny<EventDetails>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("SQL Server không phản hồi"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new CreateEventCommand.Handler(_repository.Object, Mapper, _notifier.Object)
                .Handle(Create("Đêm nhạc", new DateTime(2027, 1, 15), "Nhà hát Lớn", 800_000), CancellationToken.None));

        _notifier.Verify(n => n.EventCreatedAsync(It.IsAny<EventDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ---- Mô tả HTML được lọc trước khi lưu (B10) ----

    private const string DirtyDescription = "<p>Chào <strong>bạn</strong></p><script>alert(1)</script><img src=x onerror=alert(2)>";
    private const string CleanDescription = "<p>Chào <strong>bạn</strong></p><img src=\"x\">";

    [Fact]
    public async Task CreateEvent_saves_the_description_after_sanitizing_it()
    {
        var (saved, dto) = await CreateAsync(Create("Đêm nhạc", new DateTime(2027, 1, 15), "Nhà hát Lớn", 1, description: DirtyDescription));

        Assert.Equal((CleanDescription, CleanDescription), (saved.Event.Description, dto.Description));
    }

    [Fact]
    public async Task CreateEvent_without_a_description_saves_an_empty_one()
    {
        var (saved, _) = await CreateAsync(Create("Đêm nhạc", new DateTime(2027, 1, 15), "Nhà hát Lớn", 1));

        Assert.Equal(string.Empty, saved.Event.Description);
    }

    [Fact]
    public async Task CreateEvent_tells_the_notifier_only_the_sanitized_description()
    {
        await CreateAsync(Create("Đêm nhạc", new DateTime(2027, 1, 15), "Nhà hát Lớn", 1, description: DirtyDescription));

        _notifier.Verify(n => n.EventCreatedAsync(It.Is<EventDto>(e => e.Description == CleanDescription), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task UpdateEvent_replaces_the_description_with_the_sanitized_one()
    {
        StoredEvent.Event.Description = "<p>Cũ</p>";

        await UpdateAsync(StoredEvent.Event.Id, Update(StoredEvent.Event.Id, "Đêm nhạc", new DateTime(2027, 1, 15), "Nhà hát Lớn", 1, description: DirtyDescription), StoredEvent);

        _repository.Verify(r => r.UpdateAsync(It.Is<EventDetails>(e => e.Event.Description == CleanDescription), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task UpdateEvent_without_a_description_keeps_the_current_one()
    {
        StoredEvent.Event.Description = "<p>Giữ nguyên</p>";

        await UpdateAsync(StoredEvent.Event.Id, Update(StoredEvent.Event.Id, "Đêm nhạc", new DateTime(2027, 1, 15), "Nhà hát Lớn", 1), StoredEvent);

        _repository.Verify(r => r.UpdateAsync(It.Is<EventDetails>(e => e.Event.Description == "<p>Giữ nguyên</p>"), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task UpdateEvent_with_an_empty_description_clears_it()
    {
        StoredEvent.Event.Description = "<p>Sẽ bị xóa</p>";

        await UpdateAsync(StoredEvent.Event.Id, Update(StoredEvent.Event.Id, "Đêm nhạc", new DateTime(2027, 1, 15), "Nhà hát Lớn", 1, description: string.Empty), StoredEvent);

        _repository.Verify(r => r.UpdateAsync(It.Is<EventDetails>(e => e.Event.Description == string.Empty), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetEventById_returns_the_stored_description()
    {
        StoredEvent.Event.Description = "<p>Mô tả</p>";
        _repository.Setup(r => r.GetByIdAsync(StoredEvent.Event.Id, It.IsAny<CancellationToken>())).ReturnsAsync(StoredEvent);

        var dto = await new GetEventByIdQuery.Handler(_repository.Object, Mapper).Handle(new GetEventByIdQuery(StoredEvent.Event.Id), CancellationToken.None);

        Assert.Equal("<p>Mô tả</p>", dto?.Description);
    }

    // ---- UpdateEventCommand.Handler ----

    private async Task<bool> UpdateAsync(Guid id, UpdateEventCommand command, EventDetails? stored)
    {
        _repository.Setup(r => r.GetByIdAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(stored);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<EventDetails>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        return await new UpdateEventCommand.Handler(_repository.Object, Mapper, _notifier.Object).Handle(command, CancellationToken.None);
    }

    [Fact]
    public async Task UpdateEvent_returns_false_and_saves_nothing_when_event_does_not_exist()
    {
        var id = Guid.NewGuid();

        var updated = await UpdateAsync(id, Update(id, "Đêm nhạc", new DateTime(2027, 1, 15), "Nhà hát Lớn", 800_000), stored: null);

        Assert.False(updated);
        _repository.Verify(r => r.UpdateAsync(It.IsAny<EventDetails>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task UpdateEvent_saves_new_data_under_the_same_id()
    {
        var updated = await UpdateAsync(
            StoredEvent.Event.Id,
            Update(StoredEvent.Event.Id, "  Đêm nhạc ", new DateTime(2027, 1, 15), "Nhà hát Lớn", 800_000),
            StoredEvent);

        Assert.True(updated);
        _repository.Verify(
            r => r.UpdateAsync(
                It.Is<EventDetails>(e => e.Event.Id == StoredEvent.Event.Id && e.Event.Name == "Đêm nhạc" && e.Venue.Name == "Nhà hát Lớn"),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task UpdateEvent_without_a_ticket_type_list_changes_only_the_default_ticket_type_price()
    {
        var vipId = StoredEvent.TicketTypes.Single(t => t.Name == "VIP").Id;

        await UpdateAsync(StoredEvent.Event.Id, Update(StoredEvent.Event.Id, "Đêm nhạc", new DateTime(2027, 1, 15), "Nhà hát Lớn", 120_000), StoredEvent);

        Assert.Equal([("Phổ thông", 120_000m), ("VIP", 900_000m)], StoredEvent.TicketTypes.Select(t => (t.Name, t.Price)));
        Assert.Equal(vipId, StoredEvent.TicketTypes.Single(t => t.Name == "VIP").Id);
    }

    [Fact]
    public async Task UpdateEvent_with_a_ticket_type_list_updates_matching_adds_new_and_drops_missing()
    {
        var standardId = StoredEvent.TicketTypes.Single(t => t.Name == "Phổ thông").Id;
        var command = Update(
            StoredEvent.Event.Id, "Hội thảo .NET", new DateTime(2027, 2, 20), "Hà Nội", 0,
            [Ticket("phổ thông", 400_000, 300), Ticket("Sinh viên", 150_000, 80)]);

        await UpdateAsync(StoredEvent.Event.Id, command, StoredEvent);

        // Khớp không phân biệt hoa thường, và tên lấy theo cách viết client gửi lên.
        Assert.Equal(["phổ thông", "Sinh viên"], StoredEvent.TicketTypes.Select(t => t.Name));
        Assert.Equal(standardId, StoredEvent.TicketTypes[0].Id);
        Assert.Equal((400_000m, 300), (StoredEvent.TicketTypes[0].Price, StoredEvent.TicketTypes[0].Quantity));
        Assert.NotEqual(Guid.Empty, StoredEvent.TicketTypes[1].Id);
    }

    [Fact]
    public async Task UpdateEvent_with_an_empty_ticket_type_list_removes_every_ticket_type()
    {
        await UpdateAsync(StoredEvent.Event.Id, Update(StoredEvent.Event.Id, "Hội thảo .NET", new DateTime(2027, 2, 20), "Hà Nội", 0, []), StoredEvent);

        Assert.Empty(StoredEvent.TicketTypes);
    }

    [Fact]
    public async Task UpdateEvent_tells_the_notifier_the_data_after_the_change_including_ticket_types()
    {
        EventDto? notified = null;
        _notifier
            .Setup(n => n.EventUpdatedAsync(It.IsAny<EventDto>(), It.IsAny<CancellationToken>()))
            .Callback<EventDto, CancellationToken>((dto, _) => notified = dto)
            .Returns(Task.CompletedTask);
        var command = Update(
            StoredEvent.Event.Id, "Hội thảo .NET", new DateTime(2027, 2, 20), "Hà Nội", 0,
            [Ticket("Phổ thông", 400_000, 300), Ticket("Sinh viên", 150_000, 80)]);

        await UpdateAsync(StoredEvent.Event.Id, command, StoredEvent);

        Assert.NotNull(notified);
        Assert.Equal((StoredEvent.Event.Id, "Hội thảo .NET", "Hà Nội"), (notified.Id, notified.Name, notified.Venue));
        Assert.Equal(["Phổ thông", "Sinh viên"], notified.TicketTypes.Select(t => t.Name));
    }

    [Fact]
    public async Task UpdateEvent_notifies_only_after_the_change_is_saved()
    {
        var order = new List<string>();
        _repository.Setup(r => r.GetByIdAsync(StoredEvent.Event.Id, It.IsAny<CancellationToken>())).ReturnsAsync(StoredEvent);
        _repository
            .Setup(r => r.UpdateAsync(It.IsAny<EventDetails>(), It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("saved"))
            .ReturnsAsync(true);
        _notifier
            .Setup(n => n.EventUpdatedAsync(It.IsAny<EventDto>(), It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("notified"))
            .Returns(Task.CompletedTask);

        await new UpdateEventCommand.Handler(_repository.Object, Mapper, _notifier.Object)
            .Handle(Update(StoredEvent.Event.Id, "Đêm nhạc", new DateTime(2027, 1, 15), "Nhà hát Lớn", 800_000), CancellationToken.None);

        Assert.Equal(["saved", "notified"], order);
    }

    [Fact]
    public async Task UpdateEvent_does_not_notify_when_the_event_does_not_exist()
    {
        var id = Guid.NewGuid();

        await UpdateAsync(id, Update(id, "Đêm nhạc", new DateTime(2027, 1, 15), "Nhà hát Lớn", 800_000), stored: null);

        _notifier.Verify(n => n.EventUpdatedAsync(It.IsAny<EventDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task UpdateEvent_does_not_notify_when_the_event_vanished_before_the_save()
    {
        // Đã nạp được sự kiện nhưng lúc lưu thì nó vừa bị người khác xóa: repository trả false.
        _repository.Setup(r => r.GetByIdAsync(StoredEvent.Event.Id, It.IsAny<CancellationToken>())).ReturnsAsync(StoredEvent);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<EventDetails>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var updated = await new UpdateEventCommand.Handler(_repository.Object, Mapper, _notifier.Object)
            .Handle(Update(StoredEvent.Event.Id, "Đêm nhạc", new DateTime(2027, 1, 15), "Nhà hát Lớn", 800_000), CancellationToken.None);

        Assert.False(updated);
        _notifier.Verify(n => n.EventUpdatedAsync(It.IsAny<EventDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task UpdateEvent_does_not_notify_when_saving_fails()
    {
        _repository.Setup(r => r.GetByIdAsync(StoredEvent.Event.Id, It.IsAny<CancellationToken>())).ReturnsAsync(StoredEvent);
        _repository
            .Setup(r => r.UpdateAsync(It.IsAny<EventDetails>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("SQL Server không phản hồi"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new UpdateEventCommand.Handler(_repository.Object, Mapper, _notifier.Object)
                .Handle(Update(StoredEvent.Event.Id, "Đêm nhạc", new DateTime(2027, 1, 15), "Nhà hát Lớn", 800_000), CancellationToken.None));

        _notifier.Verify(n => n.EventUpdatedAsync(It.IsAny<EventDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ---- DeleteEventCommand.Handler ----

    private DeleteEventCommand.Handler NewDeleteHandler() => new(_repository.Object, _notifier.Object);

    [Fact]
    public async Task DeleteEvent_returns_false_when_event_does_not_exist()
    {
        var deleted = await NewDeleteHandler().Handle(new DeleteEventCommand(Guid.NewGuid()), CancellationToken.None);

        Assert.False(deleted);
    }

    [Fact]
    public async Task DeleteEvent_returns_true_when_repository_deleted_the_event()
    {
        var id = Guid.NewGuid();
        _repository.Setup(r => r.DeleteAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var deleted = await NewDeleteHandler().Handle(new DeleteEventCommand(id), CancellationToken.None);

        Assert.True(deleted);
    }

    [Fact]
    public async Task DeleteEvent_tells_the_notifier_which_event_was_deleted_after_deleting_it()
    {
        var id = Guid.NewGuid();
        var order = new List<string>();
        _repository
            .Setup(r => r.DeleteAsync(id, It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("deleted"))
            .ReturnsAsync(true);
        _notifier
            .Setup(n => n.EventDeletedAsync(id, It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("notified"))
            .Returns(Task.CompletedTask);

        await NewDeleteHandler().Handle(new DeleteEventCommand(id), CancellationToken.None);

        Assert.Equal(["deleted", "notified"], order);
        _notifier.Verify(n => n.EventDeletedAsync(id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task DeleteEvent_does_not_notify_when_nothing_was_deleted()
    {
        await NewDeleteHandler().Handle(new DeleteEventCommand(Guid.NewGuid()), CancellationToken.None);

        _notifier.Verify(n => n.EventDeletedAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task DeleteEvent_does_not_notify_when_deleting_fails()
    {
        var id = Guid.NewGuid();
        _repository
            .Setup(r => r.DeleteAsync(id, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("SQL Server không phản hồi"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => NewDeleteHandler().Handle(new DeleteEventCommand(id), CancellationToken.None));

        _notifier.Verify(n => n.EventDeletedAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}