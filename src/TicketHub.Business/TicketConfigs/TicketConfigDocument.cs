using System.Globalization;
using System.Xml;
using TicketHub.Business.Events.Models;

namespace TicketHub.Business.TicketConfigs;

/// <summary>Vài thông tin đọc ra từ một tập tin cấu hình vé đã được kiểm tra chữ ký.</summary>
public class TicketConfigSummary
{
    public Guid? EventId { get; init; }
    public string? EventName { get; init; }
    public DateTime? IssuedAt { get; init; }
}

/// <summary>
/// Định dạng "tập tin cấu hình vé" của một sự kiện: tên, thời gian, địa điểm và các hạng vé với giá, số lượng. Dùng để trao đổi với hệ thống khác
/// (soát vé, đối tác bán vé) có thể tin nhờ chữ ký số. Số và ngày luôn viết theo văn hóa bất biến để cùng một dữ liệu cho ra cùng một văn bản.
/// </summary>
public static class TicketConfigDocument
{
    public const string RootName = "ticketConfig";
    public const string Namespace = "urn:tickethub:ticket-config:1";
    private const string IssuedAtFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";
    private const string StartsAtFormat = "yyyy-MM-dd'T'HH:mm:ss";

    /// <summary>Dựng tài liệu chưa ký. Không có khoảng trắng thụt dòng, để chuỗi gửi đi đúng bằng thứ đã ký.</summary>
    public static XmlDocument Build(EventDto item, DateTime issuedAtUtc)
    {
        var document = new XmlDocument();
        document.AppendChild(document.CreateXmlDeclaration("1.0", "utf-8", null));

        XmlElement root = document.CreateElement(RootName, Namespace);
        root.SetAttribute("version", "1");
        root.SetAttribute("issuedAt", issuedAtUtc.ToString(IssuedAtFormat, CultureInfo.InvariantCulture));
        document.AppendChild(root);

        XmlElement eventElement = AddElement(root, "event");
        eventElement.SetAttribute("id", item.Id.ToString("D"));
        AddElement(eventElement, "name", item.Name);
        AddElement(eventElement, "startsAt", item.StartsAt.ToString(StartsAtFormat, CultureInfo.InvariantCulture));
        AddElement(eventElement, "venue", item.Venue);

        XmlElement ticketTypes = AddElement(eventElement, "ticketTypes");

        foreach (TicketTypeDto ticketType in item.TicketTypes)
        {
            XmlElement element = AddElement(ticketTypes, "ticketType");
            element.SetAttribute("id", ticketType.Id.ToString("D"));
            element.SetAttribute("name", ticketType.Name);
            element.SetAttribute("price", ticketType.Price.ToString(CultureInfo.InvariantCulture));
            element.SetAttribute("quantity", ticketType.Quantity.ToString(CultureInfo.InvariantCulture));
        }

        return document;
    }

    /// <summary>Đọc thông tin chính. Chỉ gọi với tài liệu đã qua kiểm tra chữ ký; giá trị nào không đọc được thì để null.</summary>
    public static TicketConfigSummary Summarize(XmlDocument verified)
    {
        var namespaces = new XmlNamespaceManager(verified.NameTable);
        namespaces.AddNamespace("t", Namespace);

        XmlElement root = verified.DocumentElement!;
        XmlNode? eventElement = root.SelectSingleNode("t:event", namespaces);

        Guid? eventId = Guid.TryParse(eventElement?.Attributes?["id"]?.Value, out Guid parsedId) ? parsedId : null;
        DateTime? issuedAt = DateTime.TryParseExact(
            root.GetAttribute("issuedAt"), IssuedAtFormat, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime parsedDate)
            ? parsedDate
            : null;

        return new TicketConfigSummary
        {
            EventId = eventId,
            EventName = eventElement?.SelectSingleNode("t:name", namespaces)?.InnerText,
            IssuedAt = issuedAt
        };
    }

    private static XmlElement AddElement(XmlNode parent, string name, string? text = null)
    {
        XmlDocument document = parent.OwnerDocument!;
        XmlElement element = document.CreateElement(name, Namespace);

        if (text is not null)
        {
            element.InnerText = text;
        }

        parent.AppendChild(element);

        return element;
    }
}