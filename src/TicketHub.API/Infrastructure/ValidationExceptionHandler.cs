using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using TicketHub.Business.Common.Exceptions;

namespace TicketHub.API.Infrastructure;

/// <summary>
/// Đổi <see cref="RequestValidationException"/> (ném từ Pipeline Behavior) thành HTTP 400 theo chuẩn ProblemDetails,
/// cùng dạng mà [ApiController] tự trả khi model binding sai: client chỉ cần xử lý một định dạng lỗi.
/// Mọi exception khác trả false để các handler còn lại xử lý (thành 500).
/// </summary>
public class ValidationExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not RequestValidationException validationException)
        {
            return false;
        }

        var problem = new ValidationProblemDetails(validationException.Errors.ToDictionary(e => e.Key, e => e.Value))
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Dữ liệu gửi lên không hợp lệ.",
            Instance = httpContext.Request.Path
        };

        httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
        await httpContext.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json", cancellationToken);
        return true;
    }
}