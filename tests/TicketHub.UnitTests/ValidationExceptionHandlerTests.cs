using System.Text.Json;
using Microsoft.AspNetCore.Http;
using TicketHub.API.Infrastructure;
using TicketHub.Business.Common.Exceptions;

namespace TicketHub.UnitTests;

/// <summary>ValidationExceptionHandler: đổi lỗi kiểm tra dữ liệu thành HTTP 400 ProblemDetails, bỏ qua lỗi khác.</summary>
public class ValidationExceptionHandlerTests
{
    private static DefaultHttpContext NewContext()
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        context.Request.Path = "/api/v1/events";
        return context;
    }

    [Fact]
    public async Task Validation_exception_becomes_400_with_errors_per_field()
    {
        var context = NewContext();
        var errors = new Dictionary<string, string[]> { ["Name"] = ["Tên sự kiện không được để trống."], ["Price"] = ["Giá vé không được âm."] };

        var handled = await new ValidationExceptionHandler().TryHandleAsync(context, new RequestValidationException(errors), CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        Assert.Equal("application/problem+json", context.Response.ContentType);

        context.Response.Body.Position = 0;
        using var body = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal(400, body.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("Giá vé không được âm.", body.RootElement.GetProperty("errors").GetProperty("Price")[0].GetString());
    }

    [Fact]
    public async Task Other_exceptions_are_left_for_the_next_handler()
    {
        var context = NewContext();

        var handled = await new ValidationExceptionHandler().TryHandleAsync(context, new InvalidOperationException(), CancellationToken.None);

        Assert.False(handled);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }
}