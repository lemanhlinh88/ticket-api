using TicketHub.Business.Events.Models;
using TicketHub.Data.Entities;
using TicketHub.Data.Repositories;

namespace TicketHub.Business.Events;

/// <summary>Đổi qua lại giữa dữ liệu tầng Data và DTO (trả ra API). B4 sẽ thay bằng AutoMapper.</summary>
internal static class EventMapper
{
    /// <summary>Tên hạng vé mặc định: request hiện chỉ có một giá nên được lưu thành hạng vé này.</summary>
    public const string DefaultTicketTypeName = "Phổ thông";

    /// <summary>Số vé phát hành cho hạng mặc định, cho tới khi API cho nhập số lượng.</summary>
    public const int DefaultTicketQuantity = 100;

    /// <summary>
    /// Giá trong DTO là giá thấp nhất trong các hạng vé ("từ 350.000 ₫"), 0 nếu sự kiện chưa có hạng vé nào.
    /// Giữ nguyên JSON cũ (name, startsAt, venue, price) để frontend không phải đổi.
    /// </summary>
    public static EventDto ToDto(EventDetails details) => new(
        details.Event.Id,
        details.Event.Name,
        details.Event.StartsAt,
        details.Venue.Name,
        details.TicketTypes.Count == 0 ? 0 : details.TicketTypes.Min(t => t.Price));

    /// <summary>
    /// Chỉ mô tả những gì request nói: địa điểm theo tên và một hạng vé mặc định mang giá đã nhập.
    /// Repository lo việc dùng lại địa điểm đã có, điền các Id liên kết và đối chiếu hạng vé với dữ liệu trong SQL Server.
    /// </summary>
    public static EventDetails ToDetails(Guid id, string name, DateTime startsAt, string venue, decimal price) => new()
    {
        Event = new Event { Id = id, Name = name, StartsAt = startsAt },
        Venue = new Venue { Name = venue },
        TicketTypes =
        [
            new TicketType
            {
                Id = Guid.NewGuid(),
                Name = DefaultTicketTypeName,
                Price = price,
                Quantity = DefaultTicketQuantity
            }
        ]
    };
}