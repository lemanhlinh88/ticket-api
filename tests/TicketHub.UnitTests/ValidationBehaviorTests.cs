using System.ComponentModel.DataAnnotations;
using MediatR;
using TicketHub.Business.Common.Behaviors;
using TicketHub.Business.Common.Exceptions;
using TicketHub.Business.Events.Commands;

namespace TicketHub.UnitTests;

/// <summary>ValidationBehavior: chặn request sai trước handler, cho request đúng đi tiếp.</summary>
public class ValidationBehaviorTests
{
    /// <summary>Request không cài IValidatableObject: behavior phải bỏ qua, không kiểm tra gì.</summary>
    private class PlainRequest : IRequest<string>;

    /// <summary>Request có attribute trên thuộc tính, để thử đường kiểm tra bằng DataAnnotations.</summary>
    private class AttributeRequest(string? name) : IRequest<string>, IValidatableObject
    {
        [Required(ErrorMessage = "Thiếu tên.")]
        public string? Name { get; } = name;

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) => [];
    }

    private static RequestHandlerDelegate<string> Next(Action? onCalled = null) => _ =>
    {
        onCalled?.Invoke();
        return Task.FromResult("đã chạy handler");
    };

    [Fact]
    public async Task Valid_request_continues_to_the_next_step()
    {
        var command = EventTestData.Create("Đêm nhạc", new DateTime(2027, 1, 1), "Nhà hát Lớn", 1);

        var result = await new ValidationBehavior<CreateEventCommand, string>().Handle(command, Next(), CancellationToken.None);

        Assert.Equal("đã chạy handler", result);
    }

    [Fact]
    public async Task Invalid_request_throws_with_errors_per_field_and_never_reaches_the_handler()
    {
        bool handlerCalled = false;
        var command = EventTestData.Create("", default, "Nhà hát Lớn", -1);

        var exception = await Assert.ThrowsAsync<RequestValidationException>(() =>
            new ValidationBehavior<CreateEventCommand, string>().Handle(command, Next(() => handlerCalled = true), CancellationToken.None));

        Assert.False(handlerCalled);
        Assert.Equal(["Name", "StartsAt", "Price"], exception.Errors.Keys);
        Assert.Equal("Tên sự kiện không được để trống.", Assert.Single(exception.Errors["Name"]));
    }

    [Fact]
    public async Task Attribute_errors_are_reported_too()
    {
        var exception = await Assert.ThrowsAsync<RequestValidationException>(() =>
            new ValidationBehavior<AttributeRequest, string>().Handle(new AttributeRequest(null), Next(), CancellationToken.None));

        Assert.Equal("Thiếu tên.", Assert.Single(exception.Errors["Name"]));
    }

    [Fact]
    public async Task Request_that_is_not_validatable_is_skipped()
    {
        var result = await new ValidationBehavior<PlainRequest, string>().Handle(new PlainRequest(), Next(), CancellationToken.None);

        Assert.Equal("đã chạy handler", result);
    }
}