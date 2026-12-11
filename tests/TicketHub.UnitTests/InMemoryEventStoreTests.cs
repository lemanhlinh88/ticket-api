using TicketHub.API.Models;
using TicketHub.API.Services;

namespace TicketHub.UnitTests;

public class InMemoryEventStoreTests
{
    [Fact]
    public void Create_then_Get_returns_same_event()
    {
        var store = new InMemoryEventStore();
        var created = store.Create(new CreateEventRequest("Test", new DateTime(2027, 1, 1), "Hà Nội", 100_000));

        var found = store.Get(created.Id);

        Assert.NotNull(found);
        Assert.Equal("Test", found.Name);
    }

    [Fact]
    public void Delete_unknown_id_returns_false()
    {
        var store = new InMemoryEventStore();

        Assert.False(store.Delete(Guid.NewGuid()));
    }
}
