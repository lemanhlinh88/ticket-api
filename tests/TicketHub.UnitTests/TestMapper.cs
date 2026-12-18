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

    /// <summary>Bộ lọc HTML thật (không giả): nó thuần túy và nhanh, nên test thấy đúng thứ sẽ lưu vào database.</summary>
    public static IMapper Create(IDescriptionSanitizer? sanitizer = null)
    {
        sanitizer ??= new EventDescriptionSanitizer();

        // Chỉ thay cho container DI ở đúng một việc: dựng các lớp phụ của AutoMapper có phụ thuộc.
        return CreateConfiguration().CreateMapper(type =>
            type == typeof(SanitizeDescriptionAction) ? new SanitizeDescriptionAction(sanitizer) : Activator.CreateInstance(type)!);
    }
}