namespace TicketHub.Business.Common.Exceptions;

/// <summary>
/// Request không hợp lệ. Ném từ ValidationBehavior trước khi handler chạy; tầng API đổi thành HTTP 400.
/// Tên có tiền tố "Request" để không trùng System.ComponentModel.DataAnnotations.ValidationException.
/// </summary>
public class RequestValidationException(IReadOnlyDictionary<string, string[]> errors)
    : Exception("Dữ liệu gửi lên không hợp lệ.")
{
    /// <summary>Lỗi theo từng trường: tên trường -> các thông báo lỗi.</summary>
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}