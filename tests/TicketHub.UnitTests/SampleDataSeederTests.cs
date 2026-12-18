using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TicketHub.Data.Entities;
using TicketHub.Data.Persistence;
using TicketHub.Data.Seed;

namespace TicketHub.UnitTests;

/// <summary>SampleDataSeeder trên SQLite trong RAM: nạp dữ liệu mẫu đúng một lần và không đè dữ liệu có sẵn.</summary>
public sealed class SampleDataSeederTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:;Foreign Keys=False");
    private readonly DbContextOptions<TicketHubDbContext> _options;

    public SampleDataSeederTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<TicketHubDbContext>().UseSqlite(_connection).Options;

        using var context = new TicketHubDbContext(_options);
        context.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    private async Task SeedAsync()
    {
        await using var context = new TicketHubDbContext(_options);
        await SampleDataSeeder.SeedAsync(context);
    }

    [Fact]
    public async Task Every_sample_event_has_a_description_that_the_sanitizer_leaves_untouched()
    {
        await SeedAsync();

        await using var context = new TicketHubDbContext(_options);
        var sanitizer = new TicketHub.Business.Events.EventDescriptionSanitizer();
        var descriptions = await context.Events.Select(e => e.Description).ToListAsync();

        Assert.All(descriptions, description =>
        {
            Assert.NotEmpty(description);
            Assert.Equal(description, sanitizer.Sanitize(description));
        });
    }

    [Fact]
    public async Task Seeds_sample_events_venues_and_ticket_types_into_an_empty_database()
    {
        await SeedAsync();

        await using var context = new TicketHubDbContext(_options);
        Assert.Equal(6, await context.Events.CountAsync());
        Assert.Equal(6, await context.Venues.CountAsync());
        Assert.Equal(7, await context.TicketTypes.CountAsync());
    }

    [Fact]
    public async Task Venues_left_over_after_all_events_were_deleted_are_reused_instead_of_colliding()
    {
        await SeedAsync();
        await using (var context = new TicketHubDbContext(_options))
        {
            context.TicketTypes.RemoveRange(context.TicketTypes);
            context.Events.RemoveRange(context.Events);
            await context.SaveChangesAsync();
        }

        await SeedAsync();

        await using var check = new TicketHubDbContext(_options);
        Assert.Equal((6, 6, 7), (await check.Events.CountAsync(), await check.Venues.CountAsync(), await check.TicketTypes.CountAsync()));
    }

    [Fact]
    public async Task A_venue_the_user_already_has_keeps_its_id_when_sample_data_is_added()
    {
        var existing = new Venue { Id = Guid.NewGuid(), Name = "Nhà hát Lớn Hà Nội" };
        await using (var context = new TicketHubDbContext(_options))
        {
            context.Venues.Add(existing);
            await context.SaveChangesAsync();
        }

        await SeedAsync();

        await using var check = new TicketHubDbContext(_options);
        Assert.Equal(existing.Id, (await check.Events.SingleAsync(item => item.Name == "Đêm nhạc Trịnh Công Sơn")).VenueId);
    }

    [Fact]
    public async Task Every_seeded_event_points_at_an_existing_venue_and_has_a_ticket_type()
    {
        await SeedAsync();

        await using var context = new TicketHubDbContext(_options);
        var venueIds = await context.Venues.Select(v => v.Id).ToListAsync();
        var events = await context.Events.ToListAsync();
        var eventIdsWithTickets = await context.TicketTypes.Select(t => t.EventId).Distinct().ToListAsync();
        Assert.All(events, e => Assert.Contains(e.VenueId, venueIds));
        Assert.All(events, e => Assert.Contains(e.Id, eventIdsWithTickets));
    }

    [Fact]
    public async Task Every_seeded_ticket_type_belongs_to_an_existing_event()
    {
        await SeedAsync();

        await using var context = new TicketHubDbContext(_options);
        var eventIds = await context.Events.Select(e => e.Id).ToListAsync();
        var ticketTypes = await context.TicketTypes.ToListAsync();
        Assert.All(ticketTypes, t => Assert.Contains(t.EventId, eventIds));
    }

    [Fact]
    public async Task The_conference_has_two_ticket_types_so_the_ui_can_show_a_multi_tier_event()
    {
        await SeedAsync();

        await using var context = new TicketHubDbContext(_options);
        var conference = await context.Events.SingleAsync(e => e.Name.Contains("Hội thảo"));
        var names = await context.TicketTypes.Where(t => t.EventId == conference.Id).OrderBy(t => t.Price).Select(t => t.Name).ToListAsync();
        Assert.Equal(["Phổ thông", "VIP"], names);
    }

    [Fact]
    public async Task Includes_free_events_with_price_zero()
    {
        await SeedAsync();

        await using var context = new TicketHubDbContext(_options);
        Assert.Equal(2, await context.TicketTypes.CountAsync(t => t.Price == 0));
    }

    [Fact]
    public async Task Running_twice_does_not_duplicate_the_data()
    {
        await SeedAsync();
        await SeedAsync();

        await using var context = new TicketHubDbContext(_options);
        Assert.Equal(6, await context.Events.CountAsync());
        Assert.Equal(7, await context.TicketTypes.CountAsync());
    }

    [Fact]
    public async Task Leaves_the_database_alone_when_it_already_has_events()
    {
        await using (var context = new TicketHubDbContext(_options))
        {
            context.Events.Add(new Event { Id = Guid.NewGuid(), Name = "Sự kiện tự thêm", StartsAt = new DateTime(2028, 1, 1), VenueId = Guid.NewGuid() });
            await context.SaveChangesAsync();
        }

        await SeedAsync();

        await using var verify = new TicketHubDbContext(_options);
        var only = await verify.Events.SingleAsync();
        Assert.Equal("Sự kiện tự thêm", only.Name);
        Assert.Equal(0, await verify.TicketTypes.CountAsync());
    }
}