using System.Diagnostics.CodeAnalysis;
using System.DirectoryServices.AccountManagement;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Novell.Directory.Ldap;
using TicketHub.Data.Entities;

namespace TicketHub.Business.Auth;

/// <summary>Người dùng đã được thư mục công ty xác thực. Vai trò suy ra từ nhóm: null nghĩa là không thuộc nhóm nào được phép.</summary>
public class DirectoryUser
{
    public string ExternalId { get; init; } = string.Empty;
    public string? Email { get; init; }
    public string? DisplayName { get; init; }
    public UserRole? Role { get; init; }
}

public enum DirectoryAuthStatus
{
    Authenticated,

    /// <summary>Không có người dùng này, hoặc sai mật khẩu. Cố ý không phân biệt hai trường hợp.</summary>
    InvalidCredentials,

    /// <summary>Không nói chuyện được với thư mục: mất kết nối, quá thời gian, tài khoản tra cứu bị từ chối, cấu hình sai.</summary>
    Unavailable
}

public class DirectoryAuthResult
{
    public DirectoryAuthStatus Status { get; init; }
    public DirectoryUser? User { get; init; }
}

/// <summary>Cổng vào thư mục tài khoản công ty. Có hai cách cài đặt: LDAP chuẩn (mọi hệ điều hành) và Active Directory của Windows.</summary>
public interface ILdapDirectory
{
    /// <summary>
    /// Kiểm tra tên đăng nhập và mật khẩu rồi đọc thông tin và nhóm của người dùng. Không ném lỗi khi thư mục không dùng được
    /// (trả <see cref="DirectoryAuthStatus.Unavailable"/>), chỉ ném khi người gọi chủ động hủy.
    /// </summary>
    Task<DirectoryAuthResult> AuthenticateAsync(string username, string password, CancellationToken cancellationToken);
}

/// <summary>Thoát ký tự đặc biệt của bộ lọc LDAP (RFC 4515) để dữ liệu người dùng nhập vào không bao giờ trở thành cú pháp của bộ lọc.</summary>
public static class LdapFilter
{
    public static string Escape(string value)
    {
        var builder = new StringBuilder(value.Length);

        foreach (char character in value)
        {
            switch (character)
            {
                case '\\': builder.Append("\\5c"); break;
                case '*': builder.Append("\\2a"); break;
                case '(': builder.Append("\\28"); break;
                case ')': builder.Append("\\29"); break;
                case '\0': builder.Append("\\00"); break;
                default: builder.Append(character); break;
            }
        }

        return builder.ToString();
    }
}

/// <summary>
/// Xác thực qua LDAP chuẩn bằng Novell.Directory.Ldap, chạy được trên Linux, macOS và Windows. Ba bước:
/// (1) dùng tài khoản chỉ đọc để TÌM người dùng và lấy DN của họ, (2) mở kết nối riêng và BIND bằng DN đó cùng mật khẩu người dùng gõ
/// (thư mục tự kiểm tra mật khẩu, TicketHub không bao giờ thấy chuỗi băm), (3) quay lại kết nối tra cứu để xem họ thuộc nhóm nào.
/// </summary>
public sealed class NovellLdapDirectory(IOptions<LdapOptions> options, ILogger<NovellLdapDirectory> logger) : ILdapDirectory
{
    private const string NoAttributes = "1.1";
    private const string ObjectGuidAttribute = "objectGUID";
    private const int GuidByteLength = 16;

