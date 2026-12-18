using AutoMapper;
using TicketHub.Business.Events.Models;
using TicketHub.Data.Entities;
using TicketHub.Data.Repositories;
using static TicketHub.UnitTests.EventTestData;

namespace TicketHub.UnitTests;

/// <summary>EventProfile: cấu hình AutoMapper đúng và map đúng cả ba hướng (tạo, sửa vào dữ liệu đã có, trả ra DTO).</summary>
public class EventProfileTests
{
    private static readonly IMapper Mapper = TestMapper.Create();
    private static readonly DateTime SomeDay = new(2027, 1, 15, 19, 30, 0);

    private static EventDetails Stored(params (string Name, decimal Price, int Quantity)[] ticketTypes) => new()
    {
        Event = new Event { Id = Guid.NewGuid(), Name = "Cũ", StartsAt = SomeDay, VenueId = Guid.NewGuid() },
        Venue = new Venue { Id = Guid.NewGuid(), Name = "Nhà hát cũ" },
        TicketTypes = ticketTypes.Select(t => new TicketType { Id = Guid.NewGuid(), Name = t.Name, Price = t.Price, Quantity = t.Quantity }).ToList()
    };

    [Fact]
    public void Configuration_is_valid()
    {
        // Báo ngay nếu có thuộc tính đích nào không được map (quên hoặc gõ sai tên).
        TestMapper.CreateConfiguration().AssertConfigurationIsValid();
    }

    // ---- Tạo: model -> EventDetails ----

    [Fact]
    public void Create_generates_a_new_event_id_each_time()
    {
        var model = CreateModel("Đêm nhạc", SomeDay, "Nhà hát Lớn", 1);

        var first = Mapper.Map<EventDetails>(model);
        var second = Mapper.Map<EventDetails>(model);

        Assert.NotEqual(Guid.Empty, first.Event.Id);
        Assert.NotEqual(first.Event.Id, second.Event.Id);
    }

    [Fact]
    public void Create_trims_name_and_venue()
    {
        var details = Mapper.Map<EventDetails>(CreateModel("  Đêm nhạc ", SomeDay, " Nhà hát Lớn  ", 1));

        Assert.Equal("Đêm nhạc", details.Event.Name);
        Assert.Equal("Nhà hát Lớn", details.Venue.Name);
        Assert.Equal(SomeDay, details.Event.StartsAt);
    }

    [Fact]
    public void Create_without_a_ticket_type_list_makes_one_default_ticket_type_from_the_price()
    {
        var details = Mapper.Map<EventDetails>(CreateModel("Đêm nhạc", SomeDay, "Nhà hát Lớn", 800_000));

        var ticketType = Assert.Single(details.TicketTypes);
        Assert.Equal(("Phổ thông", 800_000m, 100), (ticketType.Name, ticketType.Price, ticketType.Quantity));
        Assert.NotEqual(Guid.Empty, ticketType.Id);
    }

    [Fact]
    public void Create_with_a_ticket_type_list_ignores_the_single_price()
    {
        var details = Mapper.Map<EventDetails>(CreateModel("Đêm nhạc", SomeDay, "Nhà hát Lớn", 999, [Ticket("  VIP ", 1_200_000, 20)]));

        var ticketType = Assert.Single(details.TicketTypes);
        Assert.Equal(("VIP", 1_200_000m, 20), (ticketType.Name, ticketType.Price, ticketType.Quantity));
    }

    [Fact]
    public void Create_gives_every_new_ticket_type_its_own_id()
    {
        var details = Mapper.Map<EventDetails>(CreateModel("Đêm nhạc", SomeDay, "Nhà hát Lớn", 0, [Ticket("A", 1), Ticket("B", 2)]));

        Assert.Equal(2, details.TicketTypes.Select(t => t.Id).Distinct().Count());
        Assert.DoesNotContain(details.TicketTypes, t => t.Id == Guid.Empty);
    }

    // ---- Sửa: model -> EventDetails đã có ----

