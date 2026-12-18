using System.Diagnostics;
using TicketHub.API.Configuration;

namespace TicketHub.UnitTests;

/// <summary>VaultSharp thật nói chuyện với một Vault giả qua HTTP: đúng đường dẫn, đúng token, đúng cách xử lý lỗi, và không để lộ token hay secret trong thông báo lỗi.</summary>
public sealed class VaultSharpSecretReaderTests : IDisposable
{
    private const string SecretValue = "gia-tri-bi-mat-khong-duoc-lo-ra";

    private readonly FakeVaultServer _vault = new();

    public void Dispose() => _vault.Dispose();

    private VaultOptions Options(Action<VaultOptions>? change = null)
    {
        var options = new VaultOptions { Enabled = true, Address = _vault.Address, Token = FakeVaultServer.ValidToken, TimeoutSeconds = 3 };
        change?.Invoke(options);

        return options;
    }

    private static Task<IReadOnlyDictionary<string, string>> ReadAsync(VaultOptions options, CancellationToken cancellationToken = default) =>
        new VaultSharpSecretReader(options).ReadAsync(cancellationToken);

    [Fact]
    public async Task Reads_every_key_of_the_secret()
    {
        _vault.Data["Jwt:SigningKey"] = "khoa-vault";
        _vault.Data["ConnectionStrings:TicketHub"] = "Server=vault";

        var secrets = await ReadAsync(Options());

        Assert.Equal(["ConnectionStrings:TicketHub=Server=vault", "Jwt:SigningKey=khoa-vault"], secrets.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}={pair.Value}"));
    }

    [Fact]
    public async Task Numbers_and_booleans_come_back_as_text()
    {
        _vault.Data["Ldap:BindPassword"] = 12345;
        _vault.Data["ServiceAuth:ClientSecret"] = true;

        var secrets = await ReadAsync(Options());

        Assert.Equal(("12345", "True"), (secrets["Ldap:BindPassword"], secrets["ServiceAuth:ClientSecret"]));
    }

    [Fact]
    public async Task Sends_the_token_in_the_request_header_and_asks_for_the_kv_v2_data_path()
    {
        _vault.Data["Jwt:SigningKey"] = "khoa-vault";

        await ReadAsync(Options());

        Assert.Equal([("GET", "/v1/secret/data/tickethub", FakeVaultServer.ValidToken)], _vault.Requests);
    }

    [Fact]
    public async Task Honours_a_custom_mount_point_and_path()
    {
        using var custom = new FakeVaultServer(mount: "kv", path: "ung-dung/tickethub");
        custom.Data["Jwt:SigningKey"] = "khoa-vault";

        var secrets = await ReadAsync(Options(options =>
        {
            options.Address = custom.Address;
            options.MountPoint = "kv";
            options.Path = "ung-dung/tickethub";
        }));

        Assert.Equal("khoa-vault", secrets["Jwt:SigningKey"]);
    }

    [Fact]
    public async Task Logs_in_with_approle_and_reads_with_the_token_it_was_given()
    {
        _vault.Data["Jwt:SigningKey"] = "khoa-vault";

        await ReadAsync(Options(options =>
        {
            options.AuthMethod = VaultAuthMethod.AppRole;
            options.Token = string.Empty;
            options.RoleId = FakeVaultServer.RoleId;
            options.SecretId = FakeVaultServer.SecretId;
        }));

        Assert.Equal(
            [("POST", "/v1/auth/approle/login", null), ("GET", "/v1/secret/data/tickethub", FakeVaultServer.IssuedByAppRole)],
            _vault.Requests);
    }

    [Fact]
    public async Task A_wrong_token_fails_with_the_http_status_and_without_the_token_in_the_message()
    {
        _vault.Data["Jwt:SigningKey"] = SecretValue;

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => ReadAsync(Options(options => options.Token = "token-sai-bi-mat")));

        Assert.Contains("Forbidden", exception.Message);
        Assert.DoesNotContain("token-sai-bi-mat", exception.Message);
        Assert.DoesNotContain(SecretValue, exception.Message);
    }

    [Fact]
    public async Task A_wrong_approle_secret_fails_without_the_secret_id_in_the_message()
    {
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => ReadAsync(Options(options =>
        {
            options.AuthMethod = VaultAuthMethod.AppRole;
            options.Token = string.Empty;
            options.RoleId = FakeVaultServer.RoleId;
            options.SecretId = "secret-id-sai-bi-mat";
        })));

        Assert.DoesNotContain("secret-id-sai-bi-mat", exception.Message);
    }

    [Fact]
    public async Task A_secret_that_does_not_exist_is_reported_by_its_path()
    {
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => ReadAsync(Options(options => options.Path = "khong-co")));

        Assert.Contains("secret/khong-co", exception.Message);
        Assert.Contains("NotFound", exception.Message);
    }

    [Fact]
    public async Task A_vault_that_is_not_listening_is_reported_as_unreachable()
    {
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => ReadAsync(Options(options => options.Address = $"http://127.0.0.1:{FreePort()}")));

        Assert.Contains("Không kết nối được Vault", exception.Message);
    }

    [Fact]
    public async Task A_vault_that_never_answers_is_given_up_on_within_the_time_limit()
    {
        _vault.Hang = true;
        var stopwatch = Stopwatch.StartNew();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ReadAsync(Options(options => options.TimeoutSeconds = 1), new CancellationTokenSource(TimeSpan.FromSeconds(1)).Token));

        Assert.Contains("không trả lời trong", exception.Message);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), $"mất {stopwatch.Elapsed}");
    }

    private static int FreePort()
    {
        var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        int port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        return port;
    }
}