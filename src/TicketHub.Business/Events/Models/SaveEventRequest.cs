namespace TicketHub.Business.Events.Models;

/// <summary>Dữ liệu client gửi lên khi tạo hoặc sửa sự kiện (POST và PUT dùng chung).</summary>
public record SaveEventRequest(string Name, DateTime StartsAt, string Venue, decimal Price);
