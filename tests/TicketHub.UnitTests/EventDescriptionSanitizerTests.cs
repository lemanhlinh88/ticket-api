using System.Diagnostics;
using TicketHub.Business.Events;

namespace TicketHub.UnitTests;

/// <summary>
/// Bộ lọc HTML của mô tả sự kiện (B10, phòng chống XSS). Hai nhóm test: payload tấn công không được còn sót thứ chạy được,
/// và nội dung hợp lệ phải giữ nguyên (lọc quá tay làm hỏng mô tả cũng là lỗi).
/// </summary>
public class EventDescriptionSanitizerTests
{
    private readonly EventDescriptionSanitizer _sanitizer = new();

    // ---- Payload tấn công: phần nguy hiểm không được còn trong kết quả ----

    [Theory]
    [InlineData("<script>alert(1)</script><p>x</p>", "script")]
    [InlineData("<p>x</p><script>alert(1)</script>", "alert")]
    [InlineData("<SCRIPT SRC=//evil.example/x.js></SCRIPT>", "script")]
    [InlineData("<scr<script>ipt>alert(1)</scr</script>ipt>", "<script")]
    [InlineData("<img src=x onerror=alert(1)>", "onerror")]
    [InlineData("<img src=\"https://ok.example/a.png\" onload=\"alert(1)\">", "onload")]
    [InlineData("<p onclick=\"alert(1)\">x</p>", "onclick")]
    [InlineData("<p onmouseover=alert(1)>x</p>", "onmouseover")]
    [InlineData("<a href=\"javascript:alert(1)\">x</a>", "javascript")]
    [InlineData("<a href=\" JaVaScRiPt:alert(1)\">x</a>", "script:")]
    [InlineData("<a href=\"jav&#x09;ascript:alert(1)\">x</a>", "alert")]
    [InlineData("<a href=\"&#106;avascript:alert(1)\">x</a>", "alert")]
    [InlineData("<a href=\"vbscript:msgbox(1)\">x</a>", "vbscript")]
    [InlineData("<a href=\"data:text/html;base64,PHNjcmlwdD5hbGVydCgxKTwvc2NyaXB0Pg==\">x</a>", "data:")]
    [InlineData("<img src=\"javascript:alert(1)\">", "javascript")]
    [InlineData("<img src=\"data:image/svg+xml;base64,PHN2ZyBvbmxvYWQ9YWxlcnQoMSk+\">", "data:")]
    [InlineData("<iframe src=\"https://evil.example\"></iframe>", "iframe")]
    [InlineData("<iframe srcdoc=\"<script>alert(1)</script>\"></iframe>", "alert")]
    [InlineData("<svg onload=alert(1)><circle/></svg>", "svg")]
    [InlineData("<svg><script>alert(1)</script></svg>", "alert")]
    [InlineData("<math><mi xlink:href=\"javascript:alert(1)\">x</mi></math>", "javascript")]
    [InlineData("<p style=\"background:url(javascript:alert(1))\">x</p>", "style")]
    [InlineData("<style>p{background:url(javascript:alert(1))}</style><p>x</p>", "javascript")]
    [InlineData("<p style=\"position:fixed;top:0;left:0;width:100%;height:100%\">x</p>", "position")]
    [InlineData("<object data=\"https://evil.example/x.swf\"></object>", "object")]
    [InlineData("<embed src=\"https://evil.example/x.swf\">", "embed")]
    [InlineData("<form action=\"https://evil.example\"><input name=password></form>", "form")]
    [InlineData("<form action=\"https://evil.example\"><input name=password></form>", "input")]
    [InlineData("<button onclick=alert(1)>x</button>", "button")]
    [InlineData("<link rel=stylesheet href=\"https://evil.example/x.css\">", "link")]
    [InlineData("<meta http-equiv=\"refresh\" content=\"0;url=https://evil.example\">", "meta")]
    [InlineData("<base href=\"https://evil.example/\">", "base")]
    [InlineData("<noscript><p title=\"</noscript><img src=x onerror=alert(1)>\">", "onerror")]
    [InlineData("<math><mtext><table><mglyph><style><!--</style><img title=\"--&gt;&lt;/mglyph&gt;&lt;img &Tab;src=1 onerror=alert(1)&gt;\">", "onerror")]
    [InlineData("<template><script>alert(1)</script></template>", "alert")]
    [InlineData("<textarea><script>alert(1)</script></textarea>", "alert")]
    [InlineData("<p class=\"x\" id=\"y\" data-evil=\"1\">x</p>", "data-evil")]
    [InlineData("<p class=\"x\" id=\"y\">x</p>", "class")]
    [InlineData("<a href=\"https://ok.example\" target=\"_blank\">x</a>", "target")]
    public void Dangerous_markup_does_not_survive(string input, string mustNotContain)
    {
        string result = _sanitizer.Sanitize(input);

        Assert.DoesNotContain(mustNotContain, result, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_script_is_dropped_together_with_its_text_while_the_rest_is_kept()
    {
        string result = _sanitizer.Sanitize("<script>alert(1)</script><p>Giữ lại</p>");

        Assert.Equal("<p>Giữ lại</p>", result);
    }

    [Fact]
    public void Text_that_looks_like_markup_but_is_only_text_comes_back_encoded()
    {
        string result = _sanitizer.Sanitize("1 < 2 && 3 > 2");

        Assert.Equal("1 &lt; 2 &amp;&amp; 3 &gt; 2", result);
    }

    // ---- Nội dung hợp lệ giữ nguyên ----

    [Theory]
    [InlineData("<p>Xin <strong>chào</strong> và <em>chúc</em> vui</p>")]
    [InlineData("<h2>Chương trình</h2><p>Nội dung</p>")]
    [InlineData("<ul><li>Một</li><li>Hai</li></ul>")]
    [InlineData("<ol><li>Một</li><li>Hai</li></ol>")]
    [InlineData("<blockquote>Trích dẫn</blockquote>")]
    [InlineData("<p>Dòng một<br>Dòng hai</p>")]
    [InlineData("<table><thead><tr><th>Giờ</th><th>Phiên</th></tr></thead><tbody><tr><td>8:30</td><td colspan=\"1\">Khai mạc</td></tr></tbody></table>")]
    [InlineData("<img src=\"https://tickethub.example/anh.png\" alt=\"Sân khấu\" width=\"600\" height=\"300\">")]
    [InlineData("<img src=\"/uploads/anh.png\" alt=\"Ảnh tải lên\">")]
    [InlineData("<p>Đêm nhạc Trịnh Công Sơn: ca khúc “Diễm xưa” — ❤️</p>")]
    public void Ordinary_formatting_is_kept_exactly(string input)
    {
        Assert.Equal(input, _sanitizer.Sanitize(input));
    }

    [Theory]
    [InlineData("<a href=\"https://tickethub.example/su-kien\">Xem thêm</a>", "<a href=\"https://tickethub.example/su-kien\" rel=\"noopener noreferrer\">Xem thêm</a>")]
    [InlineData("<a href=\"http://tickethub.example\">Xem thêm</a>", "<a href=\"http://tickethub.example\" rel=\"noopener noreferrer\">Xem thêm</a>")]
    [InlineData("<a href=\"mailto:ban-to-chuc@example.com\">Liên hệ</a>", "<a href=\"mailto:ban-to-chuc@example.com\" rel=\"noopener noreferrer\">Liên hệ</a>")]
    [InlineData("<a href=\"/events/1\">Trong trang</a>", "<a href=\"/events/1\" rel=\"noopener noreferrer\">Trong trang</a>")]
    [InlineData("<a href=\"https://ok.example\" rel=\"opener\">x</a>", "<a href=\"https://ok.example\" rel=\"noopener noreferrer\">x</a>")]
    public void Safe_links_are_kept_and_made_safe_to_open(string input, string expected)
    {
        Assert.Equal(expected, _sanitizer.Sanitize(input));
    }

    [Fact]
    public void A_link_without_href_gets_no_rel_attribute()
    {
        string result = _sanitizer.Sanitize("<a name=\"neo\">x</a>");

        Assert.DoesNotContain("rel=", result);
    }

    // ---- Đầu vào rỗng ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\r\n\t")]
    public void Blank_input_gives_an_empty_string(string? input)
    {
        Assert.Equal(string.Empty, _sanitizer.Sanitize(input));
    }

    // ---- Tính chất chung ----

    [Theory]
    [InlineData("<script>alert(1)</script><p>x</p>")]
    [InlineData("<a href=\"https://ok.example\" onclick=\"x()\">x</a>")]
    [InlineData("<p>1 < 2</p>")]
    [InlineData("<scr<script>ipt>alert(1)</scr</script>ipt>")]
    [InlineData("<math><mtext><table><mglyph><style><!--</style><img title=\"--&gt;&lt;/mglyph&gt;&lt;img &Tab;src=1 onerror=alert(1)&gt;\">")]
    [InlineData("<div><span>chữ dán từ Word</span></div>")]
    public void Sanitizing_the_result_again_changes_nothing(string input)
    {
        string once = _sanitizer.Sanitize(input);

        Assert.Equal(once, _sanitizer.Sanitize(once));
    }

    [Fact]
    public void Wrapper_tags_without_attributes_keep_their_text()
    {
        string result = _sanitizer.Sanitize("<div><span>Chữ dán từ nơi khác</span></div>");

        Assert.Contains("Chữ dán từ nơi khác", result);
    }

    [Fact]
    public void Input_at_the_size_limit_made_of_deeply_nested_tags_is_handled_quickly()
    {
        string nested = string.Concat(Enumerable.Repeat("<div>", 4_000));
        var stopwatch = Stopwatch.StartNew();

        string result = _sanitizer.Sanitize(nested);

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"mất {stopwatch.Elapsed}");
        Assert.DoesNotContain("<script", result, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Many_callers_at_once_each_get_their_own_correct_result()
    {
        string[] inputs = Enumerable.Range(0, 200).Select(i => $"<p>{i}</p><script>alert({i})</script>").ToArray();

        string[] results = inputs.AsParallel().AsOrdered().Select(_sanitizer.Sanitize).ToArray();

        Assert.Equal(inputs.Select((_, i) => $"<p>{i}</p>"), results);
    }
}