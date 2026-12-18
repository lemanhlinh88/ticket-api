using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AutoMapper;
using Ganss.Xss;
using TicketHub.Business.Events.Models;
using TicketHub.Data.Repositories;

namespace TicketHub.Business.Events;

/// <summary>
/// Lọc HTML của mô tả sự kiện (B10, phòng chống XSS): giữ lại phần định dạng văn bản an toàn, bỏ mọi thứ có thể chạy mã.
/// Mô tả do người dùng (Ban tổ chức) nhập rồi hiển thị cho mọi khách, nên một đoạn <c>&lt;script&gt;</c> lọt vào là chạy trên trình duyệt của tất cả người xem.
/// </summary>
public interface IDescriptionSanitizer
{
    /// <summary>Trả về HTML đã lọc. Null hoặc trống thì trả chuỗi rỗng. Gọi lại trên kết quả cho đúng kết quả đó (idempotent).</summary>
    string Sanitize(string? html);
}

/// <summary>
/// Danh sách trắng (allow list): chỉ thẻ, thuộc tính và giao thức nằm trong danh sách mới được giữ, mọi thứ khác bị bỏ.
/// Dùng danh sách trắng chứ không dùng danh sách đen vì không ai liệt kê hết được các cách chạy mã trong HTML.
/// </summary>
public class EventDescriptionSanitizer : IDescriptionSanitizer
{
    /// <summary>Thẻ định dạng văn bản mà một trình soạn thảo rich text thường sinh ra (heading, đoạn, danh sách, liên kết, ảnh, bảng, trích dẫn, mã).</summary>
    private static readonly string[] AllowedTags =
    [
        "p", "br", "hr", "h2", "h3", "h4", "strong", "b", "em", "i", "u", "s", "sub", "sup", "code", "pre", "blockquote",
        "ul", "ol", "li", "a", "img", "figure", "figcaption", "table", "thead", "tbody", "tr", "th", "td",
        // div và span không mang ý nghĩa gì khi đã bỏ hết thuộc tính; cho phép để văn bản dán từ Word hay trang web không mất chữ.
        "div", "span"
    ];

    /// <summary>Không có style, class, id, on* và data-*: các thuộc tính này không cần cho nội dung mô tả và là đường quen thuộc để chèn mã hoặc giả mạo giao diện.</summary>
    private static readonly string[] AllowedAttributes = ["href", "src", "alt", "title", "width", "height", "colspan", "rowspan"];

    /// <summary>Chỉ http, https và mailto. <c>javascript:</c>, <c>data:</c>, <c>vbscript:</c> bị loại; đường dẫn tương đối vẫn được giữ.</summary>
    private static readonly string[] AllowedSchemes = ["http", "https", "mailto"];

    private const string SafeLinkRel = "noopener noreferrer";

    public string Sanitize(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return string.Empty;
        }

        // Tạo mới mỗi lần gọi: HtmlSanitizer cho phép đổi cấu hình khi đang dùng nên không chia sẻ một thể hiện giữa các luồng.
        // Tạo sự kiện hay sửa mô tả ít khi xảy ra nên chi phí dựng bộ lọc không đáng kể.
        HtmlSanitizer sanitizer = Create();

        return sanitizer.Sanitize(html).Trim();
    }

    private static HtmlSanitizer Create()
    {
        // KeepChildNodes = false (mặc định): thẻ không có trong danh sách bị bỏ cùng nội dung bên trong. Nhờ vậy nội dung của script, style, iframe,
        // svg, noscript, template... không sót lại thành chữ; thẻ lạ hiếm gặp thì mất chữ, đổi lại không có đường nào lọt qua.
        var sanitizer = new HtmlSanitizer
        {
            KeepChildNodes = false,
            AllowDataAttributes = false
        };

        Replace(sanitizer.AllowedTags, AllowedTags);
        Replace(sanitizer.AllowedAttributes, AllowedAttributes);
        Replace(sanitizer.AllowedSchemes, AllowedSchemes);
        sanitizer.AllowedCssProperties.Clear();
        sanitizer.AllowedClasses.Clear();
        sanitizer.AllowedAtRules.Clear();

        sanitizer.PostProcessNode += (_, processed) =>
        {
            // Liên kết mở ra trang khác không được nhận quyền điều khiển trang này (window.opener) và không gửi Referer.
            if (processed.Node is IHtmlAnchorElement anchor && anchor.HasAttribute("href"))
            {
                anchor.SetAttribute("rel", SafeLinkRel);
            }
        };

        return sanitizer;
    }

    private static void Replace(ISet<string> target, IEnumerable<string> values)
    {
        target.Clear();

        foreach (string value in values)
        {
            target.Add(value);
        }
    }
}

/// <summary>
/// Bước cuối khi map model của client vào <see cref="EventDetails"/>: lọc mô tả. Đặt trong cấu hình map nên mọi con đường tạo hoặc sửa sự kiện
/// đều đi qua đây, không thể quên. <see cref="SaveEventModel.Description"/> là null thì giữ nguyên mô tả hiện có (client cũ không biết trường này).
/// </summary>
public class SanitizeDescriptionAction(IDescriptionSanitizer sanitizer) : IMappingAction<SaveEventModel, EventDetails>
{
    public void Process(SaveEventModel source, EventDetails destination, ResolutionContext context)
    {
        if (source.Description is null)
        {
            return;
        }

        destination.Event.Description = sanitizer.Sanitize(source.Description);
    }
}