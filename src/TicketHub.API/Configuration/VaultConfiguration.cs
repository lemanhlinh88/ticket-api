using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using VaultSharp;
using VaultSharp.Core;
using VaultSharp.V1.AuthMethods;
using VaultSharp.V1.AuthMethods.AppRole;
using VaultSharp.V1.AuthMethods.Token;

namespace TicketHub.API.Configuration;

/// <summary>Cách API chứng minh với Vault rằng nó được phép đọc secret.</summary>
public enum VaultAuthMethod
{
    /// <summary>Token (đưa trong mục Vault:Token). Tiện cho máy học với Vault chạy chế độ dev; môi trường thật không nên dùng token sống lâu.</summary>
    Token,

    /// <summary>AppRole: dịch vụ có RoleId (gần như công khai) và SecretId (bí mật, đặt bằng biến môi trường), đổi hai thứ này lấy token ngắn hạn.</summary>
    AppRole
}

/// <summary>
/// Mục "Vault" (B11): nơi API lấy các secret (chuỗi kết nối, khóa ký JWT...) thay vì để trong file cấu hình.
/// Tắt mặc định. Bật thì Vault là nguồn cấu hình đứng CUỐI (thắng cả file JSON, biến môi trường và tham số dòng lệnh) cho đúng các khóa trong <see cref="VaultSecretKeys"/>.
/// </summary>
public class VaultOptions : IValidatableObject
{
    public const string SectionName = "Vault";

    public bool Enabled { get; set; }

    /// <summary>Địa chỉ Vault, ví dụ https://vault.congty.vn:8200. Phải là https, trừ khi chạy ngay trên máy này (localhost).</summary>
    public string Address { get; set; } = string.Empty;

    public VaultAuthMethod AuthMethod { get; set; } = VaultAuthMethod.Token;

    /// <summary>Chỉ dùng với <see cref="VaultAuthMethod.Token"/>. KHÔNG đặt trong appsettings.json; ngoài Development phải đưa qua biến môi trường Vault__Token.</summary>
    public string Token { get; set; } = string.Empty;

    /// <summary>Chỉ dùng với <see cref="VaultAuthMethod.AppRole"/>.</summary>
    public string RoleId { get; set; } = string.Empty;

    /// <summary>Chỉ dùng với <see cref="VaultAuthMethod.AppRole"/>. Bí mật: đưa qua biến môi trường Vault__SecretId.</summary>
    public string SecretId { get; set; } = string.Empty;

    /// <summary>Nơi gắn kho KV (KV phiên bản 2) trong Vault. Chế độ dev của Vault gắn sẵn ở "secret".</summary>
    public string MountPoint { get; set; } = "secret";

    /// <summary>Đường dẫn của secret trong kho KV, ví dụ "tickethub". Các cặp khóa-giá trị trong secret này là các khóa cấu hình.</summary>
    public string Path { get; set; } = "tickethub";

    /// <summary>Tổng thời gian chờ Vault trả lời (cả đăng nhập lẫn đọc). Quá hạn thì API không khởi động.</summary>
    [Range(1, 60)]
    public int TimeoutSeconds { get; set; } = 5;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Enabled)
        {
            yield break;
        }

        if (!Uri.TryCreate(Address, UriKind.Absolute, out Uri? address) || (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps))
        {
            yield return new ValidationResult("Vault:Address phải là địa chỉ http hoặc https đầy đủ.", [nameof(Address)]);
        }
        else if (address.Scheme == Uri.UriSchemeHttp && !address.IsLoopback)
        {
            // Token và secret đi trên đường truyền: chỉ chấp nhận chữ rõ khi Vault ở ngay trên máy này.
            yield return new ValidationResult("Vault:Address phải dùng https, trừ khi Vault chạy trên chính máy này (localhost).", [nameof(Address)]);
        }

        if (string.IsNullOrWhiteSpace(MountPoint))
        {
            yield return new ValidationResult("Vault:MountPoint không được để trống.", [nameof(MountPoint)]);
        }

        if (string.IsNullOrWhiteSpace(Path))
        {
            yield return new ValidationResult("Vault:Path không được để trống.", [nameof(Path)]);
        }

        if (AuthMethod == VaultAuthMethod.Token && string.IsNullOrWhiteSpace(Token))
        {
            yield return new ValidationResult("Vault:AuthMethod = Token thì phải có Vault:Token (đặt bằng biến môi trường Vault__Token).", [nameof(Token)]);
        }

        if (AuthMethod == VaultAuthMethod.AppRole && (string.IsNullOrWhiteSpace(RoleId) || string.IsNullOrWhiteSpace(SecretId)))
        {
            yield return new ValidationResult("Vault:AuthMethod = AppRole thì phải có cả Vault:RoleId và Vault:SecretId (đặt SecretId bằng biến môi trường Vault__SecretId).", [nameof(RoleId), nameof(SecretId)]);
        }
    }
}

