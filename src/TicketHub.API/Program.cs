using Asp.Versioning;
using Microsoft.EntityFrameworkCore;
using TicketHub.API.Infrastructure;
using TicketHub.Business;
using TicketHub.Data;
using TicketHub.Data.Persistence;
using TicketHub.Data.Seed;

var builder = WebApplication.CreateBuilder(args);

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
builder.Services.AddSwaggerGen();

// B2: chuỗi kết nối SQL Server lấy từ cấu hình (appsettings.Development.json hoặc biến môi trường ConnectionStrings__TicketHub).
// Không có thì dừng ngay lúc khởi động, thay vì chạy rồi lỗi ở request đầu tiên.
string connectionString = builder.Configuration.GetConnectionString("TicketHub")
    ?? throw new InvalidOperationException("Thiếu chuỗi kết nối ConnectionStrings:TicketHub. Đặt biến môi trường ConnectionStrings__TicketHub hoặc thêm vào appsettings.");

// Kho dữ liệu SQL Server (TicketHub.Data) và handler nghiệp vụ (TicketHub.Business).
builder.Services.AddTicketHubData(connectionString);
builder.Services.AddTicketHubBusiness();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();

    // Chỉ khi phát triển: tự tạo/cập nhật database theo migration rồi nạp dữ liệu mẫu nếu bảng còn trống.
    // Môi trường thật không tự migrate: chạy dotnet ef database update hoặc script migration có kiểm soát.
    using var scope = app.Services.CreateScope();
    var context = scope.ServiceProvider.GetRequiredService<TicketHubDbContext>();
    await context.Database.MigrateAsync();
    await SampleDataSeeder.SeedAsync(context);
}

app.UseExceptionHandler();

app.MapControllers();

app.Run();

// Cho phép test tích hợp (WebApplicationFactory) truy cập Program
public partial class Program { }
