using System.Security.Cryptography;
using System.Security.Cryptography.Xml;
using System.Xml;
using System.Xml.Linq;
using TicketHub.Business.Signing;
using TicketHub.Business.TicketConfigs;

namespace TicketHub.UnitTests;

/// <summary>
/// Ký và kiểm tra chữ ký XML. Nửa đầu là đường chạy tốt, nửa sau là các kiểu tấn công vào chữ ký XML (sửa nội dung, ký bằng khóa khác,
/// giấu chữ ký, thuật toán yếu, DOCTYPE) mà chỉ một dạng chữ ký đúng mới qua được.
/// </summary>
public sealed class XmlSignatureServiceTests : IDisposable
{
    private readonly XmlSignatureService _signer = XmlTestData.NewSigner();

    public void Dispose() => _signer.Dispose();

    private XmlSignatureStatus StatusOf(string xml) => XmlTestData.Verify(_signer, xml).Status;

    private string Signed() => XmlTestData.SignedXml(_signer);

    // ---- Đường chạy tốt ----

    [Fact]
    public void A_document_signed_by_the_service_verifies()
    {
        Assert.Equal(XmlSignatureStatus.Valid, StatusOf(Signed()));
    }

    [Fact]
    public void A_valid_result_carries_the_document_that_was_checked()
    {
        var result = XmlTestData.Verify(_signer, Signed());

        Assert.Equal(TicketConfigDocument.RootName, result.Document!.DocumentElement!.LocalName);
    }

    [Fact]
    public void An_invalid_result_carries_no_document_so_nobody_can_read_unverified_data_from_it()
    {
        var result = XmlTestData.Verify(_signer, Signed().Replace("Nhà hát Lớn", "Sân khấu giả", StringComparison.Ordinal));

        Assert.Null(result.Document);
    }

    [Fact]
    public void The_signature_is_a_single_enveloped_element_directly_under_the_root()
    {
        var document = new XmlDocument { PreserveWhitespace = true };
        document.LoadXml(Signed());

        Assert.Equal(document.DocumentElement, XmlTestData.SignatureOf(document).ParentNode);
    }

    [Fact]
    public void The_signature_names_the_key_that_made_it()
    {
        var document = new XmlDocument { PreserveWhitespace = true };
        document.LoadXml(Signed());

        Assert.Equal(_signer.KeyId, XmlTestData.SignatureOf(document).GetElementsByTagName("KeyName", SignedXml.XmlDsigNamespaceUrl)[0]!.InnerText);
    }

    [Fact]
    public void Signing_the_same_content_twice_gives_the_same_signature()
    {
        // RSA PKCS#1 v1.5 là tất định: cùng khóa và cùng nội dung thì cùng chữ ký (khác PSS có muối ngẫu nhiên).
        Assert.Equal(Signed(), Signed());
    }

    [Fact]
    public void A_different_serialization_of_the_same_content_still_verifies_because_the_signature_covers_the_canonical_form()
    {
        string reserialized = XDocument.Parse(Signed(), LoadOptions.PreserveWhitespace).ToString(SaveOptions.DisableFormatting);

        Assert.Equal(XmlSignatureStatus.Valid, StatusOf(reserialized));
    }

    [Fact]
    public async Task Many_requests_signing_and_verifying_at_once_all_get_valid_results()
    {
        var results = await Task.WhenAll(Enumerable.Range(0, 24).Select(_ => Task.Run(() => StatusOf(Signed()))));

        Assert.All(results, status => Assert.Equal(XmlSignatureStatus.Valid, status));
    }

    // ---- Khóa ----

    [Fact]
    public void The_public_key_pem_lets_an_outsider_verify_without_calling_the_api()
    {
        using var outsider = RSA.Create();
        outsider.ImportFromPem(_signer.PublicKeyPem);
        var document = new XmlDocument { PreserveWhitespace = true };
        document.LoadXml(Signed());
        var signedXml = new SignedXml(document);
        signedXml.LoadXml(XmlTestData.SignatureOf(document));

        Assert.True(signedXml.CheckSignature(outsider));
    }

