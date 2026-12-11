using Asp.Versioning;
using TicketHub.API.Services;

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

// B1: lưu tạm trong RAM. B2 sẽ thay bằng EF Core + SQL Server.
builder.Services.AddSingleton<IEventStore, InMemoryEventStore>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapControllers();

app.Run();

// Cho phép test tích hợp (WebApplicationFactory) truy cập Program
public partial class Program { }
