using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TicketHub.Data.Persistence;
using TicketHub.Data.Repositories;

namespace TicketHub.Data;

public static class DataServiceCollectionExtensions
{
    /// <summary>Đăng ký DbContext (SQL Server) và các repository. Program.cs chỉ gọi một dòng này cho tầng dữ liệu.</summary>
    public static IServiceCollection AddTicketHubData(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<TicketHubDbContext>(options =>
            options.UseSqlServer(connectionString, sql =>
            {
                // Mất kết nối thoáng qua (SQL Server vừa khởi động trong Docker, mạng chập chờn) thì tự thử lại.
                sql.EnableRetryOnFailure();
                // Migration nằm trong chính project Data, không phải project API.
                sql.MigrationsAssembly(typeof(TicketHubDbContext).Assembly.FullName);
            }));

        // Scoped: mỗi request một DbContext và một repository, dùng chung trong request đó rồi bỏ.
        services.AddScoped<IEventRepository, EfEventRepository>();

        return services;
    }
}