    [Fact]
    public void The_public_key_pem_holds_only_public_material()
    {
        Assert.StartsWith("-----BEGIN PUBLIC KEY-----", _signer.PublicKeyPem);
    }

    [Fact]
    public void The_key_id_is_sixteen_lowercase_hex_characters()
    {
        Assert.Matches("^[0-9a-f]{16}$", _signer.KeyId);
    }

    [Fact]
    public void The_same_key_always_gets_the_same_key_id()
    {
        using var again = XmlTestData.NewSigner();

        Assert.Equal(_signer.KeyId, again.KeyId);
    }

    [Fact]
    public void A_different_key_gets_a_different_key_id()
    {
        using var other = XmlTestData.NewSigner(TestConfiguration.NewRsaPrivateKeyPem(2048));

        Assert.NotEqual(_signer.KeyId, other.KeyId);
    }

    [Fact]
    public void A_document_signed_with_another_service_key_does_not_verify()
    {
        using var other = XmlTestData.NewSigner(TestConfiguration.NewRsaPrivateKeyPem(2048));

        Assert.Equal(XmlSignatureStatus.InvalidSignature, StatusOf(XmlTestData.SignedXml(other)));
    }

    // ---- Sửa nội dung sau khi ký ----

    [Theory]
    [InlineData("Nhà hát Lớn", "Sân vận động")]
    [InlineData("price=\"500000\"", "price=\"1\"")]
    [InlineData("quantity=\"100\"", "quantity=\"99999\"")]
    [InlineData("Đêm nhạc Trịnh", "Đêm nhạc khác")]
    [InlineData("2027-03-20T19:30:00", "2027-03-21T19:30:00")]
    [InlineData("issuedAt=\"2027-01-01T08:30:00Z\"", "issuedAt=\"2028-01-01T08:30:00Z\"")]
    public void Changing_any_signed_value_breaks_the_signature(string original, string replacement)
    {
        string signed = Signed();
        Assert.Contains(original, signed);

        Assert.Equal(XmlSignatureStatus.InvalidSignature, StatusOf(signed.Replace(original, replacement, StringComparison.Ordinal)));
    }

    [Fact]
    public void Adding_a_ticket_type_breaks_the_signature()
    {
        string tampered = XmlTestData.Edit(Signed(), document =>
        {
            XmlNode ticketTypes = document.GetElementsByTagName("ticketTypes", TicketConfigDocument.Namespace)[0]!;
            XmlElement extra = document.CreateElement("ticketType", TicketConfigDocument.Namespace);
            extra.SetAttribute("name", "Miễn phí");
            extra.SetAttribute("price", "0");
            extra.SetAttribute("quantity", "1000000");
            ticketTypes.AppendChild(extra);
        });

        Assert.Equal(XmlSignatureStatus.InvalidSignature, StatusOf(tampered));
    }

    [Fact]
    public void Removing_a_ticket_type_breaks_the_signature()
    {
        string tampered = XmlTestData.Edit(Signed(), document =>
        {
            XmlNode first = document.GetElementsByTagName("ticketType", TicketConfigDocument.Namespace)[0]!;
            first.ParentNode!.RemoveChild(first);
        });

        Assert.Equal(XmlSignatureStatus.InvalidSignature, StatusOf(tampered));
    }

    [Fact]
    public void Adding_an_attribute_to_a_signed_element_breaks_the_signature()
    {
        string tampered = Signed().Replace("<name>", "<name xmlns:x=\"urn:x\" x:y=\"1\">", StringComparison.Ordinal);

        Assert.Equal(XmlSignatureStatus.InvalidSignature, StatusOf(tampered));
    }

    [Fact]
    public void Pretty_printing_a_signed_document_adds_whitespace_and_breaks_the_signature()
    {
        string pretty = XDocument.Parse(Signed()).ToString();

        Assert.Equal(XmlSignatureStatus.InvalidSignature, StatusOf(pretty));
    }

    [Fact]
    public void A_signature_value_that_is_not_base64_is_rejected_without_an_exception()
    {
        string broken = XmlTestData.Edit(Signed(), document =>
            XmlTestData.SignatureOf(document).GetElementsByTagName("SignatureValue", SignedXml.XmlDsigNamespaceUrl)[0]!.InnerText = "!!!không-phải-base64!!!");

        Assert.False(XmlTestData.Verify(_signer, broken).IsValid);
    }

