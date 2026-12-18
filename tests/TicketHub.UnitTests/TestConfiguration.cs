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

    /// <summary>Cấu hình tối thiểu để tầng Data chạy: chỉ có chuỗi kết nối giả, mọi thứ khác dùng mặc định.</summary>
    public static IConfiguration WithConnection(params (string Key, string? Value)[] more) =>
        Create([("ConnectionStrings:TicketHub", FakeSqlServerConnectionString), ..more]);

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
