using Microsoft.Extensions.DependencyInjection;
using TicketHub.Business.Events.Handlers;
using TicketHub.Data.Repositories;

namespace TicketHub.Business;

public static class BusinessServiceCollectionExtensions
{
    /// <summary>Đăng ký các handler và repository mà chúng cần. Program.cs chỉ gọi một dòng này.</summary>
    public static IServiceCollection AddTicketHubBusiness(this IServiceCollection services)
    {
        // B1: lưu trong RAM nên phải là Singleton (dùng chung một kho). B2 đổi sang EF Core (Scoped).
        services.AddSingleton<IEventRepository, InMemoryEventRepository>();

        services.AddScoped<GetEventsHandler>();
        services.AddScoped<GetEventByIdHandler>();
        services.AddScoped<CreateEventHandler>();
        services.AddScoped<UpdateEventHandler>();
        services.AddScoped<DeleteEventHandler>();

        return services;
    }
}
