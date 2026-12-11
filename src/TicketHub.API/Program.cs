using Asp.Versioning;
using TicketHub.Business;
using TicketHub.Data.Repositories;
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

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Handler nghiệp vụ (TicketHub.Business) và kho dữ liệu (TicketHub.Data).
builder.Services.AddTicketHubBusiness();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();

    // Dữ liệu mẫu chỉ dùng khi phát triển, không bao giờ chạy ở môi trường thật.
    SampleEventSeeder.Seed(app.Services.GetRequiredService<IEventRepository>());
}

app.MapControllers();

app.Run();

// Cho phép test tích hợp (WebApplicationFactory) truy cập Program
public partial class Program { }
