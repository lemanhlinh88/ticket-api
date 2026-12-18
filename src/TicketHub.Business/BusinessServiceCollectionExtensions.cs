using Microsoft.Extensions.DependencyInjection;
using TicketHub.Business.Events.Handlers;

namespace TicketHub.Business;

public static class BusinessServiceCollectionExtensions
{
    /// <summary>Đăng ký các handler. Repository mà chúng cần do tầng Data đăng ký (AddTicketHubData).</summary>
    public static IServiceCollection AddTicketHubBusiness(this IServiceCollection services)
    {
        services.AddScoped<GetEventsHandler>();
        services.AddScoped<GetEventByIdHandler>();
        services.AddScoped<CreateEventHandler>();
        services.AddScoped<UpdateEventHandler>();
        services.AddScoped<DeleteEventHandler>();

        return services;
    }
}