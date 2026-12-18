using System.ComponentModel.DataAnnotations;
using TicketHub.Business.Events.Models;
using TicketHub.Data.Persistence.Configurations;

namespace TicketHub.Business.Events;

/// <summary>
/// Luật kiểm tra chung cho dữ liệu sự kiện, dùng cho cả tạo mới và sửa để hai nơi không lệch nhau.
/// Độ dài tối đa lấy từ cấu hình cột của database: tên dài hơn cột chứa được thì từ chối ngay ở đây (400)
/// thay vì để SQL Server báo lỗi cắt chuỗi (500).
/// </summary>
internal static class EventRules
{
    /// <summary>Độ dài tối đa của mô tả CHƯA lọc. Cột trong database là nvarchar(max) nên giới hạn này chỉ để chặn request quá lớn trước khi tốn công lọc.</summary>
    public const int DescriptionMaxLength = 20_000;

    public static IEnumerable<ValidationResult> Validate(SaveEventModel model)
    {
        if (string.IsNullOrWhiteSpace(model.Name))
        {
            yield return new ValidationResult("Tên sự kiện không được để trống.", ["Name"]);
        }
        else if (model.Name.Trim().Length > EventConfiguration.NameMaxLength)
        {
            yield return new ValidationResult($"Tên sự kiện tối đa {EventConfiguration.NameMaxLength} ký tự.", ["Name"]);
        }

        if (model.Description is { Length: > DescriptionMaxLength })
        {
            yield return new ValidationResult($"Mô tả tối đa {DescriptionMaxLength} ký tự.", ["Description"]);
        }

        if (model.StartsAt == default)
        {
            yield return new ValidationResult("Thời gian bắt đầu là bắt buộc.", ["StartsAt"]);
        }

        if (string.IsNullOrWhiteSpace(model.Venue))
        {
            yield return new ValidationResult("Địa điểm không được để trống.", ["Venue"]);
        }
        else if (model.Venue.Trim().Length > VenueConfiguration.NameMaxLength)
        {
            yield return new ValidationResult($"Địa điểm tối đa {VenueConfiguration.NameMaxLength} ký tự.", ["Venue"]);
        }

        if (model.Price < 0)
        {
            yield return new ValidationResult("Giá vé không được âm.", ["Price"]);
        }

        foreach (ValidationResult error in ValidateTicketTypes(model.TicketTypes))
        {
            yield return error;
        }
    }

    private static IEnumerable<ValidationResult> ValidateTicketTypes(List<TicketTypeModel>? ticketTypes)
    {
        if (ticketTypes is null)
        {
            yield break;
        }

        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int index = 0; index < ticketTypes.Count; index++)
        {
            TicketTypeModel? ticketType = ticketTypes[index];
            string field = $"TicketTypes[{index}]";

            if (ticketType is null)
            {
                yield return new ValidationResult("Hạng vé không được để trống.", [field]);
                continue;
            }

            if (string.IsNullOrWhiteSpace(ticketType.Name))
            {
                yield return new ValidationResult("Tên hạng vé không được để trống.", [$"{field}.Name"]);
            }
            else if (ticketType.Name.Trim().Length > TicketTypeConfiguration.NameMaxLength)
            {
                yield return new ValidationResult($"Tên hạng vé tối đa {TicketTypeConfiguration.NameMaxLength} ký tự.", [$"{field}.Name"]);
            }
            else if (!seenNames.Add(ticketType.Name.Trim()))
            {
                // Trong một sự kiện, hai hạng vé không được trùng tên (database cũng có chỉ mục duy nhất).
                yield return new ValidationResult("Tên hạng vé bị trùng trong cùng một sự kiện.", [$"{field}.Name"]);
            }

            if (ticketType.Price < 0)
            {
                yield return new ValidationResult("Giá hạng vé không được âm.", [$"{field}.Price"]);
            }

            if (ticketType.Quantity < 0)
            {
                yield return new ValidationResult("Số vé không được âm.", [$"{field}.Quantity"]);
            }
        }
    }
}