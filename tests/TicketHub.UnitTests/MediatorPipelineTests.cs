using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using TicketHub.Business;
using TicketHub.Business.Common.Exceptions;
using TicketHub.Business.Events.Commands;
using TicketHub.Business.Events.Models;
using TicketHub.Business.Events.Queries;
using TicketHub.Data.Repositories;

namespace TicketHub.UnitTests;

/// <summary>
/// Kiểm tra cách ghép nối thật của AddTicketHubBusiness: gửi request qua ISender, MediatR tự tìm đúng handler
/// và chạy các behavior theo thứ tự đã đăng ký. Chỉ repository là giả.
/// </summary>
public class MediatorPipelineTests
{
    private readonly Mock<IEventRepository> _repository = new();

    private ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(_repository.Object);
        services.AddTicketHubBusiness(TestConfiguration.Create());
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Invalid_create_command_is_rejected_before_it_touches_the_repository()
    {
        await using var provider = BuildProvider();
        var sender = provider.GetRequiredService<ISender>();

        var exception = await Assert.ThrowsAsync<RequestValidationException>(() =>
            sender.Send(EventTestData.Create("", new DateTime(2027, 1, 1), "Nhà hát Lớn", 1)));

        Assert.Contains("Name", exception.Errors.Keys);
        _repository.Verify(r => r.AddAsync(It.IsAny<EventDetails>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Valid_create_command_reaches_the_repository_and_returns_the_created_event()
    {
        _repository.Setup(r => r.AddAsync(It.IsAny<EventDetails>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        await using var provider = BuildProvider();
        var sender = provider.GetRequiredService<ISender>();

        EventDto created = await sender.Send(EventTestData.Create("Đêm nhạc", new DateTime(2027, 1, 1), "Nhà hát Lớn", 500_000));

        Assert.Equal("Đêm nhạc", created.Name);
        _repository.Verify(r => r.AddAsync(It.IsAny<EventDetails>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Invalid_update_command_never_calls_the_repository()
    {
        await using var provider = BuildProvider();
        var sender = provider.GetRequiredService<ISender>();

        await Assert.ThrowsAsync<RequestValidationException>(() =>
            sender.Send(EventTestData.Update(Guid.NewGuid(), "Đêm nhạc", new DateTime(2027, 1, 1), "Nhà hát Lớn", -1)));

        _repository.Verify(r => r.UpdateAsync(It.IsAny<EventDetails>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Queries_and_delete_command_are_routed_to_their_handlers()
    {
        _repository.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _repository.Setup(r => r.DeleteAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        await using var provider = BuildProvider();
        var sender = provider.GetRequiredService<ISender>();

        var events = await sender.Send(new GetEventsQuery(null));
        var deleted = await sender.Send(new DeleteEventCommand(Guid.NewGuid()));
        var missing = await sender.Send(new GetEventByIdQuery(Guid.NewGuid()));

        Assert.Empty(events);
        Assert.True(deleted);
        Assert.Null(missing);
    }
}