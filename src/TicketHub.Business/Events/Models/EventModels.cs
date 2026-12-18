namespace TicketHub.Business.Events.Models;

/// <summary>Một hạng vé client gửi lên khi tạo hoặc sửa sự kiện. Hạng vé được nhận ra bằng tên (không phân biệt hoa thường).</summary>
public class TicketTypeModel
{
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }

    /// <summary>Số vé phát hành cho hạng này.</summary>
    public int Quantity { get; set; }
}

/// <summary>
/// Phần dữ liệu chung của thân request khi tạo và sửa sự kiện, để hai nơi dùng cùng một luật kiểm tra và cùng một cấu hình map.
/// </summary>
public abstract class SaveEventModel
{
    public string Name { get; set; } = string.Empty;
    public DateTime StartsAt { get; set; }
    public string Venue { get; set; } = string.Empty;

    /// <summary>
    /// Mô tả dạng HTML. Server lọc HTML này trước khi lưu (<see cref="IDescriptionSanitizer"/>), nên cái được lưu và trả về có thể khác cái đã gửi.
    /// Null: không đụng tới (tạo thì để trống, sửa thì giữ mô tả hiện có). Chuỗi rỗng: xóa mô tả.
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// Giá của hạng vé mặc định "Phổ thông". Chỉ dùng khi <see cref="TicketTypes"/> không được gửi (null),
    /// để client cũ chỉ biết một giá vẫn chạy như trước.
    /// </summary>
    public decimal Price { get; set; }

    /// <summary>
    /// Danh sách hạng vé đầy đủ. Null: dùng <see cref="Price"/> như trước. Khác null: đây chính là danh sách hạng vé của sự kiện,
    /// khi sửa thì hạng nào không còn trong danh sách sẽ bị xóa (danh sách rỗng nghĩa là xóa hết).
    /// </summary>
    public List<TicketTypeModel>? TicketTypes { get; set; }
}

/// <summary>Thân của POST /api/v1/events. Luật kiểm tra nằm ở <see cref="EventRules"/>.</summary>
public class CreateEventModel : SaveEventModel;

/// <summary>Thân của PUT /api/v1/events/{id}. Id nằm trên đường dẫn, không nằm ở đây.</summary>
public class UpdateEventModel : SaveEventModel;

/// <summary>Một hạng vé của sự kiện trong dữ liệu trả ra API.</summary>
public class TicketTypeDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public int Quantity { get; set; }
}

/// <summary>Sự kiện trả ra API. <see cref="Price"/> là giá thấp nhất trong các hạng vé (giữ nguyên JSON cũ cho frontend).</summary>
public class EventDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;

    /// <summary>HTML đã lọc (xem <see cref="IDescriptionSanitizer"/>).</summary>
    public string Description { get; set; } = string.Empty;
    public DateTime StartsAt { get; set; }
    public string Venue { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public List<TicketTypeDto> TicketTypes { get; set; } = [];
}