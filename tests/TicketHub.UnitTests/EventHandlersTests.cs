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
    private static readonly Event StoredEvent = new()
    {
        Id = Guid.NewGuid(),
        Name = "Hội thảo .NET",
        StartsAt = new DateTime(2027, 2, 20),
        Venue = "Hà Nội",
        Price = 350_000
    };

    private static readonly SaveEventRequest Request = new("Đêm nhạc", new DateTime(2027, 1, 15), "Nhà hát Lớn", 800_000);

    private readonly Mock<IEventRepository> _repository = new();

    // ---- GetEventsHandler ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void GetEvents_with_blank_search_returns_all_without_searching(string? search)
    {
        _repository.Setup(r => r.GetAll()).Returns([StoredEvent]);

        var events = new GetEventsHandler(_repository.Object).Handle(search);

        Assert.Equal(StoredEvent.Id, Assert.Single(events).Id);
        _repository.Verify(r => r.Search(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public void GetEvents_searches_with_the_trimmed_keyword()
    {
        _repository.Setup(r => r.Search("hoi thao")).Returns([StoredEvent]);

        var events = new GetEventsHandler(_repository.Object).Handle("  hoi thao  ");

        Assert.Equal("Hội thảo .NET", Assert.Single(events).Name);
    }

    // ---- GetEventByIdHandler ----

    [Fact]
    public void GetEventById_maps_every_field_of_the_found_event()
    {
        _repository.Setup(r => r.GetById(StoredEvent.Id)).Returns(StoredEvent);

        var dto = new GetEventByIdHandler(_repository.Object).Handle(StoredEvent.Id);

        Assert.Equal(new EventDto(StoredEvent.Id, "Hội thảo .NET", new DateTime(2027, 2, 20), "Hà Nội", 350_000), dto);
    }

    [Fact]
    public void GetEventById_returns_null_when_event_does_not_exist()
    {
        var dto = new GetEventByIdHandler(_repository.Object).Handle(Guid.NewGuid());

        Assert.Null(dto);
    }

    // ---- CreateEventHandler ----

    [Fact]
    public void CreateEvent_saves_the_request_with_a_new_id()
    {
        Event? saved = null;
        _repository.Setup(r => r.Add(It.IsAny<Event>())).Callback<Event>(e => saved = e);

        var dto = new CreateEventHandler(_repository.Object).Handle(Request);

        Assert.NotEqual(Guid.Empty, dto.Id);
        Assert.Equal(dto.Id, saved?.Id);
        Assert.Equal("Đêm nhạc", saved?.Name);
    }

    // ---- UpdateEventHandler ----

    [Fact]
    public void UpdateEvent_returns_false_and_saves_nothing_when_event_does_not_exist()
    {
        var updated = new UpdateEventHandler(_repository.Object).Handle(Guid.NewGuid(), Request);

        Assert.False(updated);
        _repository.Verify(r => r.Update(It.IsAny<Event>()), Times.Never);
    }

    [Fact]
    public void UpdateEvent_saves_new_data_under_the_same_id()
    {
        _repository.Setup(r => r.GetById(StoredEvent.Id)).Returns(StoredEvent);
        _repository.Setup(r => r.Update(It.IsAny<Event>())).Returns(true);

        var updated = new UpdateEventHandler(_repository.Object).Handle(StoredEvent.Id, Request);

        Assert.True(updated);
        _repository.Verify(r => r.Update(It.Is<Event>(e => e.Id == StoredEvent.Id && e.Name == "Đêm nhạc")), Times.Once);
    }

    // ---- DeleteEventHandler ----

    [Fact]
    public void DeleteEvent_returns_false_when_event_does_not_exist()
    {
        var deleted = new DeleteEventHandler(_repository.Object).Handle(Guid.NewGuid());

        Assert.False(deleted);
    }
}
