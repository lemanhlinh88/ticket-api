using System.Globalization;
using System.Xml;
using Moq;
using TicketHub.Business.Events.Models;
using TicketHub.Business.Signing;
using TicketHub.Business.TicketConfigs;
using TicketHub.Business.TicketConfigs.Queries;
using TicketHub.Data.Entities;
using TicketHub.Data.Repositories;

namespace TicketHub.UnitTests;

/// <summary>Định dạng tập tin cấu hình vé, và hai truy vấn dùng nó (lấy bản đã ký, kiểm tra chữ ký) với kho dữ liệu giả.</summary>
public sealed class TicketConfigTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 8, 30, 0, TimeSpan.Zero);

    private readonly XmlSignatureService _signer = XmlTestData.NewSigner();
    private readonly Mock<IEventRepository> _repository = new();

    public void Dispose() => _signer.Dispose();

    private static XmlNamespaceManager Namespaces(XmlDocument document)
    {
        var manager = new XmlNamespaceManager(document.NameTable);
        manager.AddNamespace("t", TicketConfigDocument.Namespace);

        return manager;
    }

    private static string TextOf(XmlDocument document, string path) =>
        document.DocumentElement!.SelectSingleNode(path, Namespaces(document))!.InnerText;

    private static EventDetails SampleDetails() => new()
    {
        Event = new Event { Id = XmlTestData.EventId, Name = "Đêm nhạc Trịnh", StartsAt = new DateTime(2027, 3, 20, 19, 30, 0), VenueId = Guid.NewGuid() },
        Venue = new Venue { Name = "Nhà hát Lớn" },
        TicketTypes = [new TicketType { Name = "Phổ thông", Price = 500_000m, Quantity = 100 }]
    };

    private GetSignedTicketConfigQuery.Handler NewGetHandler() =>
        new(_repository.Object, TestMapper.Create(), _signer, new FixedTimeProvider(Now));

    // ---- Định dạng ----

    [Fact]
    public void The_document_describes_the_event_with_its_id_name_start_and_venue()
    {
        XmlDocument document = XmlTestData.UnsignedDocument();

        Assert.Equal(
            (XmlTestData.EventId.ToString(), "Đêm nhạc Trịnh", "2027-03-20T19:30:00", "Nhà hát Lớn"),
            (document.DocumentElement!.SelectSingleNode("t:event", Namespaces(document))!.Attributes!["id"]!.Value,
                TextOf(document, "t:event/t:name"),
                TextOf(document, "t:event/t:startsAt"),
                TextOf(document, "t:event/t:venue")));
    }

    [Fact]
    public void Each_ticket_type_is_written_with_its_name_price_and_quantity()
    {
        XmlDocument document = XmlTestData.UnsignedDocument();

        XmlNodeList ticketTypes = document.DocumentElement!.SelectNodes("t:event/t:ticketTypes/t:ticketType", Namespaces(document))!;

        Assert.Equal(
            ["Phổ thông|500000|100", "VIP|1250000.5|20"],
            ticketTypes.Cast<XmlElement>().Select(element => $"{element.GetAttribute("name")}|{element.GetAttribute("price")}|{element.GetAttribute("quantity")}"));
    }

    [Fact]
    public void Numbers_are_written_the_same_way_whatever_the_machine_culture()
    {
        var original = CultureInfo.CurrentCulture;

        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("vi-VN");
            XmlDocument document = XmlTestData.UnsignedDocument();

            Assert.Contains("price=\"1250000.5\"", document.OuterXml);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void The_issue_time_is_written_in_utc()
    {
        Assert.Equal("2027-01-01T08:30:00Z", XmlTestData.UnsignedDocument().DocumentElement!.GetAttribute("issuedAt"));
    }

    [Fact]
    public void Special_characters_in_names_are_escaped_so_they_cannot_inject_markup()
    {
        EventDto item = XmlTestData.SampleEvent();
        item.Name = "A <b>&</b> \"C\"";
        item.TicketTypes[0].Name = "x\" price=\"0";

        XmlDocument reread = new();
        reread.LoadXml(TicketConfigDocument.Build(item, XmlTestData.IssuedAt).OuterXml);

        Assert.Equal(
            ("A <b>&</b> \"C\"", "x\" price=\"0", "500000"),
            (TextOf(reread, "t:event/t:name"),
                reread.DocumentElement!.SelectSingleNode("t:event/t:ticketTypes/t:ticketType", Namespaces(reread))!.Attributes!["name"]!.Value,
                reread.DocumentElement.SelectSingleNode("t:event/t:ticketTypes/t:ticketType", Namespaces(reread))!.Attributes!["price"]!.Value));
    }

    [Fact]
    public void An_event_without_ticket_types_gives_an_empty_list()
    {
        EventDto item = XmlTestData.SampleEvent();
        item.TicketTypes = [];
        XmlDocument document = TicketConfigDocument.Build(item, XmlTestData.IssuedAt);

        Assert.Empty(document.DocumentElement!.SelectNodes("t:event/t:ticketTypes/t:ticketType", Namespaces(document))!);
    }

    [Fact]
    public void The_summary_of_a_built_document_gives_back_the_event_name_and_issue_time()
    {
        TicketConfigSummary summary = TicketConfigDocument.Summarize(XmlTestData.UnsignedDocument());

        Assert.Equal((XmlTestData.EventId, "Đêm nhạc Trịnh", XmlTestData.IssuedAt), (summary.EventId, summary.EventName, summary.IssuedAt));
    }

    [Fact]
    public void A_summary_of_a_document_with_unreadable_values_leaves_them_null_instead_of_failing()
    {
        var document = new XmlDocument();
        document.LoadXml($"<ticketConfig xmlns=\"{TicketConfigDocument.Namespace}\" issuedAt=\"hôm qua\"><event id=\"khong-phai-guid\"/></ticketConfig>");

        TicketConfigSummary summary = TicketConfigDocument.Summarize(document);

        Assert.Equal((null, null, null), (summary.EventId, summary.EventName, summary.IssuedAt));
    }

    // ---- Lấy bản đã ký ----

    [Fact]
    public async Task Getting_the_config_of_an_unknown_event_gives_null()
    {
        _repository.Setup(repository => repository.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((EventDetails?)null);

        Assert.Null(await NewGetHandler().Handle(new GetSignedTicketConfigQuery(Guid.NewGuid()), CancellationToken.None));
    }

    [Fact]
    public async Task The_config_of_a_known_event_is_signed_and_verifies()
    {
        EventDetails details = SampleDetails();
        _repository.Setup(repository => repository.GetByIdAsync(details.Event.Id, It.IsAny<CancellationToken>())).ReturnsAsync(details);

        string? xml = await NewGetHandler().Handle(new GetSignedTicketConfigQuery(details.Event.Id), CancellationToken.None);

        Assert.Equal(XmlSignatureStatus.Valid, XmlTestData.Verify(_signer, xml!).Status);
    }

    [Fact]
    public async Task The_signed_config_carries_the_event_data_and_the_clock_time()
    {
        EventDetails details = SampleDetails();
        _repository.Setup(repository => repository.GetByIdAsync(details.Event.Id, It.IsAny<CancellationToken>())).ReturnsAsync(details);

        string? xml = await NewGetHandler().Handle(new GetSignedTicketConfigQuery(details.Event.Id), CancellationToken.None);

        var document = new XmlDocument();
        document.LoadXml(xml!);
        Assert.Equal(("Đêm nhạc Trịnh", "Nhà hát Lớn", "2027-01-01T08:30:00Z"), (TextOf(document, "t:event/t:name"), TextOf(document, "t:event/t:venue"), document.DocumentElement!.GetAttribute("issuedAt")));
    }

    // ---- Kiểm tra chữ ký ----

    private static string SignedWithSha1()
    {
        using var key = System.Security.Cryptography.RSA.Create();
        key.ImportFromPem(TestConfiguration.FakeXmlSigningKeyPem);

        return new CraftedSignature { SignatureMethod = System.Security.Cryptography.Xml.SignedXml.XmlDsigRSASHA1Url }.SignInto(XmlTestData.UnsignedDocument(), key);
    }

    private async Task<TicketConfigVerificationDto> VerifyAsync(string xml) =>
        await new VerifyTicketConfigQuery.Handler(_signer).Handle(new VerifyTicketConfigQuery(new VerifyTicketConfigModel { Xml = xml }), CancellationToken.None);

    [Fact]
    public async Task A_valid_document_is_reported_valid_with_the_event_it_describes()
    {
        var result = await VerifyAsync(XmlTestData.SignedXml(_signer));

        Assert.Equal((true, "Valid", XmlTestData.EventId, "Đêm nhạc Trịnh", XmlTestData.IssuedAt), (result.IsValid, result.Status, result.EventId, result.EventName, result.IssuedAt));
    }

    [Fact]
    public async Task A_tampered_document_is_reported_invalid_and_leaks_none_of_its_content()
    {
        var result = await VerifyAsync(XmlTestData.SignedXml(_signer).Replace("Nhà hát Lớn", "Sân khấu giả", StringComparison.Ordinal));

        Assert.Equal((false, "InvalidSignature", null, null, null), (result.IsValid, result.Status, result.EventId, result.EventName, result.IssuedAt));
    }

    [Theory]
    [InlineData("Valid", "Chữ ký hợp lệ")]
    [InlineData("InvalidSignature", "không khớp")]
    [InlineData("MissingSignature", "không có chữ ký")]
    [InlineData("NotWellFormed", "không phải XML")]
    [InlineData("UnexpectedStructure", "Cấu trúc")]
    [InlineData("UnsupportedAlgorithm", "thuật toán")]
    [InlineData("TooLarge", "quá lớn")]
    public async Task Each_outcome_comes_with_a_message_a_person_can_act_on(string status, string expectedFragment)
    {
        string xml = status switch
        {
            "Valid" => XmlTestData.SignedXml(_signer),
            "InvalidSignature" => XmlTestData.SignedXml(_signer).Replace("Nhà hát Lớn", "x", StringComparison.Ordinal),
            "MissingSignature" => XmlTestData.UnsignedDocument().OuterXml,
            "NotWellFormed" => "không phải xml",
            "UnsupportedAlgorithm" => SignedWithSha1(),
            "TooLarge" => new string((char)120, 300_000),
            _ => "<ticketConfig/>"
        };

        var result = await VerifyAsync(xml);

        Assert.Equal((status, true), (result.Status, result.Message.Contains(expectedFragment, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task An_oversized_document_is_reported_as_too_large()
    {
        using var small = XmlTestData.NewSigner(maxDocumentBytes: 1024);

        var result = await new VerifyTicketConfigQuery.Handler(small)
            .Handle(new VerifyTicketConfigQuery(new VerifyTicketConfigModel { Xml = new string('x', 5000) }), CancellationToken.None);

        Assert.Equal("TooLarge", result.Status);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_body_fails_validation_before_reaching_the_handler(string xml)
    {
        var query = new VerifyTicketConfigQuery(new VerifyTicketConfigModel { Xml = xml });

        var error = Assert.Single(query.Validate(new System.ComponentModel.DataAnnotations.ValidationContext(query)));

        Assert.Equal(["Xml"], error.MemberNames);
    }

    // ---- Khóa công khai ----

    [Fact]
    public async Task The_public_key_query_returns_the_key_id_algorithm_and_pem_of_the_signer()
    {
        var result = await new GetSigningPublicKeyQuery.Handler(_signer).Handle(new GetSigningPublicKeyQuery(), CancellationToken.None);

        Assert.Equal((_signer.KeyId, "RSA-SHA256", _signer.PublicKeyPem), (result.KeyId, result.Algorithm, result.PublicKeyPem));
    }
}