/// <summary>
/// Những khóa cấu hình mà Vault được phép cung cấp. Secret trong Vault có khóa nào ngoài danh sách này (gõ sai, hoặc ai đó cố ghi đè
/// một cấu hình không phải secret như Swagger:Enabled) thì API không khởi động, thay vì lặng lẽ bỏ qua hay lặng lẽ nhận.
/// </summary>
public static class VaultSecretKeys
{
    public static readonly IReadOnlyList<string> Allowed =
    [
        "ConnectionStrings:TicketHub",
        "Jwt:SigningKey",
        "Ldap:BindPassword",
        "ServiceAuth:ClientSecret",
        "XmlSigning:PrivateKeyPem"
    ];

    /// <summary>Vault cho phép dấu hai chấm trong tên khóa, nhưng biến môi trường thì dùng hai dấu gạch dưới; chấp nhận cả hai kiểu viết.</summary>
    public static string Normalize(string key) => key.Replace("__", ":", StringComparison.Ordinal);

    public static bool IsAllowed(string normalizedKey) => Allowed.Contains(normalizedKey, StringComparer.OrdinalIgnoreCase);
}

/// <summary>Đọc các cặp khóa-giá trị của một secret trong Vault. Tách thành interface để test provider không cần máy chủ Vault.</summary>
public interface IVaultSecretReader
{
    Task<IReadOnlyDictionary<string, string>> ReadAsync(CancellationToken cancellationToken);
}

/// <summary>Đọc secret bằng VaultSharp (KV phiên bản 2). Thông báo lỗi chỉ nêu mã HTTP và đường dẫn, không bao giờ có token hay giá trị secret.</summary>
public class VaultSharpSecretReader(VaultOptions options) : IVaultSecretReader
{
    public async Task<IReadOnlyDictionary<string, string>> ReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            IVaultClient client = CreateClient();

            // Task.WaitAsync: VaultSharp không nhận CancellationToken ở mọi bước, nên chờ có hạn ở ngoài để chắc chắn không treo lúc khởi động.
            var secret = await client.V1.Secrets.KeyValue.V2
                .ReadSecretAsync<Dictionary<string, object>>(options.Path, mountPoint: options.MountPoint)
                .WaitAsync(cancellationToken);

            return Flatten(secret.Data.Data);
        }
        catch (VaultApiException exception)
        {
            throw new InvalidOperationException(
                $"Vault từ chối hoặc không có secret '{options.MountPoint}/{options.Path}' (HTTP {exception.HttpStatusCode}). Kiểm tra token hoặc AppRole có quyền đọc và secret đã được tạo.");
        }
        catch (Exception exception) when (exception is TaskCanceledException or OperationCanceledException)
        {
            throw new InvalidOperationException($"Vault ở {options.Address} không trả lời trong {options.TimeoutSeconds} giây.");
        }
        catch (HttpRequestException)
        {
            throw new InvalidOperationException($"Không kết nối được Vault ở {options.Address}. Kiểm tra Vault đang chạy và địa chỉ đúng.");
        }
    }

    private IVaultClient CreateClient()
    {
        IAuthMethodInfo authMethod = options.AuthMethod == VaultAuthMethod.AppRole
            ? new AppRoleAuthMethodInfo(options.RoleId, options.SecretId)
            : new TokenAuthMethodInfo(options.Token);

        var settings = new VaultClientSettings(options.Address, authMethod)
        {
            VaultServiceTimeout = TimeSpan.FromSeconds(options.TimeoutSeconds)
        };

        return new VaultClient(settings);
    }

    private static Dictionary<string, string> Flatten(IDictionary<string, object> data)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach ((string key, object value) in data)
        {
            // Giá trị đến từ JSON nên là JsonElement; chuỗi lấy nguyên văn, số hay true/false lấy dạng chữ.
            string text = value is JsonElement { ValueKind: JsonValueKind.String } element ? element.GetString()! : value?.ToString() ?? string.Empty;
            values[key] = text;
        }

        return values;
    }
}

