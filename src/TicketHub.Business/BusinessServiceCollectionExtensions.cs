using AutoMapper.EquivalencyExpression;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TicketHub.Business.Common.Behaviors;
using TicketHub.Business.Notifications;

namespace TicketHub.Business;

public static class BusinessServiceCollectionExtensions
{
    /// <summary>
    /// Đăng ký MediatR (tự tìm mọi handler trong assembly này, rồi gắn các Pipeline Behavior), AutoMapper (tự tìm mọi Profile)
    /// và client webhook (cấu hình ở mục Webhook của <paramref name="configuration"/>).
    /// Repository mà handler cần do tầng Data đăng ký (AddTicketHubData).
    /// </summary>
    public static IServiceCollection AddTicketHubBusiness(this IServiceCollection services, IConfiguration configuration)
    {
        var businessAssembly = typeof(BusinessServiceCollectionExtensions).Assembly;

        services.AddMediatR(mediator =>
        {
            mediator.RegisterServicesFromAssembly(businessAssembly);

            // Thứ tự đăng ký là thứ tự bọc từ ngoài vào trong: Logging -> Validation -> handler.
            mediator.AddOpenBehavior(typeof(LoggingBehavior<,>));
            mediator.AddOpenBehavior(typeof(ValidationBehavior<,>));
        });

        services.AddAutoMapper(mapper =>
        {
            // AutoMapper.Collection: cho phép map vào danh sách đã có (cập nhật, thêm, bỏ theo cách so khớp mà Profile khai báo).
            mapper.AddCollectionMappers();
            mapper.AddMaps(businessAssembly);
        });

        AddWebhookNotifier(services, configuration);

        return services;
    }

    private static void AddWebhookNotifier(IServiceCollection services, IConfiguration configuration)
    {
        // Options pattern: cấu hình sai (ví dụ bật webhook mà thiếu địa chỉ) làm API dừng ngay lúc khởi động.
        services.AddOptions<WebhookOptions>()
            .Bind(configuration.GetSection(WebhookOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // IHttpClientFactory: client có kiểu (typed client). Factory quản lý vòng đời kết nối nên không tự new HttpClient trong code nghiệp vụ.
        services.AddHttpClient<IEventNotifier, WebhookEventNotifier>((serviceProvider, client) =>
        {
            WebhookOptions webhook = serviceProvider.GetRequiredService<IOptions<WebhookOptions>>().Value;

            client.Timeout = TimeSpan.FromSeconds(webhook.TimeoutSeconds);
            client.DefaultRequestHeaders.UserAgent.ParseAdd(WebhookOptions.UserAgent);
        });
    }
}