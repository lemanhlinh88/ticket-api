using Microsoft.EntityFrameworkCore;
using TicketHub.Data.Entities;
using TicketHub.Data.Persistence;

namespace TicketHub.Data.Seed;

/// <summary>
/// Nạp vài sự kiện mẫu khi chạy Development, để frontend có dữ liệu ngay mà không phải tạo tay qua Swagger.
/// Chỉ nạp khi bảng Events còn trống nên chạy lại API không nhân đôi dữ liệu, và dữ liệu bạn tự thêm được giữ lại.
/// </summary>
public static class SampleDataSeeder
{
    private const string StandardTicketName = "Phổ thông";
    private const string VipTicketName = "VIP";
    private const int DefaultQuantity = 100;

    public static async Task SeedAsync(TicketHubDbContext context, CancellationToken cancellationToken = default)
    {
        if (await context.Events.AnyAsync(cancellationToken))
        {
            return;
        }

        // Bảng Events trống chưa chắc bảng Venues trống (xóa hết sự kiện thì địa điểm vẫn còn, và tên địa điểm là duy nhất): dùng lại địa điểm đã có.
        Dictionary<string, Venue> venues = await context.Venues.ToDictionaryAsync(venue => venue.Name, StringComparer.OrdinalIgnoreCase, cancellationToken);

        Venue VenueNamed(string name)
        {
            if (!venues.TryGetValue(name, out Venue? venue))
            {
                venue = NewVenue(name);
                venues[name] = venue;
                context.Venues.Add(venue);
            }

            return venue;
        }

        Venue operaHouse = VenueNamed("Nhà hát Lớn Hà Nội");
        Venue conferenceCenter = VenueNamed("Trung tâm Hội nghị Quốc gia");
        Venue dragonBridge = VenueNamed("Cầu Rồng, Đà Nẵng");
        Venue museum = VenueNamed("Bảo tàng TP. Hồ Chí Minh");
        Venue coworking = VenueNamed("Toong Coworking, Hà Nội");
        Venue citadel = VenueNamed("Kinh thành Huế");

        var concert = NewEvent("Đêm nhạc Trịnh Công Sơn", new DateTime(2027, 1, 15, 19, 30, 0), operaHouse,
            "<p>Một đêm nhạc về <strong>Trịnh Công Sơn</strong> với những ca khúc quen thuộc qua giọng hát của nhiều thế hệ ca sĩ.</p>");
        var conference = NewEvent("Hội thảo .NET Việt Nam 2027", new DateTime(2027, 2, 20, 8, 30, 0), conferenceCenter,
            "<p>Hội thảo một ngày dành cho lập trình viên .NET.</p><ul><li>Các phiên kỹ thuật về ASP.NET Core và EF Core</li><li>Thảo luận mở với diễn giả</li></ul><p>Vé <strong>VIP</strong> có chỗ ngồi hàng đầu và bữa trưa cùng diễn giả.</p>");
        var marathon = NewEvent("Giải chạy Marathon Đà Nẵng", new DateTime(2027, 3, 8, 5, 0, 0), dragonBridge,
            "<p>Cự ly 5 km, 10 km, 21 km và 42 km chạy dọc bờ biển Đà Nẵng.</p>");
        var exhibition = NewEvent("Triển lãm Ảnh Sài Gòn xưa", new DateTime(2027, 4, 1, 9, 0, 0), museum,
            "<p>Hơn <em>300 bức ảnh tư liệu</em> về Sài Gòn thế kỷ 20. Vào cửa miễn phí.</p>");
        var workshop = NewEvent("Workshop Angular cho người mới", new DateTime(2027, 4, 12, 14, 0, 0), coworking,
            "<p>Buổi thực hành xây dựng một ứng dụng Angular đầu tiên. Mang theo laptop.</p>");
        var festival = NewEvent("Lễ hội Ẩm thực Huế", new DateTime(2027, 5, 3, 17, 0, 0), citadel,
            "<p>Hơn 50 gian hàng ẩm thực cung đình và dân dã trong khuôn viên Kinh thành. Vào cửa miễn phí.</p>");

        context.Events.AddRange(concert, conference, marathon, exhibition, workshop, festival);
        context.TicketTypes.AddRange(
            NewTicketType(concert, StandardTicketName, 800_000),
            NewTicketType(conference, StandardTicketName, 350_000),
            // Có thêm hạng VIP để thấy một sự kiện nhiều hạng vé; giá hiển thị là giá thấp nhất.
            NewTicketType(conference, VipTicketName, 900_000),
            NewTicketType(marathon, StandardTicketName, 500_000),
            NewTicketType(exhibition, StandardTicketName, 0),
            NewTicketType(workshop, StandardTicketName, 200_000),
            NewTicketType(festival, StandardTicketName, 0));

        await context.SaveChangesAsync(cancellationToken);
    }

    private static Venue NewVenue(string name) => new() { Id = Guid.NewGuid(), Name = name };

    private static Event NewEvent(string name, DateTime startsAt, Venue venue, string description) =>
        new() { Id = Guid.NewGuid(), Name = name, Description = description, StartsAt = startsAt, VenueId = venue.Id };

    private static TicketType NewTicketType(Event item, string name, decimal price) =>
        new() { Id = Guid.NewGuid(), EventId = item.Id, Name = name, Price = price, Quantity = DefaultQuantity };
}