    [Fact]
    public void Update_keeps_event_and_venue_ids_and_changes_the_fields()
    {
        var stored = Stored(("Phổ thông", 100m, 10));
        var eventId = stored.Event.Id;
        var venueId = stored.Venue.Id;

        Mapper.Map(UpdateModel(" Mới ", SomeDay.AddDays(1), " Huế ", 100), stored);

        Assert.Equal((eventId, "Mới", SomeDay.AddDays(1)), (stored.Event.Id, stored.Event.Name, stored.Event.StartsAt));
        Assert.Equal((venueId, "Huế"), (stored.Venue.Id, stored.Venue.Name));
    }

    [Fact]
    public void Update_without_a_ticket_type_list_changes_the_default_ticket_type_and_keeps_the_others()
    {
        var stored = Stored(("Phổ thông", 100m, 10), ("VIP", 900m, 5));

        Mapper.Map(UpdateModel("Mới", SomeDay, "Huế", 250), stored);

        Assert.Equal([("Phổ thông", 250m, 10), ("VIP", 900m, 5)], stored.TicketTypes.Select(t => (t.Name, t.Price, t.Quantity)));
    }

    [Fact]
    public void Update_without_a_ticket_type_list_creates_the_default_ticket_type_when_missing()
    {
        var stored = Stored(("VIP", 900m, 5));

        Mapper.Map(UpdateModel("Mới", SomeDay, "Huế", 250), stored);

        Assert.Equal(["VIP", "Phổ thông"], stored.TicketTypes.Select(t => t.Name));
    }

    [Fact]
    public void Update_with_a_ticket_type_list_updates_a_ticket_type_with_the_same_name_in_place()
    {
        var stored = Stored(("Phổ thông", 100m, 10));
        var originalId = stored.TicketTypes[0].Id;

        Mapper.Map(UpdateModel("Mới", SomeDay, "Huế", 0, [Ticket("phổ THÔNG", 300, 40)]), stored);

        var ticketType = Assert.Single(stored.TicketTypes);
        Assert.Equal((originalId, "phổ THÔNG", 300m, 40), (ticketType.Id, ticketType.Name, ticketType.Price, ticketType.Quantity));
    }

    [Fact]
    public void Update_with_a_ticket_type_list_adds_a_new_one_and_drops_the_one_not_listed()
    {
        var stored = Stored(("Phổ thông", 100m, 10), ("VIP", 900m, 5));
        var standardId = stored.TicketTypes[0].Id;

        Mapper.Map(UpdateModel("Mới", SomeDay, "Huế", 0, [Ticket("Phổ thông", 100, 10), Ticket("Sinh viên", 50, 30)]), stored);

        Assert.Equal(["Phổ thông", "Sinh viên"], stored.TicketTypes.Select(t => t.Name));
        Assert.Equal(standardId, stored.TicketTypes[0].Id);
        Assert.NotEqual(Guid.Empty, stored.TicketTypes[1].Id);
    }

    [Fact]
    public void Update_with_an_empty_ticket_type_list_drops_every_ticket_type()
    {
        var stored = Stored(("Phổ thông", 100m, 10), ("VIP", 900m, 5));

        Mapper.Map(UpdateModel("Mới", SomeDay, "Huế", 0, []), stored);

        Assert.Empty(stored.TicketTypes);
    }

    // ---- Trả ra: EventDetails -> DTO ----

    [Fact]
    public void Dto_flattens_event_and_venue_and_shows_the_lowest_price()
    {
        var stored = Stored(("VIP", 900m, 5), ("Phổ thông", 100m, 10));

        var dto = Mapper.Map<EventDto>(stored);

        Assert.Equal((stored.Event.Id, "Cũ", SomeDay, "Nhà hát cũ", 100m), (dto.Id, dto.Name, dto.StartsAt, dto.Venue, dto.Price));
    }

    [Fact]
    public void Dto_lists_ticket_types_with_their_ids_prices_and_quantities()
    {
        var stored = Stored(("Phổ thông", 100m, 10));

        var ticketType = Assert.Single(Mapper.Map<EventDto>(stored).TicketTypes);

        Assert.Equal((stored.TicketTypes[0].Id, "Phổ thông", 100m, 10), (ticketType.Id, ticketType.Name, ticketType.Price, ticketType.Quantity));
    }

    [Fact]
    public void Dto_has_price_zero_and_no_ticket_types_when_event_has_none()
    {
        var dto = Mapper.Map<EventDto>(Stored());

        Assert.Equal(0, dto.Price);
        Assert.Empty(dto.TicketTypes);
    }
}