    [Fact]
    public void A_truncated_signature_value_does_not_verify()
    {
        string broken = XmlTestData.Edit(Signed(), document =>
        {
            XmlNode value = XmlTestData.SignatureOf(document).GetElementsByTagName("SignatureValue", SignedXml.XmlDsigNamespaceUrl)[0]!;
            value.InnerText = value.InnerText[..40];
        });

        Assert.False(XmlTestData.Verify(_signer, broken).IsValid);
    }

    // ---- Ký bằng khóa của kẻ tấn công ----

    [Fact]
    public void A_forged_document_signed_with_the_attackers_own_key_is_rejected_even_when_it_carries_that_key()
    {
        using var attacker = RSA.Create(2048);
        var forged = new CraftedSignature { EmbedPublicKey = true, ClaimedKeyName = _signer.KeyId }
            .SignInto(XmlTestData.UnsignedDocument(), attacker);

        Assert.Equal(XmlSignatureStatus.InvalidSignature, StatusOf(forged));
    }

    [Fact]
    public void A_naive_check_that_trusts_the_embedded_key_would_accept_that_same_forgery()
    {
        // Lý do máy chủ chỉ dùng khóa của chính nó: nếu tin khóa nằm trong tài liệu, kẻ tấn công ký bằng khóa tự sinh và đính kèm khóa đó là qua.
        using var attacker = RSA.Create(2048);
        string forged = new CraftedSignature { EmbedPublicKey = true }.SignInto(XmlTestData.UnsignedDocument(), attacker);
        var document = new XmlDocument { PreserveWhitespace = true };
        document.LoadXml(forged);
        var naive = new SignedXml(document);
        naive.LoadXml(XmlTestData.SignatureOf(document));

        Assert.True(naive.CheckSignature());
    }

    // ---- Cấu trúc chữ ký ----

    [Fact]
    public void A_document_without_a_signature_is_reported_as_missing_one()
    {
        Assert.Equal(XmlSignatureStatus.MissingSignature, StatusOf(XmlTestData.UnsignedDocument().OuterXml));
    }

    [Fact]
    public void Removing_the_signature_from_a_signed_document_is_reported_as_missing_one()
    {
        string stripped = XmlTestData.Edit(Signed(), document =>
        {
            XmlElement signature = XmlTestData.SignatureOf(document);
            signature.ParentNode!.RemoveChild(signature);
        });

        Assert.Equal(XmlSignatureStatus.MissingSignature, StatusOf(stripped));
    }

    [Fact]
    public void Two_signatures_are_rejected()
    {
        string doubled = XmlTestData.Edit(Signed(), document =>
        {
            XmlElement signature = XmlTestData.SignatureOf(document);
            document.DocumentElement!.AppendChild(signature.CloneNode(deep: true));
        });

        Assert.Equal(XmlSignatureStatus.UnexpectedStructure, StatusOf(doubled));
    }

    [Fact]
    public void A_signature_moved_away_from_the_root_is_rejected_to_block_signature_wrapping()
    {
        string wrapped = XmlTestData.Edit(Signed(), document =>
        {
            XmlElement signature = XmlTestData.SignatureOf(document);
            document.DocumentElement!.RemoveChild(signature);
            document.GetElementsByTagName("event", TicketConfigDocument.Namespace)[0]!.AppendChild(signature);
        });

        Assert.Equal(XmlSignatureStatus.UnexpectedStructure, StatusOf(wrapped));
    }

    [Fact]
    public void A_signature_that_covers_only_one_element_is_rejected_because_the_rest_could_be_changed()
    {
        // Thư viện sẽ chấp nhận chữ ký này nếu hỏi "chữ ký có đúng không"; sự nguy hiểm là phần ngoài #phần-được-ký sửa thoải mái.
        XmlDocument document = XmlTestData.UnsignedDocument();
        XmlElement eventElement = (XmlElement)document.GetElementsByTagName("event", TicketConfigDocument.Namespace)[0]!;
        eventElement.SetAttribute("Id", "phan-duoc-ky");
        using var key = RSA.Create(2048);
        string partial = new CraftedSignature { ReferenceUri = "#phan-duoc-ky", Enveloped = false, FinalTransform = null }.SignInto(document, key);

        Assert.Equal(XmlSignatureStatus.UnexpectedStructure, StatusOf(partial));
    }

