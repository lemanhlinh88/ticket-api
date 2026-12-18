using Asp.Versioning;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TicketHub.API.Configuration;
using TicketHub.API.Infrastructure;
using TicketHub.Business;
using TicketHub.Business.Auth;
using TicketHub.Data;
using TicketHub.Data.Persistence;
using TicketHub.Data.Seed;

var builder = WebApplication.CreateBuilder(args);

// B11: Vault bật (mục Vault) thì lấy secret (chuỗi kết nối, khóa ký JWT...) từ đó, đứng cuối chuỗi nguồn cấu hình nên thắng file và biến môi trường.
// Phải gọi ngay đây, trước khi các tầng đọc cấu hình; Vault bật mà không đọc được thì API không khởi động.
builder.Configuration.AddVaultSecrets();

builder.Services.AddControllers();

// B1: versioning theo URL, ví dụ /api/v1/events
builder.Services
    .AddApiVersioning(options =>
    {
        options.DefaultApiVersion = new ApiVersion(1, 0);
        options.AssumeDefaultVersionWhenUnspecified = true;
        options.ReportApiVersions = true;
        options.ApiVersionReader = new UrlSegmentApiVersionReader();
    })
    .AddMvc();

// B3: lỗi kiểm tra dữ liệu từ Pipeline Behavior thành HTTP 400 (ProblemDetails), lỗi khác thành 500 (ProblemDetails).
builder.Services.AddExceptionHandler<ValidationExceptionHandler>();
builder.Services.AddProblemDetails();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddTicketHubSwagger();

// B7: xác thực bằng JWT (luật kiểm tra token lấy từ mục Jwt) và phân quyền theo vai trò.
builder.Services.AddTicketHubAuthentication();

// B6: cấu hình đọc theo lớp, lớp sau ghi đè lớp trước:
//   appsettings.json -> appsettings.{Môi trường}.json -> user-secrets (Development) -> biến môi trường -> tham số dòng lệnh.
// Mỗi tầng tự đăng ký mục cấu hình của mình qua Options pattern (có kiểm tra giá trị ngay lúc khởi động).
builder.Services.AddOptions<SwaggerOptions>()
    .Bind(builder.Configuration.GetSection(SwaggerOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

// Kho dữ liệu SQL Server (TicketHub.Data: ConnectionStrings:TicketHub và mục Database)
// và handler nghiệp vụ (TicketHub.Business: mục Webhook).
builder.Services.AddTicketHubData(builder.Configuration);
builder.Services.AddTicketHubBusiness(builder.Configuration);

var app = builder.Build();

if (app.Services.GetRequiredService<IOptions<SwaggerOptions>>().Value.Enabled)
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// Tự migrate và nạp dữ liệu mẫu theo cờ trong mục Database, không theo tên môi trường: appsettings.Development.json bật cả hai,
// còn mặc định (và môi trường thật) tắt, chạy dotnet ef database update hoặc script migration có kiểm soát.
DatabaseOptions database = app.Services.GetRequiredService<IOptions<DatabaseOptions>>().Value;

if (database.ApplyMigrationsOnStartup || database.SeedSampleData)
{
    using var scope = app.Services.CreateScope();
    var context = scope.ServiceProvider.GetRequiredService<TicketHubDbContext>();

    if (database.ApplyMigrationsOnStartup)
    {
        await context.Database.MigrateAsync();
    }

    if (database.SeedSampleData)
    {
        await SampleDataSeeder.SeedAsync(context);

        // Tài khoản mẫu (mục Seed:Users, chỉ có ở Development) để thử phân quyền ngay.
        await scope.ServiceProvider.GetRequiredService<DevelopmentUserSeeder>().SeedAsync();
    }
}
app.UseExceptionHandler();

// Thứ tự bắt buộc: xác thực (đọc token, biết "ai đang gọi") trước, rồi mới phân quyền (kiểm tra "được làm gì").
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();

// Cho phép test tích hợp (WebApplicationFactory) truy cập Program
public partial class Program { }
