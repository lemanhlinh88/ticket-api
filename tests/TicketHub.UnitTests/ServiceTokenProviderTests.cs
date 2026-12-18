using System.Net;
using System.Text;
using Microsoft.Extensions.Options;
using Moq;
using TicketHub.Business.Auth;

namespace TicketHub.UnitTests;

/// <summary>Client lấy token dịch vụ (Duende.IdentityModel): cách gửi yêu cầu, giữ token trong bộ nhớ đến gần hết hạn, và xử lý lỗi. Máy chủ cấp token là giả.</summary>
public class ServiceTokenProviderTests
{
    private const string Authority = "http://auth.local";
    private const string ClientId = "dich-vu-bao-cao";
    private const string Secret = "secret bi mat+1";
    private const int LifetimeSeconds = 900;

    private readonly AdjustableTimeProvider _clock = new(new DateTimeOffset(2027, 3, 1, 8, 0, 0, TimeSpan.Zero));
    private int _issued;

    private HttpResponseMessage IssueToken(HttpRequestMessage _) => new(HttpStatusCode.OK)
    {
        Content = new StringContent($"{{\"access_token\":\"token-{++_issued}\",\"token_type\":\"Bearer\",\"expires_in\":{LifetimeSeconds}}}", Encoding.UTF8, "application/json")
    };

    private (ServiceTokenProvider Provider, StubHandler Handler) Build(Func<HttpRequestMessage, HttpResponseMessage>? respond = null, bool enabled = true)
    {
        var handler = new StubHandler(respond ?? IssueToken);
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(ServiceTokenProvider.HttpClientName)).Returns(() => new HttpClient(handler, disposeHandler: false));

        var options = new ServiceAuthOptions { Enabled = enabled, Authority = Authority, ClientId = ClientId, ClientSecret = Secret };

        return (new ServiceTokenProvider(factory.Object, Options.Create(options), _clock), handler);
    }

    [Fact]
    public async Task It_asks_the_token_endpoint_with_client_credentials_in_a_basic_header()
    {
        var (provider, handler) = Build();

        string token = await provider.GetAccessTokenAsync();

        var request = handler.Requests.Single();
        Assert.Equal(("token-1", HttpMethod.Post, "http://auth.local/connect/token"), (token, request.Method, request.RequestUri!.ToString()));
        Assert.Equal("grant_type=client_credentials", handler.Bodies.Single());
        Assert.Equal("Basic", request.Headers.Authorization!.Scheme);
    }

    [Fact]
    public async Task The_basic_header_carries_the_client_id_and_the_url_encoded_secret()
    {
        var (provider, handler) = Build();

        await provider.GetAccessTokenAsync();

        // RFC 6749 mục 2.3.1: cả hai phần được mã hóa dạng form (khoảng trắng thành "+", dấu cộng thành "%2B") rồi mới ghép bằng dấu ":".
        string decoded = Encoding.UTF8.GetString(Convert.FromBase64String(handler.Requests.Single().Headers.Authorization!.Parameter!));
        Assert.Equal("dich-vu-bao-cao:secret+bi+mat%2B1", decoded);
    }

    [Fact]
    public async Task The_secret_is_never_sent_in_the_request_body_or_url()
    {
        var (provider, handler) = Build();

        await provider.GetAccessTokenAsync();

        Assert.DoesNotContain("secret", handler.Bodies.Single()!);
        Assert.DoesNotContain("secret", handler.Requests.Single().RequestUri!.ToString());
    }

    [Fact]
    public async Task A_token_is_reused_while_it_is_still_valid()
    {
        var (provider, handler) = Build();

        string first = await provider.GetAccessTokenAsync();
        _clock.Advance(TimeSpan.FromSeconds(LifetimeSeconds - 31));
        string second = await provider.GetAccessTokenAsync();

        Assert.Equal((first, 1), (second, handler.Requests.Count));
    }

    [Fact]
    public async Task A_new_token_is_requested_shortly_before_the_old_one_expires()
    {
        var (provider, handler) = Build();

        await provider.GetAccessTokenAsync();
        _clock.Advance(TimeSpan.FromSeconds(LifetimeSeconds - 30));
        string refreshed = await provider.GetAccessTokenAsync();

        Assert.Equal(("token-2", 2), (refreshed, handler.Requests.Count));
    }

    [Fact]
    public async Task Concurrent_callers_share_a_single_request()
    {
        var (provider, handler) = Build();

        string[] tokens = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => provider.GetAccessTokenAsync()));

        Assert.Single(handler.Requests);
        Assert.All(tokens, token => Assert.Equal("token-1", token));
    }

    [Fact]
    public async Task An_error_from_the_server_becomes_an_exception_that_names_the_error_but_not_the_secret()
    {
        var (provider, _) = Build(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized)
        {
            Content = new StringContent("{\"error\":\"invalid_client\"}", Encoding.UTF8, "application/json")
        });

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => provider.GetAccessTokenAsync());

        Assert.Contains("invalid_client", failure.Message);
        Assert.DoesNotContain("secret", failure.Message);
    }

    [Fact]
    public async Task A_failure_is_not_cached_so_the_next_call_tries_again()
    {
        int calls = 0;
        var (provider, handler) = Build(request => ++calls == 1
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : IssueToken(request));

        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.GetAccessTokenAsync());
        string token = await provider.GetAccessTokenAsync();

        Assert.Equal(("token-1", 2), (token, handler.Requests.Count));
    }

    [Fact]
    public async Task An_unreachable_server_becomes_an_exception_too()
    {
        var (provider, _) = Build(_ => throw new HttpRequestException("khong ket noi duoc"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.GetAccessTokenAsync());
    }

    [Fact]
    public async Task A_success_response_without_a_token_is_an_error()
    {
        var (provider, _) = Build(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", Encoding.UTF8, "application/json") });

        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.GetAccessTokenAsync());
    }

    [Fact]
    public async Task When_service_auth_is_off_it_refuses_without_calling_anything()
    {
        var (provider, handler) = Build(enabled: false);

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => provider.GetAccessTokenAsync());

        Assert.Contains("ServiceAuth", failure.Message);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task A_cancelled_caller_does_not_start_a_request()
    {
        var (provider, handler) = Build();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.GetAccessTokenAsync(cancelled.Token));

        Assert.Empty(handler.Requests);
    }
}