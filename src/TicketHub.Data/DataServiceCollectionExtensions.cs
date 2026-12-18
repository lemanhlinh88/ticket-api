using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TicketHub.Data.Persistence;
using TicketHub.Data.Repositories;

namespace TicketHub.Data;

public static class DataServiceCollectionExtensions
{
    /// <summary>Tên chuỗi kết nối trong ConnectionStrings (biến môi trường tương ứng là ConnectionStrings__TicketHub).</summary>
    public const string ConnectionStringName = "TicketHub";

    /// <summary>
    /// Đăng ký DbContext (SQL Server) và các repository, cấu hình lấy từ <paramref name="configuration"/>:
    /// chuỗi kết nối ở ConnectionStrings:TicketHub, các thông số còn lại ở mục Database (xem <see cref="DatabaseOptions"/>).
    /// Program.cs chỉ gọi một dòng này cho tầng dữ liệu.
    /// </summary>
    public static IServiceCollection AddTicketHubData(this IServiceCollection services, IConfiguration configuration)
    {
        // Không có chuỗi kết nối thì dừng ngay lúc khởi động, thay vì chạy rồi lỗi ở request đầu tiên.
        string connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException(
                $"Thiếu chuỗi kết nối ConnectionStrings:{ConnectionStringName}. Đặt biến môi trường ConnectionStrings__{ConnectionStringName} hoặc thêm vào appsettings.");

        // Options pattern: gắn mục "Database" vào DatabaseOptions, kiểm tra các điều kiện [Range] và báo lỗi ngay khi khởi động.
        services.AddOptions<DatabaseOptions>()
            .Bind(configuration.GetSection(DatabaseOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddDbContext<TicketHubDbContext>((serviceProvider, options) =>
        {
            DatabaseOptions database = serviceProvider.GetRequiredService<IOptions<DatabaseOptions>>().Value;

            options.UseSqlServer(connectionString, sql =>
            {
                sql.CommandTimeout(database.CommandTimeoutSeconds);

                // Mất kết nối thoáng qua (SQL Server vừa khởi động trong Docker, mạng chập chờn) thì tự thử lại.
                if (database.MaxRetryCount > 0)
                {
                    sql.EnableRetryOnFailure(database.MaxRetryCount, TimeSpan.FromSeconds(database.MaxRetryDelaySeconds), errorNumbersToAdd: null);
                }

                // Migration nằm trong chính project Data, không phải project API.
                sql.MigrationsAssembly(typeof(TicketHubDbContext).Assembly.FullName);
            });
        });

        // Scoped: mỗi request một DbContext và một repository, dùng chung trong request đó rồi bỏ.
        services.AddScoped<IEventRepository, EfEventRepository>();
        services.AddScoped<IUserRepository, EfUserRepository>();

        return services;
    }
}