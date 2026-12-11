using TicketHub.Data.Entities;
using TicketHub.Data.Repositories;

namespace TicketHub.UnitTests;

/// <summary>Kho trong RAM: lưu, sửa, xóa và cách so khớp từ khóa (hoa thường, dấu).</summary>
public class InMemoryEventRepositoryTests
{
    private static Event Concert() => NewEvent("Đêm nhạc Trịnh Công Sơn", new DateTime(2027, 1, 15), "Nhà hát Lớn Hà Nội");
    private static Event Conference() => NewEvent("Hội thảo .NET", new DateTime(2027, 2, 20), "Trung tâm Hội nghị Quốc gia");
    private static Event Marathon() => NewEvent("Giải chạy Marathon", new DateTime(2026, 12, 31), "Cầu Rồng, Đà Nẵng");

    private static Event NewEvent(string name, DateTime startsAt, string venue) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        StartsAt = startsAt,
        Venue = venue,
        Price = 100_000
    };

    private static InMemoryEventRepository CreateRepositoryWith(params Event[] events)
    {
        var repository = new InMemoryEventRepository();
        foreach (var item in events)
        {
            repository.Add(item);
        }
        return repository;
    }

    [Fact]
    public void Add_then_GetById_returns_same_event()
    {
        var concert = Concert();
        var repository = CreateRepositoryWith(concert);

        var found = repository.GetById(concert.Id);

        Assert.Equal("Đêm nhạc Trịnh Công Sơn", found?.Name);
    }

    [Fact]
    public void GetById_returns_null_for_unknown_id()
    {
        var repository = CreateRepositoryWith(Concert());

        Assert.Null(repository.GetById(Guid.NewGuid()));
    }

    [Fact]
    public void GetAll_returns_every_event_ordered_by_start_time()
    {
        var repository = CreateRepositoryWith(Concert(), Conference(), Marathon());

        var events = repository.GetAll();

        Assert.Equal(["Giải chạy Marathon", "Đêm nhạc Trịnh Công Sơn", "Hội thảo .NET"], events.Select(e => e.Name));
    }

    [Fact]
    public void Update_unknown_id_returns_false_and_adds_nothing()
    {
        var repository = CreateRepositoryWith(Concert());

        var updated = repository.Update(Conference());

        Assert.False(updated);
        Assert.Single(repository.GetAll());
    }

    [Fact]
    public void Update_existing_event_replaces_its_data()
    {
        var concert = Concert();
        var repository = CreateRepositoryWith(concert);

        var updated = repository.Update(new Event { Id = concert.Id, Name = "Đổi tên", StartsAt = concert.StartsAt, Venue = "Huế", Price = 1 });

        Assert.True(updated);
        Assert.Equal("Đổi tên", repository.GetById(concert.Id)?.Name);
    }

    [Fact]
    public void Delete_unknown_id_returns_false()
    {
        var repository = new InMemoryEventRepository();

        Assert.False(repository.Delete(Guid.NewGuid()));
    }

    [Fact]
    public void Search_matches_keyword_in_event_name()
    {
        var repository = CreateRepositoryWith(Concert(), Conference());

        var events = repository.Search("Hội thảo");

        Assert.Equal("Hội thảo .NET", Assert.Single(events).Name);
    }

    [Fact]
    public void Search_matches_keyword_in_venue()
    {
        var repository = CreateRepositoryWith(Concert(), Marathon());

        var events = repository.Search("Đà Nẵng");

        Assert.Equal("Giải chạy Marathon", Assert.Single(events).Name);
    }

    [Fact]
    public void Search_ignores_letter_case()
    {
        var repository = CreateRepositoryWith(Concert(), Conference());

        var events = repository.Search("NHÀ HÁT");

        Assert.Equal("Đêm nhạc Trịnh Công Sơn", Assert.Single(events).Name);
    }

    [Fact]
    public void Search_ignores_vietnamese_tone_marks()
    {
        var repository = CreateRepositoryWith(Concert(), Conference());

        var events = repository.Search("hoi thao");

        Assert.Equal("Hội thảo .NET", Assert.Single(events).Name);
    }

    [Fact]
    public void Search_matches_d_with_stroke_typed_as_plain_d()
    {
        var repository = CreateRepositoryWith(Concert(), Conference());

        var events = repository.Search("dem nhac");

        Assert.Equal("Đêm nhạc Trịnh Công Sơn", Assert.Single(events).Name);
    }

    [Fact]
    public void Search_returns_empty_list_when_nothing_matches()
    {
        var repository = CreateRepositoryWith(Concert(), Conference());

        Assert.Empty(repository.Search("không tồn tại"));
    }
}
