using TicketHub.Business.Events.Commands;
using TicketHub.Business.Events.Models;

namespace TicketHub.UnitTests;

/// <summary>Dựng nhanh Command từ giá trị rời, để test không phải lặp lại việc tạo Model mỗi lần.</summary>
internal static class EventTestData
{
    public static CreateEventCommand Create(string? name, DateTime startsAt, string? venue, decimal price) =>
        new(new CreateEventModel { Name = name!, StartsAt = startsAt, Venue = venue!, Price = price });

    public static UpdateEventCommand Update(Guid id, string? name, DateTime startsAt, string? venue, decimal price) =>
        new(id, new UpdateEventModel { Name = name!, StartsAt = startsAt, Venue = venue!, Price = price });
}