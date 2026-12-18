using AutoMapper;
using AutoMapper.EquivalencyExpression;
using TicketHub.Business.Events.Models;
using TicketHub.Data.Entities;
using TicketHub.Data.Repositories;

namespace TicketHub.Business.Events;

/// <summary>
/// Cấu hình AutoMapper cho sự kiện (B4): đổi qua lại giữa model từ client, <see cref="EventDetails"/> của tầng Data và DTO trả ra API.
/// Danh sách hạng vé dùng AutoMapper.Collection: khi map vào một <see cref="EventDetails"/> đã có, hạng vé trùng tên được cập nhật tại chỗ
/// (giữ nguyên Id), hạng mới được thêm, hạng không còn trong request bị bỏ khỏi danh sách.
/// </summary>
public class EventProfile : Profile
{
    /// <summary>Tên hạng vé mặc định: client chỉ gửi một giá (không gửi danh sách hạng vé) thì giá đó được lưu thành hạng này.</summary>
    public const string DefaultTicketTypeName = "Phổ thông";

    /// <summary>Số vé phát hành cho hạng mặc định, cho tới khi client gửi danh sách hạng vé đầy đủ.</summary>
    public const int DefaultTicketQuantity = 100;

    public EventProfile()
    {
        MapTicketTypes();
        MapSaveModel(CreateMap<CreateEventModel, EventDetails>())
            .ForPath(details => details.Event.Id, options => options.MapFrom(_ => Guid.NewGuid()));
        MapSaveModel(CreateMap<UpdateEventModel, EventDetails>());
        MapDetailsToDto();
    }

    private void MapTicketTypes()
    {
        CreateMap<TicketTypeModel, TicketType>()
            // Cách nhận ra "cùng một hạng vé" khi map vào danh sách đã có.
            .EqualityComparison((model, ticketType) => IsSameName(model.Name, ticketType.Name))
            .ForMember(ticketType => ticketType.Id, options => options.Ignore())
            .ForMember(ticketType => ticketType.EventId, options => options.Ignore())
            .ForMember(ticketType => ticketType.Name, options => options.MapFrom(model => model.Name.Trim()))
            .AfterMap((_, ticketType) =>
            {
                // Hạng vé mới chưa có Id; hạng đã có thì giữ Id cũ (đã được bỏ qua ở trên).
                if (ticketType.Id == Guid.Empty)
                {
                    ticketType.Id = Guid.NewGuid();
                }
            });
    }

    private static IMappingExpression<TModel, EventDetails> MapSaveModel<TModel>(IMappingExpression<TModel, EventDetails> map)
        where TModel : SaveEventModel =>
        map
            .ForPath(details => details.Event.Name, options => options.MapFrom(model => model.Name.Trim()))
            // Mô tả không map thẳng: SanitizeDescriptionAction lọc HTML rồi mới gán, để bản chưa lọc không bao giờ nằm trong EventDetails.
            .ForPath(details => details.Event.Description, options => options.Ignore())
            .ForPath(details => details.Event.StartsAt, options => options.MapFrom(model => model.StartsAt))
            .ForPath(details => details.Venue.Name, options => options.MapFrom(model => model.Venue.Trim()))
            .ForMember(details => details.TicketTypes, options =>
            {
                // Không gửi danh sách thì bỏ qua, phần dưới (AfterMap) dùng Price. Có gửi thì danh sách đó là toàn bộ hạng vé.
                options.PreCondition(model => model.TicketTypes is not null);
                options.UseDestinationValue();
                options.MapFrom(model => model.TicketTypes);
            })
            .AfterMap<SanitizeDescriptionAction>()
            .AfterMap((model, details) =>
            {
                if (model.TicketTypes is null)
                {
                    ApplySinglePrice(details, model.Price);
                }
            });

    /// <summary>Đường cũ chỉ có một giá: ghi vào hạng "Phổ thông" (tạo nếu chưa có), các hạng vé khác giữ nguyên.</summary>
    private static void ApplySinglePrice(EventDetails details, decimal price)
    {
        TicketType? defaultTicketType = details.TicketTypes.FirstOrDefault(t => IsSameName(DefaultTicketTypeName, t.Name));

        if (defaultTicketType is null)
        {
            details.TicketTypes.Add(new TicketType
            {
                Id = Guid.NewGuid(),
                Name = DefaultTicketTypeName,
                Price = price,
                Quantity = DefaultTicketQuantity
            });
            return;
        }

        defaultTicketType.Price = price;
    }

    private void MapDetailsToDto()
    {
        CreateMap<TicketType, TicketTypeDto>();

        CreateMap<EventDetails, EventDto>()
            .ForMember(dto => dto.Id, options => options.MapFrom(details => details.Event.Id))
            .ForMember(dto => dto.Name, options => options.MapFrom(details => details.Event.Name))
            .ForMember(dto => dto.Description, options => options.MapFrom(details => details.Event.Description))
            .ForMember(dto => dto.StartsAt, options => options.MapFrom(details => details.Event.StartsAt))
            .ForMember(dto => dto.Venue, options => options.MapFrom(details => details.Venue.Name))
            // Giá hiển thị là giá thấp nhất ("từ 350.000 ₫"), 0 nếu sự kiện chưa có hạng vé nào.
            .ForMember(dto => dto.Price, options => options.MapFrom(details =>
                details.TicketTypes.Count == 0 ? 0 : details.TicketTypes.Min(t => t.Price)));
    }

    private static bool IsSameName(string left, string right) =>
        string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);
}