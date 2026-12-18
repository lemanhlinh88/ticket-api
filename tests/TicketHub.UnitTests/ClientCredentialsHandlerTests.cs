using Duende.IdentityModel;
using Microsoft.Extensions.Options;
using Moq;
using TicketHub.Business.Auth;
using TicketHub.Business.Auth.Commands;

namespace TicketHub.UnitTests;

/// <summary>Client credentials: thứ tự kiểm tra, mã lỗi OAuth và việc không để lộ client nào có thật. Bộ băm và bộ cấp token là giả.</summary>
public class ClientCredentialsHandlerTests
{
    private const string ClientId = "dich-vu-bao-cao";
    private const string Secret = "secret-cua-dich-vu";
    private const string StoredHash = "$2a$04$bamgiacuasecret";
    private const int ExpiryMinutes = 15;

    private readonly Mock<IPasswordHasher> _hasher = new();
    private readonly Mock<ITokenService> _tokens = new();

    private ClientCredentialsTokenCommand.Handler NewHandler()
    {
        _hasher.Setup(h => h.Verify(Secret, StoredHash)).Returns(true);
        _tokens.Setup(t => t.CreateServiceToken(ClientId, TimeSpan.FromMinutes(ExpiryMinutes))).Returns(new IssuedToken("jwt-dich-vu", DateTime.UtcNow));

        var settings = new ServiceClientsOptions
        {
            TokenExpiryMinutes = ExpiryMinutes,
            Clients = [new ServiceClientOptions { ClientId = ClientId, SecretHash = StoredHash }]
        };

        return new ClientCredentialsTokenCommand.Handler(Options.Create(settings), _hasher.Object, _tokens.Object);
    }

    private Task<Business.Auth.Models.ClientCredentialsResult> HandleAsync(
        string? grantType = OidcConstants.GrantTypes.ClientCredentials, string? clientId = ClientId, string? secret = Secret, string? scope = null) =>
        NewHandler().Handle(new ClientCredentialsTokenCommand(grantType, clientId, secret, scope), CancellationToken.None);

    [Fact]
    public async Task A_known_client_with_the_right_secret_gets_a_bearer_token_with_its_lifetime_in_seconds()
    {
        var result = await HandleAsync();

        Assert.Null(result.Error);
        Assert.Equal(("jwt-dich-vu", "Bearer", ExpiryMinutes * 60), (result.Token!.AccessToken, result.Token.TokenType, result.Token.ExpiresIn));
    }

    [Fact]
    public async Task A_wrong_secret_is_invalid_client()
    {
        var result = await HandleAsync(secret: "sai-secret");

        Assert.Equal(OidcConstants.TokenErrors.InvalidClient, result.Error);
        Assert.Null(result.Token);
    }

    [Fact]
    public async Task An_unknown_client_is_invalid_client_but_a_hash_is_still_computed()
    {
        // Verify chạy cả khi không có client (hash null) để thời gian phản hồi không cho biết client_id có thật hay không.
        var result = await HandleAsync(clientId: "khong-co");

        Assert.Equal(OidcConstants.TokenErrors.InvalidClient, result.Error);
        _hasher.Verify(h => h.Verify(Secret, null), Times.Once);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task A_missing_client_id_is_invalid_client(string? clientId)
    {
        Assert.Equal(OidcConstants.TokenErrors.InvalidClient, (await HandleAsync(clientId: clientId)).Error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task An_empty_secret_is_invalid_client_even_if_the_hasher_would_accept_it(string? secret)
    {
        _hasher.Setup(h => h.Verify(It.IsAny<string>(), It.IsAny<string?>())).Returns(true);

        var result = await NewHandler().Handle(new ClientCredentialsTokenCommand(OidcConstants.GrantTypes.ClientCredentials, ClientId, secret, null), CancellationToken.None);

        Assert.Equal(OidcConstants.TokenErrors.InvalidClient, result.Error);
    }

    [Fact]
    public async Task An_oversized_secret_is_refused_without_being_hashed()
    {
        string huge = new('x', 100_000);

        var result = await HandleAsync(secret: huge);

        Assert.Equal(OidcConstants.TokenErrors.InvalidClient, result.Error);
        _hasher.Verify(h => h.Verify(huge, It.IsAny<string?>()), Times.Never);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_missing_grant_type_is_invalid_request(string? grantType)
    {
        Assert.Equal(OidcConstants.TokenErrors.InvalidRequest, (await HandleAsync(grantType: grantType)).Error);
    }

    [Theory]
    [InlineData("password")]
    [InlineData("authorization_code")]
    [InlineData("Client_Credentials")]
    public async Task Any_other_grant_type_is_unsupported(string grantType)
    {
        Assert.Equal(OidcConstants.TokenErrors.UnsupportedGrantType, (await HandleAsync(grantType: grantType)).Error);
    }

    [Fact]
    public async Task The_client_is_authenticated_before_the_grant_type_is_discussed()
    {
        // Người chưa chứng minh được mình không dò được grant_type nào được hỗ trợ.
        var result = await HandleAsync(grantType: "password", secret: "sai-secret");

        Assert.Equal(OidcConstants.TokenErrors.InvalidClient, result.Error);
    }

    [Theory]
    [InlineData("events.read")]
    [InlineData("a b")]
    public async Task A_requested_scope_is_refused_because_no_scope_exists_yet(string scope)
    {
        Assert.Equal(OidcConstants.TokenErrors.InvalidScope, (await HandleAsync(scope: scope)).Error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task An_empty_scope_is_fine(string? scope)
    {
        Assert.NotNull((await HandleAsync(scope: scope)).Token);
    }

    [Fact]
    public async Task Client_ids_are_matched_exactly_not_ignoring_case()
    {
        Assert.Equal(OidcConstants.TokenErrors.InvalidClient, (await HandleAsync(clientId: ClientId.ToUpperInvariant())).Error);
    }
}