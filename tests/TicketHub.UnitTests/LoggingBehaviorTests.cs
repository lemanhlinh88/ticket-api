using MediatR;
using Microsoft.Extensions.Logging;
using TicketHub.Business.Common.Behaviors;
using TicketHub.Business.Common.Exceptions;

namespace TicketHub.UnitTests;

/// <summary>LoggingBehavior: ghi tên request, thời gian, và phân biệt lỗi dữ liệu (Warning) với lỗi hệ thống (Error).</summary>
public class LoggingBehaviorTests
{
    private class SampleRequest(string secret) : IRequest<string>
    {
        public string Secret { get; } = secret;
    }

    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception), exception));
    }

    private readonly ListLogger<LoggingBehavior<SampleRequest, string>> _logger = new();

    private LoggingBehavior<SampleRequest, string> CreateBehavior() => new(_logger);

    [Fact]
    public async Task Successful_request_logs_start_and_finish_with_request_name_and_returns_the_response()
    {
        var response = await CreateBehavior().Handle(new SampleRequest("x"), _ => Task.FromResult("ok"), CancellationToken.None);

        Assert.Equal("ok", response);
        Assert.Equal([LogLevel.Information, LogLevel.Information], _logger.Entries.Select(e => e.Level));
        Assert.All(_logger.Entries, entry => Assert.Contains("SampleRequest", entry.Message));
        Assert.Contains("ms", _logger.Entries[1].Message);
    }

    [Fact]
    public async Task Request_content_is_never_written_to_the_log()
    {
        await CreateBehavior().Handle(new SampleRequest("mật-khẩu-bí-mật"), _ => Task.FromResult("ok"), CancellationToken.None);

        Assert.DoesNotContain(_logger.Entries, entry => entry.Message.Contains("mật-khẩu-bí-mật"));
    }

    [Fact]
    public async Task Validation_failure_is_logged_as_warning_with_the_field_names_and_rethrown()
    {
        var errors = new Dictionary<string, string[]> { ["Name"] = ["Thiếu tên."] };

        await Assert.ThrowsAsync<RequestValidationException>(() =>
            CreateBehavior().Handle(new SampleRequest("x"), _ => throw new RequestValidationException(errors), CancellationToken.None));

        var warning = Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("Name", warning.Message);
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level == LogLevel.Error);
    }

    [Fact]
    public async Task Unexpected_failure_is_logged_as_error_with_the_exception_and_rethrown()
    {
        var failure = new InvalidOperationException("SQL Server không phản hồi");

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CreateBehavior().Handle(new SampleRequest("x"), _ => throw failure, CancellationToken.None));

        Assert.Same(failure, thrown);
        var error = Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Error);
        Assert.Same(failure, error.Exception);
    }
}