/// <summary>Nguồn cấu hình đọc từ Vault một lần lúc khởi động (không tự nạp lại: đổi secret thì phải khởi động lại API).</summary>
public class VaultConfigurationSource(IVaultSecretReader reader, TimeSpan timeout) : IConfigurationSource
{
    public IConfigurationProvider Build(IConfigurationBuilder builder) => new VaultConfigurationProvider(reader, timeout);
}

public class VaultConfigurationProvider(IVaultSecretReader reader, TimeSpan timeout) : ConfigurationProvider
{
    public override void Load()
    {
        // Nguồn cấu hình nạp đồng bộ và chạy trước khi có host, nên chờ đồng bộ ở đây (không có SynchronizationContext nên không bị kẹt).
        using var cancellation = new CancellationTokenSource(timeout);
        IReadOnlyDictionary<string, string> secrets = reader.ReadAsync(cancellation.Token).GetAwaiter().GetResult();

        // Chuẩn hóa tên khóa (Jwt__SigningKey thành Jwt:SigningKey) ở đúng một chỗ này, rồi mới kiểm tra.
        List<(string Key, string Value)> entries = secrets.Select(pair => (Key: VaultSecretKeys.Normalize(pair.Key), pair.Value)).ToList();

        string[] unknown = entries.Select(entry => entry.Key).Where(key => !VaultSecretKeys.IsAllowed(key)).Order(StringComparer.Ordinal).ToArray();

        if (unknown.Length > 0)
        {
            throw new InvalidOperationException(
                $"Secret trong Vault có khóa không được phép: {string.Join(", ", unknown)}. Khóa được phép: {string.Join(", ", VaultSecretKeys.Allowed)}.");
        }

        string[] duplicated = entries.GroupBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1).Select(group => group.Key).Order(StringComparer.Ordinal).ToArray();

        if (duplicated.Length > 0)
        {
            // Viết cùng một khóa theo hai kiểu (Jwt:SigningKey và Jwt__SigningKey): không biết nên lấy giá trị nào nên không đoán.
            throw new InvalidOperationException($"Secret trong Vault có khóa bị trùng sau khi chuẩn hóa: {string.Join(", ", duplicated)}.");
        }

        string[] empty = entries.Where(entry => string.IsNullOrWhiteSpace(entry.Value)).Select(entry => entry.Key).Order(StringComparer.Ordinal).ToArray();

        if (empty.Length > 0)
        {
            throw new InvalidOperationException($"Secret trong Vault có khóa rỗng: {string.Join(", ", empty)}.");
        }

        Data = new Dictionary<string, string?>(entries.Select(entry => KeyValuePair.Create(entry.Key, (string?)entry.Value)), StringComparer.OrdinalIgnoreCase);
    }
}

public static class VaultConfigurationExtensions
{
    /// <summary>
    /// Thêm Vault làm nguồn cấu hình nếu mục "Vault" của cấu hình hiện có bật nó. Gọi ngay sau CreateBuilder để mục Vault đọc được từ
    /// appsettings và biến môi trường. Vault bật mà không đọc được thì ném lỗi ngay (không lặng lẽ dùng secret trong file).
    /// </summary>
    public static IConfigurationBuilder AddVaultSecrets(this IConfigurationManager configuration, Func<VaultOptions, IVaultSecretReader>? readerFactory = null)
    {
        VaultOptions options = configuration.GetSection(VaultOptions.SectionName).Get<VaultOptions>() ?? new VaultOptions();

        if (!options.Enabled)
        {
            return configuration;
        }

        var errors = new List<ValidationResult>();

        if (!Validator.TryValidateObject(options, new ValidationContext(options), errors, validateAllProperties: true))
        {
            throw new InvalidOperationException($"Cấu hình Vault không hợp lệ: {string.Join(" ", errors.Select(error => error.ErrorMessage))}");
        }

        IVaultSecretReader reader = (readerFactory ?? (settings => new VaultSharpSecretReader(settings)))(options);

        return ((IConfigurationBuilder)configuration).Add(new VaultConfigurationSource(reader, TimeSpan.FromSeconds(options.TimeoutSeconds)));
    }
}