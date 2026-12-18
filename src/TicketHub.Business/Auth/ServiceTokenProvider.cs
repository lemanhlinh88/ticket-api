using System.Text.Json;
using Duende.IdentityModel.Client;
using Microsoft.Extensions.Options;

namespace TicketHub.Business.Auth;

/// <summary>Lấy access token để gọi một dịch vụ khác. Token được giữ lại và dùng lại cho đến gần hết hạn.</summary>
public interface IServiceTokenProvider
{
    Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Phía client của client credentials: dùng <c>RequestClientCredentialsTokenAsync</c> của Duende.IdentityModel để xin token
/// (gửi client_id và client_secret trong tiêu đề Basic), rồi giữ trong bộ nhớ cho đến lúc sắp hết hạn để không xin lại ở mỗi lần gọi.
/// </summary>
public sealed class ServiceTokenProvider(IHttpClientFactory httpClientFactory, IOptions<ServiceAuthOptions> options, TimeProvider timeProvider)
    : IServiceTokenProvider, IDisposable
{
    public const string HttpClientName = "service-token";

    /// <summary>Xin token mới sớm hơn hạn thật chừng này, để token không hết hạn giữa đường đến dịch vụ kia (lệch đồng hồ, độ trễ mạng).</summary>
    private static readonly TimeSpan RefreshMargin = TimeSpan.FromSeconds(30);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _cachedToken;
    private DateTimeOffset _cachedUntil;

    public async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        // Singleton dùng chung cho nhiều request: chỉ một request đi xin token, các request còn lại chờ rồi dùng luôn kết quả.
        await _gate.WaitAsync(cancellationToken);

        try
        {
            if (_cachedToken is not null && timeProvider.GetUtcNow() < _cachedUntil)
            {
                return _cachedToken;
            }

            return await RequestNewTokenAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<string> RequestNewTokenAsync(CancellationToken cancellationToken)
    {
        ServiceAuthOptions settings = options.Value;

        if (!settings.Enabled)
        {
            throw new InvalidOperationException("ServiceAuth chưa được bật: đặt ServiceAuth:Enabled, Authority, ClientId và ClientSecret.");
        }

        using HttpClient client = httpClientFactory.CreateClient(HttpClientName);

        TokenResponse response = await client.RequestClientCredentialsTokenAsync(
            new ClientCredentialsTokenRequest
            {
                Address = settings.GetTokenEndpoint().ToString(),
                ClientId = settings.ClientId,
                ClientSecret = settings.ClientSecret,
                ClientCredentialStyle = ClientCredentialStyle.AuthorizationHeader
            },
            cancellationToken);

        if (response.IsError || string.IsNullOrEmpty(response.AccessToken))
        {
            // Chỉ nêu mã lỗi, không đưa client secret hay nội dung phản hồi vào thông báo.
            throw new InvalidOperationException($"Không lấy được token dịch vụ: {DescribeError(response)}.");
        }

        _cachedToken = response.AccessToken;
        _cachedUntil = timeProvider.GetUtcNow().AddSeconds(response.ExpiresIn) - RefreshMargin;

        return _cachedToken;
    }

    /// <summary>
    /// Với mã 401 Duende chỉ trả lý do HTTP ("Unauthorized"); mã lỗi OAuth thật (invalid_client...) nằm trong JSON của thân phản hồi nên đọc từ đó.
    /// </summary>
    private static string DescribeError(TokenResponse response)
    {
        if (response.Json is { ValueKind: JsonValueKind.Object } json
            && json.TryGetProperty("error", out JsonElement error)
            && error.ValueKind == JsonValueKind.String)
        {
            return error.GetString()!;
        }

        return response.Error ?? "phản hồi không có access_token";
    }

    public void Dispose() => _gate.Dispose();
}