    [Fact]
    public void Two_references_are_rejected()
    {
        using var key = RSA.Create(2048);
        string doubled = new CraftedSignature { ReferenceCount = 2 }.SignInto(XmlTestData.UnsignedDocument(), key);

        Assert.Equal(XmlSignatureStatus.UnexpectedStructure, StatusOf(doubled));
    }

    // ---- Thuật toán ngoài danh sách ----

    [Fact]
    public void A_sha1_signature_is_rejected_even_when_it_was_made_with_the_right_key()
    {
        using var key = RSA.Create();
        key.ImportFromPem(TestConfiguration.FakeXmlSigningKeyPem);
        string weak = new CraftedSignature { SignatureMethod = SignedXml.XmlDsigRSASHA1Url }.SignInto(XmlTestData.UnsignedDocument(), key);

        Assert.Equal(XmlSignatureStatus.UnsupportedAlgorithm, StatusOf(weak));
    }

    [Fact]
    public void A_sha1_digest_is_rejected_even_when_it_was_made_with_the_right_key()
    {
        using var key = RSA.Create();
        key.ImportFromPem(TestConfiguration.FakeXmlSigningKeyPem);
        string weak = new CraftedSignature { DigestMethod = SignedXml.XmlDsigSHA1Url }.SignInto(XmlTestData.UnsignedDocument(), key);

        Assert.Equal(XmlSignatureStatus.UnsupportedAlgorithm, StatusOf(weak));
    }

    [Fact]
    public void Exclusive_canonicalization_is_rejected_because_it_is_not_the_form_the_service_signs()
    {
        using var key = RSA.Create();
        key.ImportFromPem(TestConfiguration.FakeXmlSigningKeyPem);
        string other = new CraftedSignature { CanonicalizationMethod = SignedXml.XmlDsigExcC14NTransformUrl }.SignInto(XmlTestData.UnsignedDocument(), key);

        Assert.Equal(XmlSignatureStatus.UnsupportedAlgorithm, StatusOf(other));
    }

    [Fact]
    public void Canonicalization_with_comments_is_rejected_even_though_it_derives_from_the_plain_one()
    {
        using var key = RSA.Create();
        key.ImportFromPem(TestConfiguration.FakeXmlSigningKeyPem);
        string other = new CraftedSignature { FinalTransform = new XmlDsigC14NWithCommentsTransform() }.SignInto(XmlTestData.UnsignedDocument(), key);

        Assert.Equal(XmlSignatureStatus.UnsupportedAlgorithm, StatusOf(other));
    }

    [Fact]
    public void A_signature_without_the_enveloped_transform_is_rejected()
    {
        using var key = RSA.Create();
        key.ImportFromPem(TestConfiguration.FakeXmlSigningKeyPem);
        XmlDocument document = XmlTestData.UnsignedDocument();
        string other = new CraftedSignature { Enveloped = false }.SignInto(document, key);

        Assert.Equal(XmlSignatureStatus.UnsupportedAlgorithm, StatusOf(other));
    }

    [Fact]
    public void An_extra_xpath_transform_is_rejected_because_it_can_hide_parts_of_the_document_from_the_signature()
    {
        using var key = RSA.Create();
        key.ImportFromPem(TestConfiguration.FakeXmlSigningKeyPem);
        var xpath = new XmlDsigXPathTransform();
        var filter = new XmlDocument();
        filter.LoadXml("<XPath xmlns=\"http://www.w3.org/2000/09/xmldsig#\">not(ancestor-or-self::*[local-name()='venue'])</XPath>");
        xpath.LoadInnerXml(filter.ChildNodes);
        string other = new CraftedSignature { FinalTransform = xpath }.SignInto(XmlTestData.UnsignedDocument(), key);

        Assert.Equal(XmlSignatureStatus.UnsupportedAlgorithm, StatusOf(other));
    }

