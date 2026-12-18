namespace TicketHub.Business.TicketConfigs;

/// <summary>Dữ liệu gửi lên để kiểm tra chữ ký: nội dung XML nguyên văn (kể cả khoảng trắng, vì chữ ký phủ cả chúng).</summary>
public class VerifyTicketConfigModel
{
    public string Xml { get; set; } = string.Empty;
}

/// <summary>Kết quả kiểm tra. Khi hợp lệ thì có thêm vài thông tin đọc từ chính tài liệu đã được kiểm tra.</summary>
public class TicketConfigVerificationDto
{
    public bool IsValid { get; set; }

    /// <summary>Tên giá trị của <c>XmlSignatureStatus</c>, ví dụ "Valid", "InvalidSignature".</summary>
    public string Status { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;
    public Guid? EventId { get; set; }
    public string? EventName { get; set; }
    public DateTime? IssuedAt { get; set; }
}

/// <summary>Khóa công khai để bên ngoài tự kiểm tra chữ ký mà không cần gọi API.</summary>
public class SigningPublicKeyDto
{
    public string KeyId { get; set; } = string.Empty;
    public string Algorithm { get; set; } = string.Empty;
    public string PublicKeyPem { get; set; } = string.Empty;
}