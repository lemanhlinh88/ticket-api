using System.Diagnostics;
using MediatR;
using Microsoft.Extensions.Logging;
using TicketHub.Business.Common.Exceptions;

namespace TicketHub.Business.Common.Behaviors;

/// <summary>
/// Pipeline Behavior ghi log mọi request đi qua MediatR: tên request và thời gian xử lý.
/// Chỉ ghi tên, không ghi nội dung request để không rò rỉ dữ liệu người dùng vào log.
/// Đăng ký đầu tiên nên nằm ngoài cùng: thời gian đo gồm cả bước kiểm tra dữ liệu, và lỗi kiểm tra cũng được ghi.
/// </summary>
public class LoggingBehavior<TRequest, TResponse>(ILogger<LoggingBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        string requestName = typeof(TRequest).Name;
        long startedAt = Stopwatch.GetTimestamp();

        logger.LogInformation("Bắt đầu xử lý {RequestName}", requestName);

        try
        {
            TResponse response = await next(cancellationToken);

            logger.LogInformation(
                "Xử lý xong {RequestName} sau {ElapsedMilliseconds:F1} ms", requestName, Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
            return response;
        }
        catch (RequestValidationException exception)
        {
            // Lỗi do dữ liệu client gửi sai, không phải lỗi hệ thống: mức Warning, không kèm stack trace.
            logger.LogWarning(
                "{RequestName} bị từ chối vì dữ liệu không hợp lệ ở các trường: {Fields}", requestName, string.Join(", ", exception.Errors.Keys));
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception, "{RequestName} thất bại sau {ElapsedMilliseconds:F1} ms", requestName, Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
            throw;
        }
    }
}