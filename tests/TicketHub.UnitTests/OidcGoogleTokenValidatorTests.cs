using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using TicketHub.Business.Auth;

namespace TicketHub.UnitTests;

/// <summary>
/// Kiểm tra id_token theo OIDC: mỗi test "bị từ chối" là một cách giả mạo hoặc dùng sai mà API phải chặn.
/// Dùng khóa RSA thật nên chữ ký được kiểm tra thật, chỉ có phần tải tài liệu discovery từ mạng là giả.
/// </summary>
public sealed class OidcGoogleTokenValidatorTests : IDisposable
{
    private readonly FakeGoogle _google = new();

    public void Dispose() => _google.Dispose();

    private static OidcGoogleTokenValidator NewValidator(IConfigurationManager<OpenIdConnectConfiguration> manager) =>
        new(manager, Options.Create(new GoogleOptions { Enabled = true, ClientId = FakeGoogle.ClientId }), NullLogger<OidcGoogleTokenValidator>.Instance);

    private OidcGoogleTokenValidator NewValidator() => NewValidator(_google.Manager());

    private Task<ExternalIdentity?> ValidateAsync(string token, string? nonce = null) => NewValidator().ValidateAsync(token, nonce);

    // ---- Token hợp lệ ----

    [Fact]
    public async Task A_valid_token_gives_the_subject_email_and_name()
    {
        var identity = await ValidateAsync(_google.IdToken());

        Assert.Equal(("108234567890", "nguoi.dung@example.com", true, "Người Dùng"), (identity!.Subject, identity.Email, identity.EmailVerified, identity.Name));
    }

    [Fact]
    public async Task The_short_form_of_the_google_issuer_is_accepted_too()
    {
        // Google dùng cả "https://accounts.google.com" và "accounts.google.com" làm iss.
        Assert.NotNull(await ValidateAsync(_google.IdToken(issuer: "accounts.google.com")));
    }

    [Fact]
    public async Task A_token_without_a_name_still_validates_with_no_name()
    {
        var identity = await ValidateAsync(_google.IdToken(name: null));

        Assert.Null(identity!.Name);
    }

    // ---- Token bị từ chối ----

    [Fact]
    public async Task A_token_issued_for_another_application_is_rejected()
    {
        // Nếu không kiểm tra aud, token Google cấp cho một ứng dụng khác của kẻ gian cũng đăng nhập được vào đây.
        Assert.Null(await ValidateAsync(_google.IdToken(audience: "ung-dung-khac.apps.googleusercontent.com")));
    }

    [Fact]
    public async Task A_token_from_another_issuer_is_rejected()
    {
        Assert.Null(await ValidateAsync(_google.IdToken(issuer: "https://ke-gian.example.com")));
    }

    [Fact]
    public async Task An_expired_token_is_rejected()
    {
        Assert.Null(await ValidateAsync(_google.IdToken(startedAgo: TimeSpan.FromHours(3), validFor: TimeSpan.FromHours(1))));
    }

    [Fact]
    public async Task A_token_that_is_not_valid_yet_is_rejected()
    {
        Assert.Null(await ValidateAsync(_google.IdToken(startedAgo: TimeSpan.FromHours(-1), validFor: TimeSpan.FromHours(2))));
    }

    [Fact]
    public async Task A_token_signed_with_another_key_is_rejected_even_with_the_right_key_id()
    {
        using var attacker = new FakeGoogle(_google.KeyId);

        Assert.Null(await ValidateAsync(_google.IdToken(credentials: attacker.SigningCredentials)));
    }

    [Fact]
    public async Task An_unsigned_token_is_rejected()
    {
        Assert.Null(await ValidateAsync(_google.IdToken(unsigned: true)));
    }

    [Fact]
    public async Task A_token_signed_with_HMAC_using_the_public_key_as_the_secret_is_rejected()
    {
        // Tấn công đổi thuật toán: khóa công khai ai cũng tải được, nếu chấp nhận HS256 thì kẻ gian ký giả bằng chính nó.
        var credentials = new SigningCredentials(new SymmetricSecurityKey(_google.PublicKeyBytes), SecurityAlgorithms.HmacSha256);

        Assert.Null(await ValidateAsync(_google.IdToken(credentials: credentials)));
    }

