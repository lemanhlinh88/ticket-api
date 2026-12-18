using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TicketHub.Data.Entities;
using TicketHub.Data.Persistence;
using TicketHub.Data.Repositories;

namespace TicketHub.UnitTests;

/// <summary>
/// Repository EF Core chạy trên SQLite trong RAM: có ràng buộc duy nhất như CSDL thật, khác với provider InMemory của EF.
/// Dự án không dùng khóa ngoại và entity không có navigation (Foreign Keys=False cho chắc chắn):
/// mọi việc ghép bảng và xóa dây chuyền do repository làm, nếu quên thì test bên dưới sẽ thấy dữ liệu thiếu hoặc mồ côi.
/// Lưu ý: SQLite không có collation Latin1_General_100_CI_AI của SQL Server nên việc tìm không dấu
/// ("hoi thao" ra "Hội thảo") không kiểm được ở đây mà phải thử trên SQL Server thật.
/// </summary>
public sealed class EfEventRepositoryTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:;Foreign Keys=False");
    private readonly DbContextOptions<TicketHubDbContext> _options;

    public EfEventRepositoryTests()
    {
        // SQLite trong RAM mất dữ liệu khi đóng kết nối, nên giữ một kết nối mở suốt test.
        _connection.Open();
        _options = new DbContextOptionsBuilder<TicketHubDbContext>().UseSqlite(_connection).Options;

        using var context = new TicketHubDbContext(_options);
        context.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    /// <summary>Mỗi lần gọi là một DbContext mới: đọc lại từ CSDL thay vì từ bộ nhớ đệm của context đã ghi.</summary>
    private TicketHubDbContext NewContext() => new(_options);

    private static EventDetails NewEvent(string name, DateTime startsAt, string venue, decimal price = 100_000) => new()
    {
        Event = new Event { Id = Guid.NewGuid(), Name = name, StartsAt = startsAt },
        Venue = new Venue { Name = venue },
        TicketTypes = [new TicketType { Id = Guid.NewGuid(), Name = "Phổ thông", Price = price, Quantity = 100 }]
    };

    private static TicketType Vip(decimal price = 900_000) => new() { Id = Guid.NewGuid(), Name = "VIP", Price = price, Quantity = 10 };

    private static EventDetails Concert() => NewEvent("Đêm nhạc Trịnh Công Sơn", new DateTime(2027, 1, 15), "Nhà hát Lớn Hà Nội");
    private static EventDetails Conference() => NewEvent("Hội thảo .NET", new DateTime(2027, 2, 20), "Trung tâm Hội nghị Quốc gia");
    private static EventDetails Marathon() => NewEvent("Giải chạy Marathon", new DateTime(2026, 12, 31), "Cầu Rồng, Đà Nẵng");

    private async Task SeedAsync(params EventDetails[] events)
    {
        await using var context = NewContext();
        var repository = new EfEventRepository(context);
        foreach (var item in events)
        {
            await repository.AddAsync(item);
        }
    }

    private async Task<T> QueryAsync<T>(Func<EfEventRepository, Task<T>> query)
    {
        await using var context = NewContext();
        return await query(new EfEventRepository(context));
    }

    // ---- Mô tả (B10) ----

    [Fact]
    public async Task The_description_is_saved_and_read_back()
    {
        var concert = Concert();
        concert.Event.Description = "<p>Mô tả <strong>đậm</strong></p>";
        await SeedAsync(concert);

        var found = await QueryAsync(r => r.GetByIdAsync(concert.Event.Id));

        Assert.Equal("<p>Mô tả <strong>đậm</strong></p>", found?.Event.Description);
    }

    [Fact]
    public async Task Update_changes_the_description()
    {
        var concert = Concert();
        concert.Event.Description = "<p>Cũ</p>";
        await SeedAsync(concert);

        var changed = Concert();
        changed.Event.Id = concert.Event.Id;
        changed.Event.Description = "<p>Mới</p>";
        await using (var context = NewContext())
        {
            await new EfEventRepository(context).UpdateAsync(changed);
        }

        var found = await QueryAsync(r => r.GetByIdAsync(concert.Event.Id));

        Assert.Equal("<p>Mới</p>", found?.Event.Description);
    }

    [Fact]
    public async Task An_event_added_without_a_description_has_an_empty_one()
    {
        var concert = Concert();
        await SeedAsync(concert);

        var found = await QueryAsync(r => r.GetByIdAsync(concert.Event.Id));

        Assert.Equal(string.Empty, found?.Event.Description);
    }

    // ---- Thêm và đọc ----

    [Fact]
    public async Task Add_then_GetById_returns_event_with_venue_and_ticket_types()
    {
        var concert = Concert();
        await SeedAsync(concert);

        var found = await QueryAsync(r => r.GetByIdAsync(concert.Event.Id));

        Assert.Equal("Đêm nhạc Trịnh Công Sơn", found?.Event.Name);
        Assert.Equal("Nhà hát Lớn Hà Nội", found?.Venue.Name);
        Assert.Equal(100_000, Assert.Single(found!.TicketTypes).Price);
    }

    [Fact]
    public async Task GetById_returns_null_for_unknown_id()
    {
        await SeedAsync(Concert());

        Assert.Null(await QueryAsync(r => r.GetByIdAsync(Guid.NewGuid())));
    }

    [Fact]
    public async Task GetAll_returns_every_event_ordered_by_start_time()
    {
        await SeedAsync(Concert(), Conference(), Marathon());

        var events = await QueryAsync(r => r.GetAllAsync());

        Assert.Equal(["Giải chạy Marathon", "Đêm nhạc Trịnh Công Sơn", "Hội thảo .NET"], events.Select(e => e.Event.Name));
    }

    [Fact]
    public async Task Add_two_events_at_the_same_venue_shares_one_venue_row()
    {
        await SeedAsync(
            NewEvent("Đêm 1", new DateTime(2027, 1, 1), "Nhà hát Lớn"),
            NewEvent("Đêm 2", new DateTime(2027, 1, 2), "Nhà hát Lớn"));

        await using var context = NewContext();
        Assert.Equal(1, await context.Venues.CountAsync());
        Assert.Equal(2, await context.Events.CountAsync());
    }

    [Fact]
    public async Task Add_links_event_to_venue_and_ticket_types_to_event_by_id()
    {
        var concert = Concert();
        await SeedAsync(concert);

        await using var context = NewContext();
        var storedEvent = await context.Events.SingleAsync();
        var storedVenue = await context.Venues.SingleAsync();
        var storedTicketType = await context.TicketTypes.SingleAsync();
        Assert.Equal(storedVenue.Id, storedEvent.VenueId);
        Assert.Equal(storedEvent.Id, storedTicketType.EventId);
    }

    [Fact]
    public async Task GetAll_gives_each_event_its_own_venue_and_ticket_types()
    {
        var concert = Concert();
        concert.TicketTypes = [..concert.TicketTypes, Vip()];
        await SeedAsync(concert, Conference());

        var events = await QueryAsync(r => r.GetAllAsync());

        var concertDetails = events.Single(e => e.Event.Name == concert.Event.Name);
        var conferenceDetails = events.Single(e => e.Event.Name == "Hội thảo .NET");
        Assert.Equal(["Phổ thông", "VIP"], concertDetails.TicketTypes.Select(t => t.Name));
        Assert.Equal("Nhà hát Lớn Hà Nội", concertDetails.Venue.Name);
        Assert.Equal(["Phổ thông"], conferenceDetails.TicketTypes.Select(t => t.Name));
        Assert.Equal("Trung tâm Hội nghị Quốc gia", conferenceDetails.Venue.Name);
    }

    [Fact]
    public async Task GetById_returns_empty_venue_name_when_venue_row_is_missing()
    {
        var concert = Concert();
        await SeedAsync(concert);
        await using (var context = NewContext())
        {
            await context.Venues.ExecuteDeleteAsync();
        }

        var found = await QueryAsync(r => r.GetByIdAsync(concert.Event.Id));

        Assert.Equal(string.Empty, found?.Venue.Name);
    }
    // ---- Cập nhật ----

    [Fact]
    public async Task Update_unknown_id_returns_false_and_adds_nothing()
    {
        await SeedAsync(Concert());

        var updated = await QueryAsync(r => r.UpdateAsync(Conference()));

        Assert.False(updated);
        Assert.Single(await QueryAsync(r => r.GetAllAsync()));
    }

    [Fact]
    public async Task Update_existing_event_replaces_name_time_and_moves_to_another_venue()
    {
        var concert = Concert();
        await SeedAsync(concert);
        var changed = NewEvent("Đổi tên", new DateTime(2027, 3, 3), "Huế");
        changed.Event.Id = concert.Event.Id;

        var updated = await QueryAsync(r => r.UpdateAsync(changed));

        var found = await QueryAsync(r => r.GetByIdAsync(concert.Event.Id));
        Assert.True(updated);
        Assert.Equal("Đổi tên", found?.Event.Name);
        Assert.Equal(new DateTime(2027, 3, 3), found?.Event.StartsAt);
        Assert.Equal("Huế", found?.Venue.Name);
    }

    [Fact]
    public async Task Update_changes_price_of_ticket_type_with_the_same_name_without_duplicating_it()
    {
        var concert = Concert();
        await SeedAsync(concert);
        var changed = NewEvent(concert.Event.Name, concert.Event.StartsAt, "Nhà hát Lớn Hà Nội", price: 450_000);
        changed.Event.Id = concert.Event.Id;

        await QueryAsync(r => r.UpdateAsync(changed));

        var found = await QueryAsync(r => r.GetByIdAsync(concert.Event.Id));
        Assert.Equal(450_000, Assert.Single(found!.TicketTypes).Price);
    }

    [Fact]
    public async Task Update_removes_ticket_types_that_are_missing_from_the_new_list()
    {
        var concert = Concert();
        concert.TicketTypes = [..concert.TicketTypes, Vip()];
        await SeedAsync(concert);
        var changed = NewEvent(concert.Event.Name, concert.Event.StartsAt, "Nhà hát Lớn Hà Nội", price: 120_000);
        changed.Event.Id = concert.Event.Id;

        await QueryAsync(r => r.UpdateAsync(changed));

        var found = await QueryAsync(r => r.GetByIdAsync(concert.Event.Id));
        Assert.Equal([("Phổ thông", 120_000m)], found!.TicketTypes.Select(t => (t.Name, t.Price)));
        await using var context = NewContext();
        Assert.Equal(1, await context.TicketTypes.CountAsync());
    }

    [Fact]
    public async Task Update_keeps_the_id_of_a_ticket_type_that_is_matched_by_id()
    {
        var concert = Concert();
        await SeedAsync(concert);
        var stored = (await QueryAsync(r => r.GetByIdAsync(concert.Event.Id)))!;
        stored.TicketTypes[0].Price = 777_000;
        var originalId = stored.TicketTypes[0].Id;

        await QueryAsync(r => r.UpdateAsync(stored));

        var found = await QueryAsync(r => r.GetByIdAsync(concert.Event.Id));
        var ticketType = Assert.Single(found!.TicketTypes);
        Assert.Equal((originalId, 777_000m), (ticketType.Id, ticketType.Price));
    }

    [Fact]
    public async Task Update_with_an_empty_ticket_type_list_deletes_all_ticket_types_of_that_event_only()
    {
        var concert = Concert();
        await SeedAsync(concert, Conference());
        var changed = NewEvent(concert.Event.Name, concert.Event.StartsAt, "Nhà hát Lớn Hà Nội");
        changed.Event.Id = concert.Event.Id;
        changed.TicketTypes = [];

        await QueryAsync(r => r.UpdateAsync(changed));

        await using var context = NewContext();
        var remaining = await context.TicketTypes.ToListAsync();
        Assert.NotEqual(concert.Event.Id, Assert.Single(remaining).EventId);
    }
    [Fact]
    public async Task Update_adds_a_ticket_type_that_does_not_exist_yet()
    {
        var concert = Concert();
        await SeedAsync(concert);
        var changed = NewEvent(concert.Event.Name, concert.Event.StartsAt, "Nhà hát Lớn Hà Nội");
        changed.Event.Id = concert.Event.Id;
        changed.TicketTypes = [..changed.TicketTypes, Vip()];

        await QueryAsync(r => r.UpdateAsync(changed));

        var found = await QueryAsync(r => r.GetByIdAsync(concert.Event.Id));
        Assert.Equal(2, found!.TicketTypes.Count);
    }

    [Fact]
    public async Task Update_gives_a_new_id_to_a_ticket_type_that_arrives_without_one()
    {
        var concert = Concert();
        await SeedAsync(concert);
        var changed = NewEvent(concert.Event.Name, concert.Event.StartsAt, "Nhà hát Lớn Hà Nội");
        changed.Event.Id = concert.Event.Id;
        var withoutId = Vip();
        withoutId.Id = Guid.Empty;
        changed.TicketTypes = [..changed.TicketTypes, withoutId];

        await QueryAsync(r => r.UpdateAsync(changed));

        var found = await QueryAsync(r => r.GetByIdAsync(concert.Event.Id));
        Assert.DoesNotContain(found!.TicketTypes, t => t.Id == Guid.Empty);
        Assert.Equal(2, found.TicketTypes.Count);
    }
    // ---- Xóa ----

    [Fact]
    public async Task Delete_unknown_id_returns_false()
    {
        Assert.False(await QueryAsync(r => r.DeleteAsync(Guid.NewGuid())));
    }

    [Fact]
    public async Task Delete_removes_the_event_and_its_ticket_types_but_keeps_the_venue()
    {
        var concert = Concert();
        await SeedAsync(concert);

        var deleted = await QueryAsync(r => r.DeleteAsync(concert.Event.Id));

        Assert.True(deleted);
        await using var context = NewContext();
        Assert.Equal(0, await context.Events.CountAsync());
        Assert.Equal(0, await context.TicketTypes.CountAsync());
        Assert.Equal(1, await context.Venues.CountAsync());
    }

    // ---- Tìm kiếm ----

    [Fact]
    public async Task Search_matches_keyword_in_event_name()
    {
        await SeedAsync(Concert(), Conference());

        var events = await QueryAsync(r => r.SearchAsync("Hội thảo"));

        Assert.Equal("Hội thảo .NET", Assert.Single(events).Event.Name);
    }

    [Fact]
    public async Task Search_matches_keyword_in_venue()
    {
        await SeedAsync(Concert(), Marathon());

        var events = await QueryAsync(r => r.SearchAsync("Đà Nẵng"));

        Assert.Equal("Giải chạy Marathon", Assert.Single(events).Event.Name);
    }

    [Fact]
    public async Task Search_ignores_letter_case_of_ascii_letters()
    {
        await SeedAsync(Concert(), Marathon());

        var events = await QueryAsync(r => r.SearchAsync("MARATHON"));

        Assert.Equal("Giải chạy Marathon", Assert.Single(events).Event.Name);
    }

    [Theory]
    [InlineData("%")]
    [InlineData("_")]
    [InlineData("[")]
    [InlineData("\\")]
    public async Task Search_treats_wildcard_characters_as_plain_text(string keyword)
    {
        await SeedAsync(Concert(), Conference());

        Assert.Empty(await QueryAsync(r => r.SearchAsync(keyword)));
    }

    [Fact]
    public async Task Search_finds_a_literal_percent_sign_in_a_name()
    {
        await SeedAsync(NewEvent("Giảm 50% vé sớm", new DateTime(2027, 1, 1), "Hà Nội"), Concert());

        var events = await QueryAsync(r => r.SearchAsync("50%"));

        Assert.Equal("Giảm 50% vé sớm", Assert.Single(events).Event.Name);
    }

    [Fact]
    public async Task Search_returns_empty_list_when_nothing_matches()
    {
        await SeedAsync(Concert(), Conference());

        Assert.Empty(await QueryAsync(r => r.SearchAsync("không tồn tại")));
    }

    [Fact]
    public async Task Search_returns_results_ordered_by_start_time()
    {
        await SeedAsync(
            NewEvent("Hà Nội B", new DateTime(2027, 5, 1), "A"),
            NewEvent("Hà Nội A", new DateTime(2027, 1, 1), "B"));

        var events = await QueryAsync(r => r.SearchAsync("Hà Nội"));

        Assert.Equal(["Hà Nội A", "Hà Nội B"], events.Select(e => e.Event.Name));
    }
}