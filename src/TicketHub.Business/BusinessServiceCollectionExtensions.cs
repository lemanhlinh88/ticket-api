using Microsoft.Extensions.DependencyInjection;
using TicketHub.Business.Common.Behaviors;

namespace TicketHub.Business;

public static class BusinessServiceCollectionExtensions
{
    /// <summary>
    /// Đăng ký MediatR: tự tìm mọi handler trong assembly này, rồi gắn các Pipeline Behavior.
    /// Repository mà handler cần do tầng Data đăng ký (AddTicketHubData).
    /// </summary>
    public static IServiceCollection AddTicketHubBusiness(this IServiceCollection services)
    {
        services.AddMediatR(configuration =>
        {
            configuration.RegisterServicesFromAssembly(typeof(BusinessServiceCollectionExtensions).Assembly);

            // Thứ tự đăng ký là thứ tự bọc từ ngoài vào trong: Logging -> Validation -> handler.
            configuration.AddOpenBehavior(typeof(LoggingBehavior<,>));
            configuration.AddOpenBehavior(typeof(ValidationBehavior<,>));
        });

        return services;
    }
}