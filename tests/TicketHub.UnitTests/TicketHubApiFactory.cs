using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using TicketHub.Business.Auth;
using TicketHub.Data.Persistence;

namespace TicketHub.UnitTests;

/// <summary>
/// Chạy toàn bộ API thật (middleware, controller, MediatR, JWT) trong bộ nhớ, chỉ đổi SQL Server thành SQLite trong RAM.
/// Dùng để kiểm tra những thứ chỉ lộ ra khi cả chuỗi HTTP chạy cùng nhau, như thứ tự xác thực rồi phân quyền, mã 401 và 403.
/// </summary>
public class TicketHubApiFactory : WebApplicationFactory<Program>
{
    public const string ServiceClientId = "dich-vu-thu-nghiem";

    /// <summary>Cố ý có khoảng trắng, dấu cộng, dấu hai chấm, phần trăm và chữ có dấu: để test thấy ngay nếu mã hóa form của tiêu đề Basic làm hỏng secret.</summary>
    public const string ServiceClientSecret = "bi mat+1:100%/ü";

    private readonly SqliteConnection _connection = new("DataSource=:memory:;Foreign Keys=False");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Môi trường "Testing" không có file appsettings riêng nên chỉ có appsettings.json (mặc định an toàn: không migrate, không seed, Swagger tắt).
        builder.UseEnvironment("Testing");

        // UseSetting (không phải ConfigureAppConfiguration): Program.cs đọc cấu hình ngay khi dựng, trước khi các lớp cấu hình thêm sau được áp dụng.
        builder.UseSetting("ConnectionStrings:TicketHub", TestConfiguration.FakeSqlServerConnectionString);
        builder.UseSetting("Jwt:Issuer", TestConfiguration.FakeIssuer);
        builder.UseSetting("Jwt:Audience", TestConfiguration.FakeAudience);
        builder.UseSetting("Jwt:SigningKey", TestConfiguration.FakeJwtSigningKey);
        builder.UseSetting("XmlSigning:PrivateKeyPem", TestConfiguration.FakeXmlSigningKeyPem);
        builder.UseSetting("Password:WorkFactor", "4");

        // Một client dịch vụ (client credentials, B8): máy chủ chỉ giữ chuỗi băm, còn client dùng secret gốc.
        builder.UseSetting("ServiceClients:Clients:0:ClientId", ServiceClientId);
        builder.UseSetting("ServiceClients:Clients:0:SecretHash", new BcryptPasswordHasher(Options.Create(new PasswordOptions { WorkFactor = 4 })).Hash(ServiceClientSecret));
        builder.UseSetting("ServiceAuth:Enabled", "true");
        builder.UseSetting("ServiceAuth:Authority", "http://localhost");
        builder.UseSetting("ServiceAuth:ClientId", ServiceClientId);
        builder.UseSetting("ServiceAuth:ClientSecret", ServiceClientSecret);

        builder.ConfigureServices(services =>
        {
            // Gỡ mọi đăng ký DbContext trỏ tới SQL Server rồi đăng ký lại trỏ tới SQLite (cùng một kết nối mở suốt vòng đời factory).
            foreach (var descriptor in services.Where(IsTicketHubDbContextRegistration).ToList())
            {
                services.Remove(descriptor);
            }

            services.AddDbContext<TicketHubDbContext>(options => options.UseSqlite(_connection));
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        _connection.Open();
        IHost host = base.CreateHost(builder);

        using var scope = host.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<TicketHubDbContext>().Database.EnsureCreated();

        return host;
    }

    private static bool IsTicketHubDbContextRegistration(ServiceDescriptor descriptor) =>
        descriptor.ServiceType == typeof(DbContextOptions<TicketHubDbContext>)
        || (descriptor.ServiceType.IsGenericType
            && descriptor.ServiceType.GetGenericArguments().Contains(typeof(TicketHubDbContext))
            && descriptor.ServiceType.Name.StartsWith("IDbContextOptionsConfiguration", StringComparison.Ordinal));

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing)
        {
            _connection.Dispose();
        }
    }
}