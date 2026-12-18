using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TicketHub.Business;
using TicketHub.Business.Events.Models;
using TicketHub.Business.Notifications;

namespace TicketHub.UnitTests;

/// <summary>
/// Client webhook: kiểm tra yêu cầu gửi đi và việc nuốt lỗi mạng. Dùng HttpMessageHandler giả nên không có yêu cầu mạng thật;
/// nhóm test cuối đi qua IHttpClientFactory thật để xem cấu hình timeout và User-Agent có được áp dụng không.
/// </summary>
public class WebhookEventNotifierTests
{
    private const string WebhookUrl = "https://hooks.example.test/tickethub?token=bi-mat";

    private sealed record SentRequest(HttpMethod Method, Uri? Uri, string? ContentType, string? UserAgent, string Body);

    /// <summary>Handler giả: ghi lại mọi yêu cầu rồi trả lời bằng hàm do test đưa vào.</summary>
    private sealed class FakeHandler(Func<CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public List<SentRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new SentRequest(request.Method, request.RequestUri, request.Content?.Headers.ContentType?.MediaType, request.Headers.UserAgent.ToString(), body));
            return await respond(cancellationToken);
        }
    }

    private static FakeHandler Responding(HttpStatusCode status) => new(_ => Task.FromResult(new HttpResponseMessage(status)));

    private static FakeHandler Failing(Exception exception) => new(_ => throw exception);

    private static FakeHandler Hanging() => new(async cancellationToken =>
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);
        return new HttpResponseMessage(HttpStatusCode.OK);
    });

    private static EventDto SampleEvent() => new()
    {
        Id = Guid.NewGuid(),
        Name = "Đêm nhạc",
        StartsAt = new DateTime(2027, 1, 15, 19, 30, 0),
        Venue = "Nhà hát Lớn",
        Price = 500_000,
        TicketTypes = [new TicketTypeDto { Id = Guid.NewGuid(), Name = "Phổ thông", Price = 500_000, Quantity = 100 }]
    };

    private readonly ListLogger<WebhookEventNotifier> _logger = new();

    private WebhookEventNotifier NewNotifier(HttpMessageHandler handler, bool enabled = true, string? url = WebhookUrl) =>
        new(new HttpClient(handler), Options.Create(new WebhookOptions { Enabled = enabled, Url = url }), _logger);

    // ---- Yêu cầu gửi đi ----

    [Fact]
    public async Task Disabled_webhook_sends_nothing()
    {
        var handler = Responding(HttpStatusCode.OK);

        await NewNotifier(handler, enabled: false).EventCreatedAsync(SampleEvent(), CancellationToken.None);

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Enabled_webhook_posts_json_to_the_configured_url()
    {
        var handler = Responding(HttpStatusCode.OK);

        await NewNotifier(handler).EventCreatedAsync(SampleEvent(), CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(WebhookUrl, request.Uri?.ToString());
        Assert.Equal("application/json", request.ContentType);
    }

    [Fact]
    public async Task Payload_names_the_event_and_carries_the_event_data()
    {
        var handler = Responding(HttpStatusCode.OK);
        var created = SampleEvent();

        await NewNotifier(handler).EventCreatedAsync(created, CancellationToken.None);

        using var body = JsonDocument.Parse(Assert.Single(handler.Requests).Body);
        Assert.Equal("event.created", body.RootElement.GetProperty("event").GetString());
        Assert.Equal(created.Id, body.RootElement.GetProperty("data").GetProperty("id").GetGuid());
        Assert.Equal("Đêm nhạc", body.RootElement.GetProperty("data").GetProperty("name").GetString());
        Assert.Equal("Phổ thông", body.RootElement.GetProperty("data").GetProperty("ticketTypes")[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task Payload_carries_the_time_of_the_event_in_utc()
    {
        var handler = Responding(HttpStatusCode.OK);

        await NewNotifier(handler).EventCreatedAsync(SampleEvent(), CancellationToken.None);

        using var body = JsonDocument.Parse(Assert.Single(handler.Requests).Body);
        var occurredAt = body.RootElement.GetProperty("occurredAt").GetDateTime();
        Assert.InRange(occurredAt, DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(1));
    }

    // ---- Sửa và xóa ----

    [Fact]
    public async Task Updated_event_is_posted_as_event_updated_with_the_data_after_the_change()
    {
        var handler = Responding(HttpStatusCode.OK);
        var updated = SampleEvent();

        await NewNotifier(handler).EventUpdatedAsync(updated, CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal((HttpMethod.Post, WebhookUrl), (request.Method, request.Uri?.ToString()));
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal("event.updated", body.RootElement.GetProperty("event").GetString());
        Assert.Equal(updated.Id, body.RootElement.GetProperty("data").GetProperty("id").GetGuid());
        Assert.Equal("Phổ thông", body.RootElement.GetProperty("data").GetProperty("ticketTypes")[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task Deleted_event_is_posted_as_event_deleted_carrying_only_the_id()
    {
        var handler = Responding(HttpStatusCode.OK);
        var id = Guid.NewGuid();

        await NewNotifier(handler).EventDeletedAsync(id, CancellationToken.None);

        using var body = JsonDocument.Parse(Assert.Single(handler.Requests).Body);
        Assert.Equal("event.deleted", body.RootElement.GetProperty("event").GetString());
        var data = body.RootElement.GetProperty("data");
        Assert.Equal(id, data.GetProperty("id").GetGuid());
        Assert.Single(data.EnumerateObject());
    }

    [Fact]
    public async Task Disabled_webhook_sends_nothing_for_updates_and_deletes_either()
    {
        var handler = Responding(HttpStatusCode.OK);
        var notifier = NewNotifier(handler, enabled: false);

        await notifier.EventUpdatedAsync(SampleEvent(), CancellationToken.None);
        await notifier.EventDeletedAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Failed_delivery_of_an_update_or_a_delete_is_logged_with_the_event_name_and_never_throws()
    {
        var id = Guid.NewGuid();
        var notifier = NewNotifier(Failing(new HttpRequestException("Không kết nối được")));

        await notifier.EventUpdatedAsync(SampleEvent(), CancellationToken.None);
        await notifier.EventDeletedAsync(id, CancellationToken.None);

        Assert.Equal(2, _logger.Entries.Count);
        Assert.Contains("event.updated", _logger.Entries[0].Message);
        Assert.Contains("event.deleted", _logger.Entries[1].Message);
        Assert.Contains(id.ToString(), _logger.Entries[1].Message);
    }

    [Fact]
    public async Task Non_success_status_for_a_delete_is_logged_as_warning_with_the_code()
    {
        var id = Guid.NewGuid();

        await NewNotifier(Responding(HttpStatusCode.BadGateway)).EventDeletedAsync(id, CancellationToken.None);

        var warning = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Contains("502", warning.Message);
        Assert.Contains("event.deleted", warning.Message);
        Assert.DoesNotContain("bi-mat", warning.Message);
    }

    [Fact]
    public async Task Cancelling_the_request_is_not_swallowed_for_updates_and_deletes_either()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var notifier = NewNotifier(Hanging());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => notifier.EventUpdatedAsync(SampleEvent(), cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => notifier.EventDeletedAsync(Guid.NewGuid(), cancelled.Token));
    }

    // ---- Lỗi chỉ được ghi log ----

    [Fact]
    public async Task Successful_delivery_logs_nothing()
    {
        await NewNotifier(Responding(HttpStatusCode.NoContent)).EventCreatedAsync(SampleEvent(), CancellationToken.None);

        Assert.Empty(_logger.Entries);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public async Task Non_success_status_is_logged_as_warning_with_the_code_and_never_throws(HttpStatusCode status)
    {
        var created = SampleEvent();

        await NewNotifier(Responding(status)).EventCreatedAsync(created, CancellationToken.None);

        var warning = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Contains(((int)status).ToString(), warning.Message);
        Assert.Contains(created.Id.ToString(), warning.Message);
    }

    [Fact]
    public async Task Log_never_contains_the_webhook_url_because_it_may_hold_a_secret()
    {
        await NewNotifier(Responding(HttpStatusCode.BadGateway)).EventCreatedAsync(SampleEvent(), CancellationToken.None);
        await NewNotifier(Failing(new HttpRequestException("Không kết nối được"))).EventCreatedAsync(SampleEvent(), CancellationToken.None);

        Assert.All(_logger.Entries, entry => Assert.DoesNotContain("bi-mat", entry.Message));
    }

    [Fact]
    public async Task Network_failure_is_logged_as_warning_with_the_exception_and_never_throws()
    {
        var failure = new HttpRequestException("Không kết nối được");

        await NewNotifier(Failing(failure)).EventCreatedAsync(SampleEvent(), CancellationToken.None);

        var warning = Assert.Single(_logger.Entries);
        Assert.Equal((LogLevel.Warning, failure), (warning.Level, warning.Exception));
    }

    [Fact]
    public async Task Cancelling_the_request_is_not_swallowed()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            NewNotifier(Hanging()).EventCreatedAsync(SampleEvent(), cancelled.Token));
    }

    // ---- Đi qua IHttpClientFactory thật ----

    private static ServiceProvider BuildProvider(FakeHandler handler, int timeoutSeconds = 5)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTicketHubBusiness(TestConfiguration.Create(
            ("Webhook:Enabled", "true"),
            ("Webhook:Url", WebhookUrl),
            ("Webhook:TimeoutSeconds", timeoutSeconds.ToString())));

        // Thay handler mạng thật bằng handler giả, giữ nguyên mọi cấu hình còn lại của client.
        services.AddHttpClient<IEventNotifier, WebhookEventNotifier>().ConfigurePrimaryHttpMessageHandler(() => handler);
        return services.BuildServiceProvider();
    }

    [Fact]
    public void The_notifier_is_resolved_as_a_typed_client_and_the_factory_is_registered()
    {
        using var provider = BuildProvider(Responding(HttpStatusCode.OK));

        Assert.IsType<WebhookEventNotifier>(provider.GetRequiredService<IEventNotifier>());
        Assert.NotNull(provider.GetRequiredService<IHttpClientFactory>());
    }

    [Fact]
    public async Task Client_from_the_factory_sends_the_configured_user_agent()
    {
        var handler = Responding(HttpStatusCode.OK);
        using var provider = BuildProvider(handler);

        await provider.GetRequiredService<IEventNotifier>().EventCreatedAsync(SampleEvent(), CancellationToken.None);

        Assert.Equal(WebhookOptions.UserAgent, Assert.Single(handler.Requests).UserAgent);
    }

    [Fact]
    public async Task Client_from_the_factory_gives_up_after_the_configured_timeout_without_throwing()
    {
        using var provider = BuildProvider(Hanging(), timeoutSeconds: 1);
        var started = DateTime.UtcNow;

        await provider.GetRequiredService<IEventNotifier>().EventCreatedAsync(SampleEvent(), CancellationToken.None);

        Assert.InRange(DateTime.UtcNow - started, TimeSpan.FromMilliseconds(800), TimeSpan.FromSeconds(10));
    }
}