    [Fact]
    public async Task A_token_signed_with_a_different_rsa_algorithm_is_rejected()
    {
        var credentials = new SigningCredentials(_google.SigningCredentials.Key, SecurityAlgorithms.RsaSha512);

        Assert.Null(await ValidateAsync(_google.IdToken(credentials: credentials)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("khong-phai-token")]
    [InlineData("a.b.c")]
    public async Task Garbage_is_rejected_instead_of_throwing(string token)
    {
        Assert.Null(await ValidateAsync(token));
    }

    [Fact]
    public async Task A_token_with_a_tampered_payload_is_rejected()
    {
        string[] parts = _google.IdToken().Split('.');
        string payload = System.Text.Encoding.UTF8.GetString(Base64UrlEncoder.DecodeBytes(parts[1])).Replace("nguoi.dung@example.com", "nan.nhan@example.com");

        Assert.Null(await ValidateAsync($"{parts[0]}.{Base64UrlEncoder.Encode(payload)}.{parts[2]}"));
    }

    [Theory]
    [InlineData(null, "a@b.vn")]
    [InlineData("1001", null)]
    public async Task A_token_without_a_subject_or_an_email_is_rejected(string? subject, string? email)
    {
        Assert.Null(await ValidateAsync(_google.IdToken(subject: subject, email: email)));
    }

    // ---- nonce ----

    [Fact]
    public async Task The_nonce_must_match_when_the_client_sends_one()
    {
        Assert.NotNull(await ValidateAsync(_google.IdToken(nonce: "abc123"), nonce: "abc123"));
        Assert.Null(await ValidateAsync(_google.IdToken(nonce: "abc123"), nonce: "khac"));
    }

    [Fact]
    public async Task A_token_with_no_nonce_is_rejected_when_the_client_expects_one()
    {
        Assert.Null(await ValidateAsync(_google.IdToken(), nonce: "abc123"));
    }

    [Fact]
    public async Task The_nonce_is_not_checked_when_the_client_sends_none()
    {
        Assert.NotNull(await ValidateAsync(_google.IdToken(nonce: "bat-ky")));
    }

    // ---- email_verified ----

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData("true", true)]
    [InlineData("True", true)]
    [InlineData("false", false)]
    [InlineData("yes", false)]
    [InlineData(1, false)]
    public async Task Only_a_real_true_counts_as_a_verified_email(object value, bool expected)
    {
        var identity = await ValidateAsync(_google.IdToken(emailVerified: value));

        Assert.Equal(expected, identity!.EmailVerified);
    }

    [Fact]
    public async Task A_missing_email_verified_claim_means_not_verified()
    {
        var identity = await ValidateAsync(_google.IdToken(edit: claims => claims.Remove("email_verified")));

        Assert.False(identity!.EmailVerified);
    }

    // ---- Xoay khóa ----

    [Fact]
    public async Task A_token_signed_with_a_new_key_is_accepted_after_one_refresh()
    {
        using var rotated = new FakeGoogle("key-2");
        var manager = new RollingConfigurationManager(_google.Configuration(), rotated.Configuration());

        var identity = await NewValidator(manager).ValidateAsync(rotated.IdToken(), nonce: null);

        Assert.NotNull(identity);
        Assert.Equal(1, manager.RefreshRequests);
    }

    [Fact]
    public async Task An_unknown_key_is_refreshed_once_and_then_rejected_without_looping()
    {
        using var stranger = new FakeGoogle("key-ma");
        var manager = new RollingConfigurationManager(_google.Configuration(), _google.Configuration());

        var identity = await NewValidator(manager).ValidateAsync(stranger.IdToken(), nonce: null);

        Assert.Null(identity);
        Assert.Equal(1, manager.RefreshRequests);
    }

    [Fact]
    public async Task A_bad_signature_with_a_known_key_id_does_not_trigger_a_refresh()
    {
        // Kẻ gian gửi token rác liên tục không được làm máy chủ gọi sang Google liên tục.
        using var attacker = new FakeGoogle(_google.KeyId);
        var manager = new RollingConfigurationManager(_google.Configuration(), _google.Configuration());

        await NewValidator(manager).ValidateAsync(_google.IdToken(credentials: attacker.SigningCredentials), nonce: null);

        Assert.Equal(0, manager.RefreshRequests);
    }

    // ---- Tải tài liệu discovery ----

    [Fact]
    public async Task The_document_retriever_refuses_plain_http()
    {
        var retriever = new HttpsDocumentRetriever(new Moq.Mock<IHttpClientFactory>().Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() => retriever.GetDocumentAsync("http://accounts.google.com/.well-known/openid-configuration", CancellationToken.None));
    }

    [Fact]
    public async Task The_document_retriever_refuses_an_address_that_is_not_a_url()
    {
        var retriever = new HttpsDocumentRetriever(new Moq.Mock<IHttpClientFactory>().Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() => retriever.GetDocumentAsync("khong-phai-dia-chi", CancellationToken.None));
    }

    [Fact]
    public async Task The_document_retriever_downloads_over_https_through_the_client_factory()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("{\"issuer\":\"x\"}") });
        var factory = new Moq.Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(HttpsDocumentRetriever.HttpClientName)).Returns(new HttpClient(handler));

        string document = await new HttpsDocumentRetriever(factory.Object).GetDocumentAsync("https://accounts.google.com/.well-known/openid-configuration", CancellationToken.None);

        Assert.Equal("{\"issuer\":\"x\"}", document);
        Assert.Equal("https://accounts.google.com/.well-known/openid-configuration", handler.Requests.Single().RequestUri!.ToString());
    }
}

/// <summary>HttpMessageHandler giả: ghi lại request và trả về phản hồi do test quy định.</summary>
internal sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<HttpRequestMessage> Requests { get; } = [];

    /// <summary>Nội dung của từng request, đọc ngay lúc gửi (nội dung bị giải phóng sau khi request xong nên không đọc lại được).</summary>
    public List<string?> Bodies { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        Bodies.Add(request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken));

        return respond(request);
    }
}