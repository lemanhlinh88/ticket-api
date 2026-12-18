using System.ComponentModel.DataAnnotations;
using System.Net.Http.Json;
using JetBrains.Annotations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TicketHub.Business.Events.Models;

namespace TicketHub.Business.Notifications;

/// <summary>
/// Báo cho hệ thống bên ngoài biết một sự kiện nghiệp vụ vừa xảy ra (tạo, sửa, xóa).
/// Làm theo kiểu "cố gắng hết sức": không làm gì nếu tính năng đang tắt, và không bao giờ ném lỗi ra ngoài
/// (lỗi mạng chỉ được ghi log) nên việc báo hỏng không làm hỏng thao tác nghiệp vụ đã thành công.
/// </summary>
public interface IEventNotifier
{
    /// <summary>Một sự kiện vừa được tạo.</summary>
    Task EventCreatedAsync(EventDto createdEvent, CancellationToken cancellationToken);

    /// <summary>Một sự kiện vừa được sửa. <paramref name="updatedEvent"/> là dữ liệu sau khi sửa, gồm cả danh sách hạng vé mới.</summary>
    Task EventUpdatedAsync(EventDto updatedEvent, CancellationToken cancellationToken);

    /// <summary>Một sự kiện vừa bị xóa. Sự kiện không còn nữa nên chỉ có Id.</summary>
    Task EventDeletedAsync(Guid eventId, CancellationToken cancellationToken);
}

/// <summary>
/// Cấu hình webhook (mục "Webhook" trong appsettings): mỗi khi tạo, sửa hoặc xóa sự kiện, API gửi một yêu cầu POST tới <see cref="Url"/>.
/// Mặc định tắt. Địa chỉ webhook có thể chứa mã bí mật nên chỉ đặt qua biến môi trường (Webhook__Url), không ghi vào file đã commit.
/// </summary>
[UsedImplicitly(ImplicitUseKindFlags.Assign)]
public class WebhookOptions : IValidatableObject
{
    public const string SectionName = "Webhook";

    /// <summary>Định danh gửi trong tiêu đề User-Agent để bên nhận biết yêu cầu đến từ đâu.</summary>
    public const string UserAgent = "TicketHub-Webhook/1.0";

    public bool Enabled { get; set; }

    /// <summary>Địa chỉ nhận webhook (http hoặc https). Bắt buộc khi <see cref="Enabled"/> là true.</summary>
    public string? Url { get; set; }

    /// <summary>Thời gian tối đa (giây) chờ bên nhận trả lời. Quá thời gian thì bỏ qua và ghi log.</summary>
    [Range(1, 60)]
    public int TimeoutSeconds { get; set; } = 5;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Enabled)
        {
            yield break;
        }

        bool validUrl = Uri.TryCreate(Url, UriKind.Absolute, out Uri? uri) && uri.Scheme is "http" or "https";

        if (!validUrl)
        {
            yield return new ValidationResult("Webhook đang bật nên phải có địa chỉ http hoặc https hợp lệ ở Webhook:Url.", [nameof(Url)]);
        }
    }
}

/// <summary>
/// Gửi webhook bằng HttpClient do IHttpClientFactory cấp (đăng ký trong AddTicketHubBusiness): factory dùng lại kết nối, đổi DNS định kỳ
/// và cấu hình timeout, User-Agent ở một chỗ. Lỗi mạng, quá thời gian hay mã trả về khác 2xx chỉ được ghi log.
/// </summary>
public class WebhookEventNotifier(HttpClient httpClient, IOptions<WebhookOptions> options, ILogger<WebhookEventNotifier> logger) : IEventNotifier
{
    public const string EventCreatedName = "event.created";
    public const string EventUpdatedName = "event.updated";
    public const string EventDeletedName = "event.deleted";

    public Task EventCreatedAsync(EventDto createdEvent, CancellationToken cancellationToken) =>
        SendAsync(EventCreatedName, createdEvent.Id, createdEvent, cancellationToken);

    public Task EventUpdatedAsync(EventDto updatedEvent, CancellationToken cancellationToken) =>
        SendAsync(EventUpdatedName, updatedEvent.Id, updatedEvent, cancellationToken);

    public Task EventDeletedAsync(Guid eventId, CancellationToken cancellationToken) =>
        SendAsync(EventDeletedName, eventId, new DeletedEventData(eventId), cancellationToken);

    private async Task SendAsync<TData>(string eventName, Guid eventId, TData data, CancellationToken cancellationToken)
    {
        WebhookOptions settings = options.Value;

        if (!settings.Enabled)
        {
            return;
        }

        var payload = new WebhookPayload<TData>(eventName, DateTime.UtcNow, data);

        try
        {
            using HttpResponseMessage response = await httpClient.PostAsJsonAsync(settings.Url, payload, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                // Chỉ log mã trả về, tên sự kiện và Id, không log địa chỉ vì nó có thể chứa mã bí mật.
                logger.LogWarning("Webhook trả về {StatusCode} khi báo {EventName} cho sự kiện {EventId}.", (int)response.StatusCode, eventName, eventId);
            }
        }
        catch (Exception exception) when (IsDeliveryFailure(exception, cancellationToken))
        {
            logger.LogWarning(exception, "Không gửi được webhook {EventName} cho sự kiện {EventId}.", eventName, eventId);
        }
    }

    /// <summary>Lỗi mạng hoặc hết thời gian chờ thì bỏ qua; còn người dùng chủ động hủy request thì phải để lỗi đi tiếp.</summary>
    private static bool IsDeliveryFailure(Exception exception, CancellationToken cancellationToken) =>
        exception is HttpRequestException || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested);

    /// <summary>Thân của yêu cầu webhook: tên sự kiện nghiệp vụ, thời điểm (UTC) và dữ liệu đi kèm (khác nhau theo từng loại).</summary>
    private sealed record WebhookPayload<TData>(string Event, DateTime OccurredAt, TData Data);

    /// <summary>Dữ liệu của webhook xóa: sự kiện đã mất nên chỉ còn Id để bên nhận biết cần xóa cái nào.</summary>
    private sealed record DeletedEventData(Guid Id);
}