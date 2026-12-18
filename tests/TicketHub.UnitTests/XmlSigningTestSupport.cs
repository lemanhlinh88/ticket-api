using System.Security.Cryptography;
using System.Security.Cryptography.Xml;
using System.Xml;
using Microsoft.Extensions.Options;
using TicketHub.Business.Events.Models;
using TicketHub.Business.Signing;
using TicketHub.Business.TicketConfigs;

namespace TicketHub.UnitTests;

/// <summary>Dựng dữ liệu mẫu và các chữ ký "bất thường" để thử cách kiểm tra chữ ký XML chống lại từng kiểu tấn công.</summary>
internal static class XmlTestData
{
    public static readonly Guid EventId = Guid.Parse("11111111-2222-3333-4444-555555555555");
    public static readonly DateTime IssuedAt = new(2027, 1, 1, 8, 30, 0, DateTimeKind.Utc);

    public static EventDto SampleEvent() => new()
    {
        Id = EventId,
        Name = "Đêm nhạc Trịnh",
        StartsAt = new DateTime(2027, 3, 20, 19, 30, 0),
        Venue = "Nhà hát Lớn",
        Price = 500_000m,
        TicketTypes =
        [
            new TicketTypeDto { Id = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"), Name = "Phổ thông", Price = 500_000m, Quantity = 100 },
            new TicketTypeDto { Id = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002"), Name = "VIP", Price = 1_250_000.5m, Quantity = 20 }
        ]
    };

    public static XmlDocument UnsignedDocument() => TicketConfigDocument.Build(SampleEvent(), IssuedAt);

    public static XmlSignatureService NewSigner(string? pem = null, int? maxDocumentBytes = null)
    {
        var options = new XmlSigningOptions { PrivateKeyPem = pem ?? TestConfiguration.FakeXmlSigningKeyPem };

        if (maxDocumentBytes is not null)
        {
            options.MaxDocumentBytes = maxDocumentBytes.Value;
        }

        return new XmlSignatureService(Options.Create(options));
    }

    public static string SignedXml(IXmlSignatureService signer)
    {
        XmlDocument document = UnsignedDocument();
        signer.Sign(document);

        return document.OuterXml;
    }

    public static XmlSignatureVerification Verify(IXmlSignatureService signer, string xml) =>
        signer.Verify(xml, TicketConfigDocument.RootName, TicketConfigDocument.Namespace);

    /// <summary>Tải chuỗi XML (giữ khoảng trắng), cho <paramref name="change"/> sửa, rồi viết lại thành chuỗi.</summary>
    public static string Edit(string xml, Action<XmlDocument> change)
    {
        var document = new XmlDocument { PreserveWhitespace = true };
        document.LoadXml(xml);
        change(document);

        return document.OuterXml;
    }

    public static XmlElement SignatureOf(XmlDocument document) =>
        (XmlElement)document.GetElementsByTagName("Signature", System.Security.Cryptography.Xml.SignedXml.XmlDsigNamespaceUrl)[0]!;
}

/// <summary>Tự ký một tài liệu theo cách chủ ý khác dạng chuẩn của <see cref="XmlSignatureService"/>, như một kẻ tấn công sẽ làm.</summary>
internal sealed class CraftedSignature
{
    public string SignatureMethod { get; init; } = SignedXml.XmlDsigRSASHA256Url;
    public string CanonicalizationMethod { get; init; } = SignedXml.XmlDsigC14NTransformUrl;
    public string DigestMethod { get; init; } = SignedXml.XmlDsigSHA256Url;
    public string ReferenceUri { get; init; } = string.Empty;
    public bool Enveloped { get; init; } = true;
    public Transform? FinalTransform { get; init; } = new XmlDsigC14NTransform();
    public bool EmbedPublicKey { get; init; }
    public string? ClaimedKeyName { get; init; }
    public int ReferenceCount { get; init; } = 1;

    /// <summary>Ký rồi gắn Signature vào phần tử gốc của <paramref name="document"/>, trả về chuỗi XML.</summary>
    public string SignInto(XmlDocument document, RSA key)
    {
        var signedXml = new SignedXml(document) { SigningKey = key };
        signedXml.SignedInfo!.SignatureMethod = SignatureMethod;
        signedXml.SignedInfo.CanonicalizationMethod = CanonicalizationMethod;

        for (int index = 0; index < ReferenceCount; index++)
        {
            var reference = new Reference(ReferenceUri) { DigestMethod = DigestMethod };

            if (Enveloped)
            {
                reference.AddTransform(new XmlDsigEnvelopedSignatureTransform());
            }

            if (FinalTransform is not null)
            {
                reference.AddTransform(FinalTransform);
            }

            signedXml.AddReference(reference);
        }

        var keyInfo = new KeyInfo();

        if (EmbedPublicKey)
        {
            keyInfo.AddClause(new RSAKeyValue(key));
        }

        if (ClaimedKeyName is not null)
        {
            keyInfo.AddClause(new KeyInfoName(ClaimedKeyName));
        }

        signedXml.KeyInfo = keyInfo;
        signedXml.ComputeSignature();
        document.DocumentElement!.AppendChild(document.ImportNode(signedXml.GetXml(), deep: true));

        return document.OuterXml;
    }
}