    // ---- Tài liệu đầu vào độc hại ----

    [Theory]
    [InlineData("")]
    [InlineData("khong phai xml")]
    [InlineData("<ticketConfig")]
    [InlineData("<a></b>")]
    public void Text_that_is_not_well_formed_xml_is_reported_as_such(string xml)
    {
        Assert.Equal(XmlSignatureStatus.NotWellFormed, StatusOf(xml));
    }

    [Fact]
    public void A_doctype_with_an_external_entity_is_refused_before_anything_is_resolved()
    {
        string xxe = "<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY xxe SYSTEM \"file:///C:/Windows/win.ini\">]>"
            + $"<ticketConfig xmlns=\"{TicketConfigDocument.Namespace}\">&xxe;</ticketConfig>";

        Assert.Equal(XmlSignatureStatus.NotWellFormed, StatusOf(xxe));
    }

    [Fact]
    public void A_billion_laughs_document_is_refused_quickly_without_expanding()
    {
        string bomb = "<?xml version=\"1.0\"?><!DOCTYPE lolz ["
            + "<!ENTITY a \"aaaaaaaaaa\"><!ENTITY b \"&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;\"><!ENTITY c \"&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;\">"
            + "<!ENTITY d \"&c;&c;&c;&c;&c;&c;&c;&c;&c;&c;\"><!ENTITY e \"&d;&d;&d;&d;&d;&d;&d;&d;&d;&d;\">]>"
            + $"<ticketConfig xmlns=\"{TicketConfigDocument.Namespace}\">&e;</ticketConfig>";

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var status = StatusOf(bomb);
        stopwatch.Stop();

        Assert.Equal((XmlSignatureStatus.NotWellFormed, true), (status, stopwatch.Elapsed < TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public void A_signed_document_with_a_doctype_added_afterwards_is_refused()
    {
        string withDoctype = Signed().Replace("?><ticketConfig", "?><!DOCTYPE ticketConfig []><ticketConfig", StringComparison.Ordinal);

        Assert.Equal(XmlSignatureStatus.NotWellFormed, StatusOf(withDoctype));
    }

    [Fact]
    public void A_document_larger_than_the_limit_is_refused_before_it_is_parsed()
    {
        using var small = XmlTestData.NewSigner(maxDocumentBytes: 1024);
        string big = $"<ticketConfig xmlns=\"{TicketConfigDocument.Namespace}\">{new string('x', 2000)}</ticketConfig>";

        Assert.Equal(XmlSignatureStatus.TooLarge, XmlTestData.Verify(small, big).Status);
    }

    [Fact]
    public void The_size_limit_counts_bytes_not_characters()
    {
        using var small = XmlTestData.NewSigner(maxDocumentBytes: 1024);
        string multibyte = $"<ticketConfig xmlns=\"{TicketConfigDocument.Namespace}\">{new string('ệ', 400)}</ticketConfig>";

        Assert.Equal(XmlSignatureStatus.TooLarge, XmlTestData.Verify(small, multibyte).Status);
    }

    [Theory]
    [InlineData("<khac xmlns=\"urn:tickethub:ticket-config:1\"/>")]
    [InlineData("<ticketConfig xmlns=\"urn:khac\"/>")]
    [InlineData("<ticketConfig/>")]
    public void A_root_other_than_the_expected_one_is_rejected(string xml)
    {
        Assert.Equal(XmlSignatureStatus.UnexpectedStructure, StatusOf(xml));
    }

    [Fact]
    public void A_signed_document_of_another_kind_is_rejected_when_a_different_root_is_expected()
    {
        var result = _signer.Verify(Signed(), "invoice", "urn:khac");

        Assert.Equal(XmlSignatureStatus.UnexpectedStructure, result.Status);
    }

    [Fact]
    public void Verify_rejects_a_null_document()
    {
        Assert.Throws<ArgumentNullException>(() => _signer.Verify(null!, "a", "b"));
    }

    [Fact]
    public void Sign_rejects_a_null_document()
    {
        Assert.Throws<ArgumentNullException>(() => _signer.Sign(null!));
    }
}