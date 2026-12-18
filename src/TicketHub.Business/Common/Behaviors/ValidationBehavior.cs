using System.ComponentModel.DataAnnotations;
using MediatR;
using TicketHub.Business.Common.Exceptions;

namespace TicketHub.Business.Common.Behaviors;

/// <summary>
/// Pipeline Behavior kiểm tra dữ liệu trước khi handler chạy. Request nào cài <see cref="IValidatableObject"/>
/// sẽ được kiểm tra (cả các attribute như [Required] trên thuộc tính); sai thì ném <see cref="RequestValidationException"/>
/// và handler không bao giờ được gọi, nên handler chỉ cần lo nghiệp vụ, không phải tự kiểm tra đầu vào.
/// </summary>
public class ValidationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (request is IValidatableObject validatable)
        {
            ThrowIfInvalid(validatable);
        }

        return await next(cancellationToken);
    }

    private static void ThrowIfInvalid(IValidatableObject request)
    {
        var results = new List<ValidationResult>();
        var context = new ValidationContext(request);

        // validateAllProperties: true để kiểm cả attribute không bắt buộc ([Range], [StringLength]...), không chỉ [Required].
        if (Validator.TryValidateObject(request, context, results, validateAllProperties: true))
        {
            return;
        }

        Dictionary<string, string[]> errors = results
            .SelectMany(result => (result.MemberNames.Any() ? result.MemberNames : [string.Empty])
                .Select(member => (Member: member, Message: result.ErrorMessage ?? "Giá trị không hợp lệ.")))
            .GroupBy(error => error.Member)
            .ToDictionary(group => group.Key, group => group.Select(error => error.Message).ToArray());

        throw new RequestValidationException(errors);
    }
}