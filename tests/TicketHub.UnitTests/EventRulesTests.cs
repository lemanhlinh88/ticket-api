using System.ComponentModel.DataAnnotations;
using TicketHub.Business.Events.Commands;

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
}