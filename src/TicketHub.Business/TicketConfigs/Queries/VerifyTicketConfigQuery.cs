using System.ComponentModel.DataAnnotations;
using MediatR;
using TicketHub.Business.Signing;

namespace TicketHub.Business.TicketConfigs.Queries;

/// <summary>Kiểm tra chữ ký của một tập tin cấu hình vé. Không đổi dữ liệu nào, và tài liệu sai chữ ký vẫn là một kết quả bình thường (IsValid = false), không phải lỗi.</summary>
public class VerifyTicketConfigQuery(VerifyTicketConfigModel model) : IRequest<TicketConfigVerificationDto>, IValidatableObject
{
    public VerifyTicketConfigModel Model { get; } = model;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(Model.Xml))
        {
            yield return new ValidationResult("Xml là bắt buộc.", [nameof(VerifyTicketConfigModel.Xml)]);
        }
    }

    /// <summary>Xử lý <see cref="VerifyTicketConfigQuery"/>.</summary>
    public class Handler(IXmlSignatureService signer) : IRequestHandler<VerifyTicketConfigQuery, TicketConfigVerificationDto>
    {
        public Task<TicketConfigVerificationDto> Handle(VerifyTicketConfigQuery request, CancellationToken cancellationToken)
        {
            XmlSignatureVerification result = signer.Verify(request.Model.Xml, TicketConfigDocument.RootName, TicketConfigDocument.Namespace);

            var dto = new TicketConfigVerificationDto
            {
                IsValid = result.IsValid,
                Status = result.Status.ToString(),
                Message = Describe(result.Status)
            };

            if (result.Document is not null)
            {
                // Chỉ đọc từ tài liệu đã được kiểm tra, không từ chuỗi người dùng gửi.
                TicketConfigSummary summary = TicketConfigDocument.Summarize(result.Document);
                dto.EventId = summary.EventId;
                dto.EventName = summary.EventName;
                dto.IssuedAt = summary.IssuedAt;
            }

            return Task.FromResult(dto);
        }

        private static string Describe(XmlSignatureStatus status) => status switch
        {
            XmlSignatureStatus.Valid => "Chữ ký hợp lệ: tài liệu do TicketHub cấp và chưa bị sửa.",
            XmlSignatureStatus.NotWellFormed => "Không phải XML hợp lệ (hoặc có DOCTYPE, bị cấm).",
            XmlSignatureStatus.TooLarge => "Tài liệu quá lớn.",
            XmlSignatureStatus.MissingSignature => "Tài liệu không có chữ ký.",
            XmlSignatureStatus.UnexpectedStructure => "Cấu trúc không đúng dạng tập tin cấu hình vé của TicketHub.",
            XmlSignatureStatus.UnsupportedAlgorithm => "Chữ ký dùng thuật toán không được chấp nhận.",
            XmlSignatureStatus.InvalidSignature => "Chữ ký không khớp: nội dung đã bị sửa hoặc không do TicketHub ký.",
            _ => "Không xác định."
        };
    }
}