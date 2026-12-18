using System.ComponentModel.DataAnnotations;
using TicketHub.Data.Persistence.Configurations;

namespace TicketHub.Business.Events;

/// <summary>
/// Luật kiểm tra chung cho dữ liệu sự kiện, dùng cho cả tạo mới và sửa để hai nơi không lệch nhau.
/// Độ dài tối đa lấy từ cấu hình cột của database: tên dài hơn cột chứa được thì từ chối ngay ở đây (400)
/// thay vì để SQL Server báo lỗi cắt chuỗi (500).
/// </summary>
internal static class EventRules
{
    public static IEnumerable<ValidationResult> Validate(string? name, DateTime startsAt, string? venue, decimal price)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            yield return new ValidationResult("Tên sự kiện không được để trống.", ["Name"]);
        }
        else if (name.Trim().Length > EventConfiguration.NameMaxLength)
        {
            yield return new ValidationResult($"Tên sự kiện tối đa {EventConfiguration.NameMaxLength} ký tự.", ["Name"]);
        }

        if (startsAt == default)
        {
            yield return new ValidationResult("Thời gian bắt đầu là bắt buộc.", ["StartsAt"]);
        }

        if (string.IsNullOrWhiteSpace(venue))
        {
            yield return new ValidationResult("Địa điểm không được để trống.", ["Venue"]);
        }
        else if (venue.Trim().Length > VenueConfiguration.NameMaxLength)
        {
            yield return new ValidationResult($"Địa điểm tối đa {VenueConfiguration.NameMaxLength} ký tự.", ["Venue"]);
        }

        if (price < 0)
        {
            yield return new ValidationResult("Giá vé không được âm.", ["Price"]);
        }
    }
}