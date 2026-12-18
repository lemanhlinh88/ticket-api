using System.ComponentModel.DataAnnotations;
using JetBrains.Annotations;

namespace TicketHub.Data;

/// <summary>
/// Cấu hình truy cập database (mục "Database" trong appsettings), đọc qua Options pattern và kiểm tra ngay lúc khởi động.
/// Chuỗi kết nối không nằm ở đây mà ở ConnectionStrings:TicketHub (chỗ quen thuộc của .NET, về sau B11 đưa vào Vault).
/// Mỗi môi trường chỉ ghi đè những giá trị khác mặc định trong appsettings.{Môi trường}.json hoặc biến môi trường (ví dụ Database__MaxRetryCount).
/// </summary>
[UsedImplicitly(ImplicitUseKindFlags.Assign)]
public class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>Thời gian tối đa (giây) cho một câu lệnh SQL trước khi bị hủy.</summary>
    [Range(1, 600)]
    public int CommandTimeoutSeconds { get; set; } = 30;

    /// <summary>Số lần tự thử lại khi mất kết nối thoáng qua. 0 là tắt thử lại.</summary>
    [Range(0, 10)]
    public int MaxRetryCount { get; set; } = 6;

    /// <summary>Thời gian chờ tối đa (giây) giữa hai lần thử lại.</summary>
    [Range(1, 120)]
    public int MaxRetryDelaySeconds { get; set; } = 30;

    /// <summary>
    /// Tự tạo hoặc cập nhật database theo migration khi API khởi động. Mặc định tắt: môi trường thật chạy migration có kiểm soát
    /// (dotnet ef database update hoặc script). Chỉ bật ở Development.
    /// </summary>
    public bool ApplyMigrationsOnStartup { get; set; }

    /// <summary>Nạp vài sự kiện mẫu khi API khởi động nếu bảng Events còn trống. Mặc định tắt, chỉ bật ở Development.</summary>
    public bool SeedSampleData { get; set; }
}