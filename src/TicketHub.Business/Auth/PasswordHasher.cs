using BCrypt.Net;
using Microsoft.Extensions.Options;

namespace TicketHub.Business.Auth;

/// <summary>Băm và kiểm tra mật khẩu. Tầng Business chỉ biết interface này, không biết thuật toán bên dưới.</summary>
public interface IPasswordHasher
{
    /// <summary>Băm mật khẩu. Mỗi lần gọi ra một chuỗi khác nhau vì muối ngẫu nhiên nằm ngay trong chuỗi băm.</summary>
    string Hash(string password);

    /// <summary>
    /// Kiểm tra mật khẩu với chuỗi băm đã lưu. <paramref name="hash"/> là null khi không có tài khoản: hàm vẫn tốn thời gian băm như thường
    /// rồi trả false, để thời gian phản hồi không cho kẻ dò biết email nào có đăng ký.
    /// </summary>
    bool Verify(string password, string? hash);
}

/// <summary>
/// Cài đặt bằng BCrypt. Dùng bản "Enhanced" (băm SHA-384 trước rồi mới BCrypt): BCrypt gốc chỉ đọc 72 byte đầu của mật khẩu,
/// nên hai mật khẩu dài giống nhau ở 72 byte đầu sẽ bị coi là một. Bản Enhanced không có giới hạn này.
/// </summary>
public class BcryptPasswordHasher : IPasswordHasher
{
    private readonly int _workFactor;

    /// <summary>Chuỗi băm giả có cùng hệ số công việc, dùng để tốn thời gian tương đương khi email không tồn tại.</summary>
    private readonly string _dummyHash;

    public BcryptPasswordHasher(IOptions<PasswordOptions> options)
    {
        _workFactor = options.Value.WorkFactor;
        _dummyHash = BCrypt.Net.BCrypt.EnhancedHashPassword(Guid.NewGuid().ToString("N"), _workFactor);
    }

    public string Hash(string password) => BCrypt.Net.BCrypt.EnhancedHashPassword(password, _workFactor);

    public bool Verify(string password, string? hash)
    {
        if (hash is null)
        {
            BCrypt.Net.BCrypt.EnhancedVerify(password, _dummyHash);

            return false;
        }

        try
        {
            return BCrypt.Net.BCrypt.EnhancedVerify(password, hash);
        }
        catch (Exception exception) when (exception is SaltParseException or ArgumentException)
        {
            // Chuỗi băm trong database hỏng, cụt hoặc không phải BCrypt (thư viện báo bằng các loại lỗi khác nhau tùy hỏng ở đâu,
            // ArgumentOutOfRangeException cũng là ArgumentException): coi như sai mật khẩu, không để thành lỗi 500.
            return false;
        }
    }
}