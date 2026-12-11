using TicketHub.Data.Entities;
using TicketHub.Data.Repositories;

namespace TicketHub.Data.Seed;

/// <summary>
/// Nạp vài sự kiện mẫu khi chạy Development, để frontend có dữ liệu ngay mà không phải tạo tay qua Swagger.
/// Dữ liệu nằm trong RAM nên mỗi lần chạy lại API là về đúng bộ mẫu này. B2 sẽ thay bằng seed của EF Core.
/// </summary>
public static class SampleEventSeeder
{
    public static void Seed(IEventRepository repository)
    {
        foreach (var sample in CreateSampleEvents())
        {
            repository.Add(sample);
        }
    }

    private static IEnumerable<Event> CreateSampleEvents()
    {
        yield return Sample("Đêm nhạc Trịnh Công Sơn", new DateTime(2027, 1, 15, 19, 30, 0), "Nhà hát Lớn Hà Nội", 800_000);
        yield return Sample("Hội thảo .NET Việt Nam 2027", new DateTime(2027, 2, 20, 8, 30, 0), "Trung tâm Hội nghị Quốc gia", 350_000);
        yield return Sample("Giải chạy Marathon Đà Nẵng", new DateTime(2027, 3, 8, 5, 0, 0), "Cầu Rồng, Đà Nẵng", 500_000);
        yield return Sample("Triển lãm Ảnh Sài Gòn xưa", new DateTime(2027, 4, 1, 9, 0, 0), "Bảo tàng TP. Hồ Chí Minh", 0);
        yield return Sample("Workshop Angular cho người mới", new DateTime(2027, 4, 12, 14, 0, 0), "Toong Coworking, Hà Nội", 200_000);
        yield return Sample("Lễ hội Ẩm thực Huế", new DateTime(2027, 5, 3, 17, 0, 0), "Kinh thành Huế", 0);
    }

    private static Event Sample(string name, DateTime startsAt, string venue, decimal price) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        StartsAt = startsAt,
        Venue = venue,
        Price = price
    };
}
