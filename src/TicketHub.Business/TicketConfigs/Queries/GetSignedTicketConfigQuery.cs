using AutoMapper;
using MediatR;
using TicketHub.Business.Events.Models;
using TicketHub.Business.Signing;
using TicketHub.Data.Repositories;

namespace TicketHub.Business.TicketConfigs.Queries;

/// <summary>Lấy tập tin cấu hình vé đã ký số của một sự kiện, dạng văn bản XML. Kết quả là null khi không có sự kiện.</summary>
public class GetSignedTicketConfigQuery(Guid eventId) : IRequest<string?>
{
    public Guid EventId { get; } = eventId;

    /// <summary>Xử lý <see cref="GetSignedTicketConfigQuery"/>.</summary>
    public class Handler(IEventRepository repository, IMapper mapper, IXmlSignatureService signer, TimeProvider timeProvider)
        : IRequestHandler<GetSignedTicketConfigQuery, string?>
    {
        public async Task<string?> Handle(GetSignedTicketConfigQuery request, CancellationToken cancellationToken)
        {
            EventDetails? details = await repository.GetByIdAsync(request.EventId, cancellationToken);

            if (details is null)
            {
                return null;
            }

            var document = TicketConfigDocument.Build(mapper.Map<EventDto>(details), timeProvider.GetUtcNow().UtcDateTime);
            signer.Sign(document);

            return document.OuterXml;
        }
    }
}