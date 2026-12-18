using AutoMapper;
using AutoMapper.EquivalencyExpression;
using Microsoft.Extensions.Logging.Abstractions;
using TicketHub.Business.Auth;
using TicketHub.Business.Events;

namespace TicketHub.UnitTests;

/// <summary>Dựng AutoMapper thật (đúng cấu hình như khi chạy) để test handler và profile mà không cần container DI.</summary>
internal static class TestMapper
{
    public static MapperConfiguration CreateConfiguration() => new(
        configuration =>
        {
            configuration.AddCollectionMappers();
            configuration.AddProfile<EventProfile>();
            configuration.AddProfile<AuthProfile>();
        },
        NullLoggerFactory.Instance);

    public static IMapper Create() => CreateConfiguration().CreateMapper();
}