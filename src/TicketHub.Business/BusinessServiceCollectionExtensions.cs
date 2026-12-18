using AutoMapper.EquivalencyExpression;
using Microsoft.Extensions.DependencyInjection;
using TicketHub.Business.Common.Behaviors;

namespace TicketHub.Business;

public static class BusinessServiceCollectionExtensions
{
    /// <summary>
    /// Đăng ký MediatR (tự tìm mọi handler trong assembly này, rồi gắn các Pipeline Behavior) và AutoMapper (tự tìm mọi Profile).
    /// Repository mà handler cần do tầng Data đăng ký (AddTicketHubData).
    /// </summary>
    public static IServiceCollection AddTicketHubBusiness(this IServiceCollection services)
    {
        var businessAssembly = typeof(BusinessServiceCollectionExtensions).Assembly;

        services.AddMediatR(configuration =>
        {
            configuration.RegisterServicesFromAssembly(businessAssembly);

            // Thứ tự đăng ký là thứ tự bọc từ ngoài vào trong: Logging -> Validation -> handler.
            configuration.AddOpenBehavior(typeof(LoggingBehavior<,>));
            configuration.AddOpenBehavior(typeof(ValidationBehavior<,>));
        });

        services.AddAutoMapper(configuration =>
        {
            // AutoMapper.Collection: cho phép map vào danh sách đã có (cập nhật, thêm, bỏ theo cách so khớp mà Profile khai báo).
            configuration.AddCollectionMappers();
            configuration.AddMaps(businessAssembly);
        });

        return services;
    }
}