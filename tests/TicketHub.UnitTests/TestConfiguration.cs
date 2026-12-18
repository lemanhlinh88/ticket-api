using Microsoft.Extensions.Configuration;

namespace TicketHub.UnitTests;

/// <summary>Dựng IConfiguration trong bộ nhớ (cùng dạng khóa "Mục:Tên" như appsettings) và tìm các file appsettings thật của API.</summary>
internal static class TestConfiguration
{
    // Chuỗi kết nối giả: EF chỉ đọc nó chứ không mở kết nối khi dựng model hay đọc cấu hình.
    public const string FakeSqlServerConnectionString = "Server=localhost,1433;Database=TicketHubTest;User Id=test;Password=test;TrustServerCertificate=True";

    public static IConfiguration Create(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(value => KeyValuePair.Create(value.Key, value.Value)))
            .Build();

    /// <summary>Khóa ký JWT giả. Dài hơn 64 byte để test ký được cả bằng HS512 (thử giả mạo thuật toán). Chỉ dùng trong test.</summary>
    public const string FakeJwtSigningKey = "test-only-signing-key-0123456789-abcdef-0123456789-abcdef-0123456789";

    /// <summary>Khóa riêng RSA 2048 bit sinh mới mỗi lần chạy test (không có khóa nào nằm trong kho mã), dùng để ký XML (B12).</summary>
    public static readonly string FakeXmlSigningKeyPem = NewRsaPrivateKeyPem(2048);

    public static string NewRsaPrivateKeyPem(int bits)
    {
        using var rsa = System.Security.Cryptography.RSA.Create(bits);

        return rsa.ExportPkcs8PrivateKeyPem();
    }

    public const string FakeIssuer = "TicketHub.Tests";
    public const string FakeAudience = "TicketHub.Tests.Client";

    /// <summary>Cấu hình tối thiểu để API dựng được: chuỗi kết nối giả và mục Jwt, còn lại dùng mặc định. <paramref name="more"/> ghi đè từng khóa.</summary>
    public static IConfiguration WithConnection(params (string Key, string? Value)[] more)
    {
        (string Key, string? Value)[] defaults =
        [
            ("ConnectionStrings:TicketHub", FakeSqlServerConnectionString),
            ("Jwt:Issuer", FakeIssuer),
            ("Jwt:Audience", FakeAudience),
            ("Jwt:SigningKey", FakeJwtSigningKey),
            ("XmlSigning:PrivateKeyPem", FakeXmlSigningKeyPem),
            ("Password:WorkFactor", "4")
        ];

        // Khóa đặt sau ghi đè khóa đặt trước, đúng như thứ tự lớp cấu hình thật (từ điển bên dưới không cho phép khóa trùng nên phải gộp trước).
        var merged = defaults.Concat(more).GroupBy(setting => setting.Key).Select(group => group.Last());

        return Create([..merged]);
    }

    /// <summary>Đọc đúng các file appsettings của project API theo thứ tự lớp như ASP.NET Core: appsettings.json rồi appsettings.{môi trường}.json.</summary>
    public static IConfiguration LoadApiSettings(string? environment)
    {
        string apiDirectory = Path.Combine(FindSolutionDirectory(), "src", "TicketHub.API");
        var builder = new ConfigurationBuilder().AddJsonFile(Path.Combine(apiDirectory, "appsettings.json"), optional: false);

        if (environment is not null)
        {
            builder.AddJsonFile(Path.Combine(apiDirectory, $"appsettings.{environment}.json"), optional: false);
        }

        return builder.Build();
    }

    private static string FindSolutionDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "TicketHub.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Không tìm thấy thư mục chứa TicketHub.slnx.");
    }
}
