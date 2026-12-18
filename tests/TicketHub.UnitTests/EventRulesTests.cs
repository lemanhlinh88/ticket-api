using System.ComponentModel.DataAnnotations;
using TicketHub.Business.Events.Commands;
using TicketHub.Business.Events.Models;

namespace TicketHub.UnitTests;

/// <summary>Luật kiểm tra dữ liệu sự kiện, thử qua CreateEventCommand và UpdateEventCommand (hai lệnh dùng chung luật).</summary>
public class EventRulesTests
{
    private static readonly DateTime SomeDay = new(2027, 1, 15, 19, 30, 0);

    private static string[] FieldsWithErrors(CreateEventCommand command) =>
        command.Validate(new ValidationContext(command)).SelectMany(r => r.MemberNames).ToArray();

    [Fact]
    public void Valid_command_has_no_errors()
    {
        Assert.Empty(FieldsWithErrors(EventTestData.Create("Đêm nhạc", SomeDay, "Nhà hát Lớn", 500_000)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Blank_name_is_rejected(string? name)
    {
        Assert.Equal(["Name"], FieldsWithErrors(EventTestData.Create(name!, SomeDay, "Nhà hát Lớn", 1)));
    }

    [Fact]
    public void Name_longer_than_the_database_column_is_rejected()
    {
        Assert.Equal(["Name"], FieldsWithErrors(EventTestData.Create(new string('a', 201), SomeDay, "Nhà hát Lớn", 1)));
    }

    [Fact]
    public void Description_longer_than_the_limit_is_rejected()
    {
        Assert.Equal(["Description"], FieldsWithErrors(EventTestData.Create("Đêm nhạc", SomeDay, "Nhà hát Lớn", 1, description: new string('a', 20_001))));
    }

    [Fact]
    public void Description_exactly_at_the_limit_is_accepted()
    {
        Assert.Empty(FieldsWithErrors(EventTestData.Create("Đêm nhạc", SomeDay, "Nhà hát Lớn", 1, description: new string('a', 20_000))));
    }

    [Fact]
    public void Name_exactly_at_the_limit_is_accepted()
    {
        Assert.Empty(FieldsWithErrors(EventTestData.Create(new string('a', 200), SomeDay, "Nhà hát Lớn", 1)));
    }

    [Fact]
    public void Missing_start_time_is_rejected()
    {
        Assert.Equal(["StartsAt"], FieldsWithErrors(EventTestData.Create("Đêm nhạc", default, "Nhà hát Lớn", 1)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Blank_venue_is_rejected(string venue)
    {
        Assert.Equal(["Venue"], FieldsWithErrors(EventTestData.Create("Đêm nhạc", SomeDay, venue, 1)));
    }

    [Fact]
    public void Venue_longer_than_the_database_column_is_rejected()
    {
        Assert.Equal(["Venue"], FieldsWithErrors(EventTestData.Create("Đêm nhạc", SomeDay, new string('a', 201), 1)));
    }

    [Fact]
    public void Negative_price_is_rejected()
    {
        Assert.Equal(["Price"], FieldsWithErrors(EventTestData.Create("Đêm nhạc", SomeDay, "Nhà hát Lớn", -1)));
    }

    [Fact]
    public void Free_event_with_price_zero_is_accepted()
    {
        Assert.Empty(FieldsWithErrors(EventTestData.Create("Triển lãm", SomeDay, "Bảo tàng", 0)));
    }

    [Fact]
    public void Every_wrong_field_is_reported_at_once()
    {
        Assert.Equal(["Name", "StartsAt", "Venue", "Price"], FieldsWithErrors(EventTestData.Create("", default, "", -5)));
    }

    [Fact]
    public void Update_command_uses_the_same_rules()
    {
        var command = EventTestData.Update(Guid.NewGuid(), "", SomeDay, "Nhà hát Lớn", 1);

        var fields = command.Validate(new ValidationContext(command)).SelectMany(r => r.MemberNames);

        Assert.Equal(["Name"], fields);
    }

    // ---- Danh sách hạng vé ----

    private static string[] TicketTypeFields(params TicketTypeModel?[] ticketTypes) =>
        FieldsWithErrors(EventTestData.Create("Đêm nhạc", SomeDay, "Nhà hát Lớn", 1, ticketTypes.Select(t => t!).ToList()));

    [Fact]
    public void Valid_ticket_type_list_has_no_errors()
    {
        Assert.Empty(TicketTypeFields(EventTestData.Ticket("Phổ thông", 100), EventTestData.Ticket("VIP", 900, 0)));
    }

    [Fact]
    public void Missing_ticket_type_list_is_accepted_because_it_is_optional()
    {
        Assert.Empty(FieldsWithErrors(EventTestData.Create("Đêm nhạc", SomeDay, "Nhà hát Lớn", 1, ticketTypes: null)));
    }

    [Fact]
    public void Empty_ticket_type_list_is_accepted()
    {
        Assert.Empty(TicketTypeFields());
    }

    [Fact]
    public void Blank_ticket_type_name_is_rejected_and_points_at_the_right_item()
    {
        Assert.Equal(["TicketTypes[1].Name"], TicketTypeFields(EventTestData.Ticket("Phổ thông", 1), EventTestData.Ticket(" ", 1)));
    }

    [Fact]
    public void Ticket_type_name_longer_than_the_database_column_is_rejected()
    {
        Assert.Equal(["TicketTypes[0].Name"], TicketTypeFields(EventTestData.Ticket(new string('a', 101), 1)));
    }

    [Fact]
    public void Negative_ticket_type_price_is_rejected()
    {
        Assert.Equal(["TicketTypes[0].Price"], TicketTypeFields(EventTestData.Ticket("VIP", -1)));
    }

    [Fact]
    public void Negative_ticket_quantity_is_rejected()
    {
        Assert.Equal(["TicketTypes[0].Quantity"], TicketTypeFields(EventTestData.Ticket("VIP", 1, -5)));
    }

    [Fact]
    public void Duplicate_ticket_type_names_are_rejected_ignoring_case_and_spaces()
    {
        Assert.Equal(["TicketTypes[1].Name"], TicketTypeFields(EventTestData.Ticket("VIP", 1), EventTestData.Ticket(" vip ", 2)));
    }

    [Fact]
    public void Null_item_in_the_ticket_type_list_is_rejected_instead_of_crashing()
    {
        Assert.Equal(["TicketTypes[0]"], TicketTypeFields(new TicketTypeModel?[] { null }));
    }
}