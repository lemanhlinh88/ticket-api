using AutoMapper;
using MediatR;
using TicketHub.Business.Events.Models;
using TicketHub.Data.Repositories;

namespace TicketHub.Business.Events.Queries;

/// <summary>Truy vấn danh sách sự kiện (CQRS: truy vấn chỉ đọc, không đổi dữ liệu), lọc theo từ khóa nếu có.</summary>
public class GetEventsQuery(string? search) : IRequest<IReadOnlyList<EventDto>>
{
    public string? Search { get; } = search;

    /// <summary>Xử lý <see cref="GetEventsQuery"/>: lấy tất cả hoặc chỉ những sự kiện có tên, địa điểm khớp từ khóa.</summary>
    public class Handler(IEventRepository repository, IMapper mapper) : IRequestHandler<GetEventsQuery, IReadOnlyList<EventDto>>
    {
        public async Task<IReadOnlyList<EventDto>> Handle(GetEventsQuery request, CancellationToken cancellationToken)
        {
            IReadOnlyList<EventDetails> events;

            if (string.IsNullOrWhiteSpace(request.Search))
            {
                // Không có từ khóa: lấy toàn bộ.
                events = await repository.GetAllAsync(cancellationToken);
            }
            else
            {
                // Có từ khóa: bỏ khoảng trắng hai đầu rồi tìm.
                events = await repository.SearchAsync(request.Search.Trim(), cancellationToken);
            }

            return mapper.Map<List<EventDto>>(events);
        }
    }
}