    public async Task<DirectoryAuthResult> AuthenticateAsync(string username, string password, CancellationToken cancellationToken)
    {
        // Bind có tên nhưng mật khẩu rỗng bị nhiều máy chủ coi là bind ẩn danh và báo thành công: chặn từ đây.
        if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
        {
            return Result(DirectoryAuthStatus.InvalidCredentials);
        }

        LdapOptions settings = options.Value;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));

        Task<DirectoryAuthResult> work = AuthenticateCoreAsync(settings, username, password, timeout.Token);

        try
        {
            // Novell KHÔNG tự dừng khi bị hủy lúc đang chờ máy chủ trả lời bind (đã thử: máy chủ nhận kết nối rồi im lặng, hoặc đóng ngay, thì bind treo vô hạn
            // dù token đã hủy). WaitAsync trả quyền điều khiển đúng hạn; phần dọn dẹp do kết nối tự lo (token hủy thì đóng kết nối, xem ConnectAsync).
            return await work.WaitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Thư mục LDAP không trả lời trong {Seconds} giây.", settings.TimeoutSeconds);
            _ = work.ContinueWith(static task => task.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);

            return Result(DirectoryAuthStatus.Unavailable);
        }
        catch (LdapException exception)
        {
            // Người gọi chủ động hủy cũng làm kết nối bị đóng và Novell báo lỗi: đó không phải lỗi của thư mục.
            cancellationToken.ThrowIfCancellationRequested();

            // Chỉ ghi mã kết quả: thông điệp của máy chủ có thể chứa DN hoặc tên người dùng. Lỗi kết nối và lỗi TLS cũng được Novell gói vào LdapException
            // (không bao giờ tự bỏ qua kiểm tra chứng chỉ máy chủ).
            logger.LogWarning("Thư mục LDAP báo lỗi, mã {ResultCode}.", exception.ResultCode);

            return Result(DirectoryAuthStatus.Unavailable);
        }
    }

    private async Task<DirectoryAuthResult> AuthenticateCoreAsync(LdapOptions settings, string username, string password, CancellationToken cancellationToken)
    {
        using DirectoryConnection lookup = await ConnectAsync(settings, cancellationToken);

        if (!string.IsNullOrWhiteSpace(settings.BindDn))
        {
            await lookup.Connection.BindAsync(settings.BindDn, settings.BindPassword, cancellationToken);
        }

        List<LdapEntry> matches = await FindUsersAsync(lookup.Connection, settings, username, cancellationToken);

        if (matches.Count == 0)
        {
            return Result(DirectoryAuthStatus.InvalidCredentials);
        }

        if (matches.Count > 1)
        {
            // Bộ lọc khớp nhiều người: chọn bừa một người rất nguy hiểm, nên coi là lỗi cấu hình.
            logger.LogError("Bộ lọc Ldap:UserFilter khớp nhiều hơn một người dùng. Hãy sửa bộ lọc hoặc dữ liệu thư mục.");

            return Result(DirectoryAuthStatus.Unavailable);
        }

        LdapEntry entry = matches[0];

        if (!await PasswordIsCorrectAsync(settings, entry.Dn, password, cancellationToken))
        {
            return Result(DirectoryAuthStatus.InvalidCredentials);
        }

        var user = new DirectoryUser
        {
            ExternalId = ReadExternalId(entry, settings.ExternalIdAttribute) ?? string.Empty,
            Email = ReadAttribute(entry, settings.EmailAttribute),
            DisplayName = ReadAttribute(entry, settings.DisplayNameAttribute),
            Role = await FindRoleAsync(lookup.Connection, settings, entry.Dn, cancellationToken)
        };

        return new DirectoryAuthResult { Status = DirectoryAuthStatus.Authenticated, User = user };
    }

    /// <summary>Một kết nối LDAP gắn với token hủy: token bị hủy (hết thời gian hoặc người gọi bỏ đi) thì đóng kết nối, để mọi thao tác đang chờ máy chủ bị ngắt thay vì treo.</summary>
    private sealed class DirectoryConnection(LdapConnection connection, CancellationTokenRegistration closeWhenCancelled) : IDisposable
    {
        public LdapConnection Connection { get; } = connection;

        public void Dispose()
        {
            closeWhenCancelled.Dispose();
            Connection.Dispose();
        }
    }

    private static async Task<DirectoryConnection> ConnectAsync(LdapOptions settings, CancellationToken cancellationToken)
    {
        var connectionOptions = new LdapConnectionOptions();

        if (settings.Security == LdapSecurity.Ssl)
        {
            connectionOptions.UseSsl();
        }

        var connection = new LdapConnection(connectionOptions) { ConnectionTimeout = settings.TimeoutSeconds * 1000 };
        var result = new DirectoryConnection(connection, cancellationToken.Register(connection.Dispose));

        try
        {
            await connection.ConnectAsync(settings.Host, settings.Port, cancellationToken);

            if (settings.Security == LdapSecurity.StartTls)
            {
                await connection.StartTlsAsync(cancellationToken);
            }

            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    private static async Task<List<LdapEntry>> FindUsersAsync(LdapConnection connection, LdapOptions settings, string username, CancellationToken cancellationToken)
    {
        string filter = settings.UserFilter.Replace("{0}", LdapFilter.Escape(username), StringComparison.Ordinal);
        string[] attributes = [settings.ExternalIdAttribute, settings.EmailAttribute, settings.DisplayNameAttribute];

        ILdapSearchResults results = await connection.SearchAsync(
            settings.UserSearchBase, LdapConnection.ScopeSub, filter, attributes, false, SearchConstraints(settings), cancellationToken);

        // Chỉ cần biết có không, một hay nhiều: đọc tối đa hai.
        var matches = new List<LdapEntry>(2);

        while (matches.Count < 2 && await results.HasMoreAsync(cancellationToken))
        {
            matches.Add(await results.NextAsync(cancellationToken));
        }

        return matches;
    }

    /// <summary>Đúng mật khẩu thì bind thành công. Sai mật khẩu máy chủ trả mã 49; mọi lỗi khác (mất kết nối...) để lan ra thành "không dùng được".</summary>
    private static async Task<bool> PasswordIsCorrectAsync(LdapOptions settings, string userDn, string password, CancellationToken cancellationToken)
    {
        using DirectoryConnection connection = await ConnectAsync(settings, cancellationToken);

        try
        {
            await connection.Connection.BindAsync(userDn, password, cancellationToken);

            return true;
        }
        catch (LdapException exception) when (exception.ResultCode is LdapException.InvalidCredentials or LdapException.NoSuchObject)
        {
            return false;
        }
    }

    /// <summary>Admin ưu tiên hơn Ban tổ chức. Với mỗi nhóm chỉ hỏi "người này có phải thành viên không", không tải cả danh sách thành viên.</summary>
    private static async Task<UserRole?> FindRoleAsync(LdapConnection connection, LdapOptions settings, string userDn, CancellationToken cancellationToken)
    {
        if (await IsMemberAsync(connection, settings, settings.AdminGroupDn, userDn, cancellationToken))
        {
            return UserRole.Admin;
        }

        return await IsMemberAsync(connection, settings, settings.OrganizerGroupDn, userDn, cancellationToken) ? UserRole.Organizer : null;
    }

    private static async Task<bool> IsMemberAsync(LdapConnection connection, LdapOptions settings, string groupDn, string userDn, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(groupDn))
        {
            return false;
        }

        string filter = $"({settings.GroupMemberAttribute}={LdapFilter.Escape(userDn)})";
        ILdapSearchResults results = await connection.SearchAsync(
            groupDn, LdapConnection.ScopeBase, filter, [NoAttributes], false, SearchConstraints(settings), cancellationToken);

        if (!await results.HasMoreAsync(cancellationToken))
        {
            return false;
        }

        // HasMore trả true cả khi máy chủ báo LỖI (ví dụ nhóm không tồn tại: OpenLDAP trả "no such object"); lỗi chỉ ném ra khi đọc mục tiếp theo.
        // Không đọc thì nhóm gõ sai DN sẽ bị hiểu là "ai cũng là thành viên", tức là cấp quyền nhầm. Đọc thì lỗi bay ra và đăng nhập báo "không dùng được".
        await results.NextAsync(cancellationToken);

        return true;
    }

    private static LdapSearchConstraints SearchConstraints(LdapOptions settings) => new() { TimeLimit = settings.TimeoutSeconds * 1000 };

    private static string? ReadAttribute(LdapEntry entry, string name)
    {
        string? value = entry.GetOrDefault(name, null!)?.StringValue;

        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>objectGUID của Active Directory là 16 byte nhị phân, đổi sang chuỗi GUID quen thuộc; thuộc tính khác (entryUUID) vốn đã là chuỗi.</summary>
    private static string? ReadExternalId(LdapEntry entry, string name)
    {
        if (name.Equals(ObjectGuidAttribute, StringComparison.OrdinalIgnoreCase))
        {
            byte[]? bytes = entry.GetOrDefault(name, null!)?.ByteValue;

            return bytes is { Length: GuidByteLength } ? new Guid(bytes).ToString() : null;
        }

        return ReadAttribute(entry, name);
    }

    private static DirectoryAuthResult Result(DirectoryAuthStatus status) => new() { Status = status };
}

/// <summary>
/// Xác thực Active Directory bằng System.DirectoryServices.AccountManagement, chỉ chạy trên Windows (máy trong miền). API này chặn luồng,
/// nên chạy trong Task.Run. Nó dùng tài khoản Windows đang chạy API để tra cứu, không cần BindDn hay BindPassword.
/// </summary>
[SupportedOSPlatform("windows")]
[ExcludeFromCodeCoverage(Justification = "Cần một máy trong miền Active Directory thật; không dựng được trong test tự động, kiểm tay trên máy thật.")]
public sealed class WindowsDomainDirectory(IOptions<LdapOptions> options, ILogger<WindowsDomainDirectory> logger) : ILdapDirectory
{
    public Task<DirectoryAuthResult> AuthenticateAsync(string username, string password, CancellationToken cancellationToken) =>
        Task.Run(() => Authenticate(username, password), cancellationToken);

    private DirectoryAuthResult Authenticate(string username, string password)
    {
        if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
        {
            return new DirectoryAuthResult { Status = DirectoryAuthStatus.InvalidCredentials };
        }

        LdapOptions settings = options.Value;

        try
        {
            using var context = new PrincipalContext(ContextType.Domain, settings.Host);

            if (!context.ValidateCredentials(username, password))
            {
                return new DirectoryAuthResult { Status = DirectoryAuthStatus.InvalidCredentials };
            }

            using UserPrincipal? principal = UserPrincipal.FindByIdentity(context, IdentityType.SamAccountName, username);

            if (principal is null)
            {
                return new DirectoryAuthResult { Status = DirectoryAuthStatus.InvalidCredentials };
            }

            UserRole? role = IsMember(context, principal, settings.AdminGroupDn)
                ? UserRole.Admin
                : IsMember(context, principal, settings.OrganizerGroupDn) ? UserRole.Organizer : null;

            var user = new DirectoryUser
            {
                ExternalId = principal.Guid?.ToString() ?? string.Empty,
                Email = principal.EmailAddress,
                DisplayName = principal.DisplayName ?? principal.Name,
                Role = role
            };

            return new DirectoryAuthResult { Status = DirectoryAuthStatus.Authenticated, User = user };
        }
        catch (Exception exception) when (exception is PrincipalException or COMException)
        {
            logger.LogWarning("Không dùng được miền Active Directory ({ExceptionType}).", exception.GetType().Name);

            return new DirectoryAuthResult { Status = DirectoryAuthStatus.Unavailable };
        }
    }

    private static bool IsMember(PrincipalContext context, UserPrincipal user, string groupDn)
    {
        if (string.IsNullOrWhiteSpace(groupDn))
        {
            return false;
        }

        using GroupPrincipal? group = GroupPrincipal.FindByIdentity(context, IdentityType.DistinguishedName, groupDn);

        return group is not null && user.IsMemberOf(group);
    }
}