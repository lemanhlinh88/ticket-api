using System.Net;
using System.Text;
using System.Text.Json;

namespace TicketHub.UnitTests;

/// <summary>
/// Máy chủ HTTP nhỏ nói đúng phần giao thức Vault mà API dùng: đọc KV v2 (GET /v1/{mount}/data/{path}, token ở tiêu đề)
/// và đăng nhập AppRole (POST /v1/auth/approle/login). Nhờ đó test chạy VaultSharp thật chứ không giả lớp bọc của nó.
/// </summary>
public sealed class FakeVaultServer : IDisposable
{
    public const string ValidToken = "token-hop-le";
    public const string IssuedByAppRole = "token-do-approle-cap";
    public const string RoleId = "role-hop-le";
    public const string SecretId = "secret-id-hop-le";

    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _stop = new();
    private int _disposed;

    public FakeVaultServer(string mount = "secret", string path = "tickethub")
    {
        Mount = mount;
        SecretPath = path;
        Port = FreePort();
        Address = $"http://127.0.0.1:{Port}";

        _listener.Prefixes.Add($"{Address}/");
        _listener.Start();
        _ = Task.Run(ServeAsync);
    }

    public int Port { get; }

    public string Address { get; }

    public string Mount { get; }

    public string SecretPath { get; }

    /// <summary>Dữ liệu của secret (mỗi giá trị là chuỗi, số hay bool, như Vault trả JSON).</summary>
    public Dictionary<string, object> Data { get; } = [];

    /// <summary>Nhận request rồi im lặng: dựng tình huống Vault treo.</summary>
    public bool Hang { get; set; }

    /// <summary>Mỗi request đã nhận: phương thức, đường dẫn và token trong tiêu đề (null nếu không có).</summary>
    public List<(string Method, string Path, string? Token)> Requests { get; } = [];

    private static int FreePort()
    {
        var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        return port;
    }

    private async Task ServeAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            HttpListenerContext context;

            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }

            _ = Task.Run(() => HandleAsync(context));
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        string path = context.Request.Url!.AbsolutePath;
        // Vault thật nhận token ở X-Vault-Token hoặc Authorization: Bearer; VaultSharp mặc định dùng kiểu thứ hai.
        string? bearer = context.Request.Headers["Authorization"];
        string? token = context.Request.Headers["X-Vault-Token"] ?? (bearer is not null && bearer.StartsWith("Bearer ", StringComparison.Ordinal) ? bearer["Bearer ".Length..] : null);

        lock (Requests)
        {
            Requests.Add((context.Request.HttpMethod, path, token));
        }

        try
        {
            if (Hang)
            {
                await Task.Delay(Timeout.Infinite, _stop.Token);
            }

            if (context.Request.HttpMethod == "POST" && path == "/v1/auth/approle/login")
            {
                await LoginAsync(context);
            }
            else if (context.Request.HttpMethod == "GET" && path == $"/v1/{Mount}/data/{SecretPath}")
            {
                await ReadAsync(context, token);
            }
            else
            {
                await RespondAsync(context, 404, new { errors = Array.Empty<string>() });
            }
        }
        catch (OperationCanceledException)
        {
            context.Response.Abort();
        }
    }

    private static async Task LoginAsync(HttpListenerContext context)
    {
        using var reader = new StreamReader(context.Request.InputStream);
        var body = JsonDocument.Parse(await reader.ReadToEndAsync()).RootElement;
        bool valid = body.GetProperty("role_id").GetString() == RoleId && body.GetProperty("secret_id").GetString() == SecretId;

        if (!valid)
        {
            await RespondAsync(context, 400, new { errors = new[] { "invalid role or secret ID" } });

            return;
        }

        await RespondAsync(context, 200, new
        {
            request_id = "dang-nhap",
            lease_id = string.Empty,
            renewable = false,
            lease_duration = 0,
            data = (object?)null,
            auth = new { client_token = IssuedByAppRole, accessor = "x", policies = new[] { "default" }, token_policies = new[] { "default" }, lease_duration = 3600, renewable = false }
        });
    }

    private async Task ReadAsync(HttpListenerContext context, string? token)
    {
        if (token is not (ValidToken or IssuedByAppRole))
        {
            await RespondAsync(context, 403, new { errors = new[] { "permission denied" } });

            return;
        }

        await RespondAsync(context, 200, new
        {
            request_id = "doc-secret",
            lease_id = string.Empty,
            renewable = false,
            lease_duration = 0,
            data = new
            {
                data = Data,
                metadata = new { created_time = "2026-01-01T00:00:00.000000Z", custom_metadata = (object?)null, deletion_time = string.Empty, destroyed = false, version = 1 }
            }
        });
    }

    private static async Task RespondAsync(HttpListenerContext context, int status, object body)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(body));
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/json";
        context.Response.ContentLength64 = bytes.Length;
        await context.Response.OutputStream.WriteAsync(bytes);
        context.Response.Close();
    }

    /// <summary>Gọi nhiều lần cũng được: WebApplicationFactory có thể giải phóng hai lần (Dispose và DisposeAsync) nên Dispose phải lặp lại không hại.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        _stop.Cancel();

        try
        {
            _listener.Close();
        }
        catch (ObjectDisposedException)
        {
            // Đã đóng rồi: không sao.
        }

        _stop.Dispose();
    }
}