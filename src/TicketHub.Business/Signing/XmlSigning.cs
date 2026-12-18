using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Xml;
using JetBrains.Annotations;
using Microsoft.Extensions.Options;

namespace TicketHub.Business.Signing;

/// <summary>
/// Cấu hình ký số XML (mục "XmlSigning"). Khóa riêng RSA là bí mật nên không có trong file dùng chung:
/// Development có khóa riêng cho máy học, môi trường khác đặt biến <c>XmlSigning__PrivateKeyPem</c> hoặc để Vault cấp (B11).
/// </summary>
[UsedImplicitly(ImplicitUseKindFlags.Assign)]
public class XmlSigningOptions : IValidatableObject
{
    public const string SectionName = "XmlSigning";

    /// <summary>Độ dài khóa RSA tối thiểu. Dưới 2048 bit không còn được coi là đủ an toàn.</summary>
    public const int MinimumKeyBits = 2048;

    /// <summary>Khóa riêng RSA dạng PEM, khối "PRIVATE KEY" (PKCS#8) hoặc "RSA PRIVATE KEY", không mã hóa bằng mật khẩu.</summary>
    public string PrivateKeyPem { get; set; } = string.Empty;

    /// <summary>Tài liệu XML lớn hơn mức này (tính bằng byte UTF-8) bị từ chối trước khi đọc, để kẻ gửi không bắt máy chủ xử lý tệp khổng lồ.</summary>
    [Range(1024, 4_194_304, ErrorMessage = "XmlSigning:MaxDocumentBytes phải từ 1024 đến 4194304.")]
    public int MaxDocumentBytes { get; set; } = 262_144;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(PrivateKeyPem))
        {
            yield return new ValidationResult(
                "XmlSigning:PrivateKeyPem là bắt buộc. Ngoài Development hãy đặt biến môi trường XmlSigning__PrivateKeyPem hoặc nạp từ Vault.",
                [nameof(PrivateKeyPem)]);

            yield break;
        }

        using RSA? key = TryLoadPrivateKey(PrivateKeyPem, out string? error);

        if (key is null)
        {
            yield return new ValidationResult($"XmlSigning:PrivateKeyPem không dùng được: {error}.", [nameof(PrivateKeyPem)]);
        }
    }

    /// <summary>
    /// Đọc khóa riêng RSA từ PEM. Trả null và lý do (không bao giờ chứa nội dung khóa) nếu không đọc được, thiếu phần riêng
    /// (chỉ là khóa công khai) hoặc ngắn hơn <see cref="MinimumKeyBits"/>. Người gọi giải phóng khóa trả về.
    /// </summary>
    public static RSA? TryLoadPrivateKey(string pem, out string? error)
    {
        var key = RSA.Create();

        try
        {
            key.ImportFromPem(pem);

            // Khóa công khai cũng nhập được, nhưng không ký được: xuất phần riêng để chắc là có.
            _ = key.ExportRSAPrivateKey();

            if (key.KeySize < MinimumKeyBits)
            {
                error = $"khóa chỉ dài {key.KeySize} bit, cần ít nhất {MinimumKeyBits} bit";
                key.Dispose();

                return null;
            }

            error = null;

            return key;
        }
        catch (Exception exception) when (exception is CryptographicException or ArgumentException)
        {
            error = "không đọc được khóa riêng RSA dạng PEM (cần khối PRIVATE KEY hoặc RSA PRIVATE KEY, không mã hóa bằng mật khẩu)";
            key.Dispose();

            return null;
        }
    }
}

/// <summary>Kết quả kiểm tra chữ ký XML. Mỗi giá trị trả lời một câu hỏi riêng để người dùng API biết tài liệu hỏng ở đâu.</summary>
public enum XmlSignatureStatus
{
    /// <summary>Chữ ký đúng, tài liệu đúng cấu trúc và chưa bị sửa kể từ khi ký.</summary>
    Valid,

    /// <summary>Không phải XML hợp lệ, hoặc có khai báo DOCTYPE (bị cấm để chặn tấn công XXE và entity expansion).</summary>
    NotWellFormed,

    /// <summary>Lớn hơn <see cref="XmlSigningOptions.MaxDocumentBytes"/>.</summary>
    TooLarge,

    /// <summary>Không có phần tử Signature.</summary>
    MissingSignature,

    /// <summary>Sai phần tử gốc, có nhiều chữ ký, chữ ký không nằm ngay dưới phần tử gốc, hoặc chữ ký không phủ cả tài liệu.</summary>
    UnexpectedStructure,

    /// <summary>Dùng thuật toán băm, ký, chuẩn hóa hay phép biến đổi ngoài danh sách cho phép (ví dụ SHA-1).</summary>
    UnsupportedAlgorithm,

    /// <summary>Cấu trúc đúng nhưng chữ ký không khớp: nội dung đã bị sửa, hoặc ký bằng khóa khác.</summary>
    InvalidSignature
}

/// <summary>Kết quả của <see cref="IXmlSignatureService.Verify"/>.</summary>
public class XmlSignatureVerification(XmlSignatureStatus status, XmlDocument? document = null)
{
    public XmlSignatureStatus Status { get; } = status;

    /// <summary>Tài liệu đã được kiểm tra. Chỉ có khi hợp lệ: dữ liệu phải đọc từ chính đối tượng này, không từ chuỗi gốc.</summary>
    public XmlDocument? Document { get; } = document;

    public bool IsValid => Status == XmlSignatureStatus.Valid;
}

/// <summary>Ký và kiểm tra chữ ký số trên XML (chuẩn XML-DSig, RSA-SHA256).</summary>
public interface IXmlSignatureService
{
    /// <summary>Mã định danh ngắn của khóa đang dùng (16 ký tự đầu của SHA-256 khóa công khai). Ghi vào chữ ký để biết bản nào ký bằng khóa nào, chỉ để tham khảo, không dùng để chọn khóa kiểm tra.</summary>
    string KeyId { get; }

    /// <summary>Khóa công khai dạng PEM (SubjectPublicKeyInfo) để bên ngoài tự kiểm tra chữ ký.</summary>
    string PublicKeyPem { get; }

    /// <summary>Thêm phần tử Signature vào cuối phần tử gốc của <paramref name="document"/> (chữ ký bọc ngoài, phủ cả tài liệu).</summary>
    void Sign(XmlDocument document);

    /// <summary>
    /// Kiểm tra tài liệu do không tin tưởng. Chỉ chấp nhận đúng dạng do <see cref="Sign"/> tạo ra, và luôn dùng khóa công khai của chính máy chủ,
    /// không bao giờ khóa mà tài liệu tự mang theo.
    /// </summary>
    XmlSignatureVerification Verify(string xml, string expectedRootName, string expectedNamespace);
}

/// <summary>
/// Cài đặt bằng System.Security.Cryptography.Xml. Điểm đáng học ở đây là phần kiểm tra: thư viện ký rất linh hoạt (nhiều thuật toán, nhiều dạng tham chiếu)
/// và chính sự linh hoạt đó là nơi tấn công, nên <see cref="Verify"/> chỉ cho qua đúng một dạng chữ ký.
/// </summary>
public sealed class XmlSignatureService : IXmlSignatureService, IDisposable
{
    private const int KeyIdLength = 16;

    private readonly RSA _privateKey;
    private readonly RSA _publicKey;
    private readonly int _maxDocumentBytes;

    // Dùng chung một thể hiện RSA cho mọi request, nên tuần tự hóa các thao tác ký và kiểm tra: ký rất nhanh so với chi phí đợi.
    private readonly object _gate = new();

    public XmlSignatureService(IOptions<XmlSigningOptions> options)
    {
        _maxDocumentBytes = options.Value.MaxDocumentBytes;
        _privateKey = XmlSigningOptions.TryLoadPrivateKey(options.Value.PrivateKeyPem, out string? error)
            ?? throw new InvalidOperationException($"XmlSigning:PrivateKeyPem không dùng được: {error}.");

        byte[] publicKeyInfo = _privateKey.ExportSubjectPublicKeyInfo();
        _publicKey = RSA.Create();
        _publicKey.ImportSubjectPublicKeyInfo(publicKeyInfo, out _);

        PublicKeyPem = _privateKey.ExportSubjectPublicKeyInfoPem();
        KeyId = Convert.ToHexStringLower(SHA256.HashData(publicKeyInfo))[..KeyIdLength];
    }

    public string KeyId { get; }

    public string PublicKeyPem { get; }

    public void Sign(XmlDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var signedXml = new SignedXml(document) { SigningKey = _privateKey };
        signedXml.SignedInfo!.SignatureMethod = SignedXml.XmlDsigRSASHA256Url;
        signedXml.SignedInfo.CanonicalizationMethod = SignedXml.XmlDsigC14NTransformUrl;

        // URI rỗng nghĩa là "cả tài liệu". Phép biến đổi enveloped bỏ chính phần tử Signature ra khỏi nội dung được băm (nếu không chữ ký sẽ băm chính nó).
        var reference = new Reference(string.Empty) { DigestMethod = SignedXml.XmlDsigSHA256Url };
        reference.AddTransform(new XmlDsigEnvelopedSignatureTransform());
        reference.AddTransform(new XmlDsigC14NTransform());
        signedXml.AddReference(reference);

        var keyInfo = new KeyInfo();
        keyInfo.AddClause(new KeyInfoName(KeyId));
        signedXml.KeyInfo = keyInfo;

        lock (_gate)
        {
            signedXml.ComputeSignature();
        }

        document.DocumentElement!.AppendChild(document.ImportNode(signedXml.GetXml(), deep: true));
    }

    public XmlSignatureVerification Verify(string xml, string expectedRootName, string expectedNamespace)
    {
        ArgumentNullException.ThrowIfNull(xml);

        if (Encoding.UTF8.GetByteCount(xml) > _maxDocumentBytes)
        {
            return new XmlSignatureVerification(XmlSignatureStatus.TooLarge);
        }

        XmlDocument? document = Parse(xml);

        if (document is null)
        {
            return new XmlSignatureVerification(XmlSignatureStatus.NotWellFormed);
        }

        XmlElement root = document.DocumentElement!;

        if (root.LocalName != expectedRootName || root.NamespaceURI != expectedNamespace)
        {
            return new XmlSignatureVerification(XmlSignatureStatus.UnexpectedStructure);
        }

        XmlNodeList signatures = document.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl);

        if (signatures.Count == 0)
        {
            return new XmlSignatureVerification(XmlSignatureStatus.MissingSignature);
        }

        // Đúng một chữ ký và nằm ngay dưới phần tử gốc: chặn kiểu "signature wrapping" (giấu một chữ ký thật ở chỗ khác, để nội dung giả nằm ngoài phần được ký).
        if (signatures.Count > 1 || signatures[0]!.ParentNode != root)
        {
            return new XmlSignatureVerification(XmlSignatureStatus.UnexpectedStructure);
        }

        var signedXml = new SignedXml(document);

        try
        {
            signedXml.LoadXml((XmlElement)signatures[0]!);
        }
        catch (Exception exception) when (exception is CryptographicException or XmlException or FormatException)
        {
            return new XmlSignatureVerification(XmlSignatureStatus.UnexpectedStructure);
        }

        XmlSignatureStatus? shapeProblem = CheckShape(signedXml.SignedInfo!);

        if (shapeProblem is not null)
        {
            return new XmlSignatureVerification(shapeProblem.Value);
        }

        bool signatureMatches;

        lock (_gate)
        {
            // Luôn kiểm tra bằng khóa công khai của máy chủ. Gọi CheckSignature() không tham số sẽ tin khóa nằm trong KeyInfo của chính tài liệu,
            // tức kẻ tấn công tự ký bằng khóa của hắn rồi đính kèm khóa đó cho qua.
            // Không bắt ngoại lệ ở đây: LoadXml phía trên đã loại chữ ký hỏng cấu trúc, và thử 4000 biến dạng ngẫu nhiên của phần Signature
            // (xóa, thêm, đổi ký tự) không có lần nào làm CheckSignature ném ngoại lệ; chỉ trả đúng hoặc sai.
            signatureMatches = signedXml.CheckSignature(_publicKey);
        }

        return signatureMatches
            ? new XmlSignatureVerification(XmlSignatureStatus.Valid, document)
            : new XmlSignatureVerification(XmlSignatureStatus.InvalidSignature);
    }

    /// <summary>Chỉ cho qua đúng dạng <see cref="Sign"/> tạo ra: RSA-SHA256, chuẩn hóa C14N 1.0, một tham chiếu phủ cả tài liệu, băm SHA-256, hai phép biến đổi theo đúng thứ tự.</summary>
    private static XmlSignatureStatus? CheckShape(SignedInfo signedInfo)
    {
        if (signedInfo.SignatureMethod != SignedXml.XmlDsigRSASHA256Url
            || signedInfo.CanonicalizationMethod != SignedXml.XmlDsigC14NTransformUrl)
        {
            return XmlSignatureStatus.UnsupportedAlgorithm;
        }

        if (signedInfo.References.Count != 1)
        {
            return XmlSignatureStatus.UnexpectedStructure;
        }

        var reference = (Reference)signedInfo.References[0]!;

        // Tham chiếu "#id" chỉ phủ một phần tử con: phần còn lại của tài liệu có thể bị sửa tùy ý mà chữ ký vẫn đúng.
        if (reference.Uri != string.Empty)
        {
            return XmlSignatureStatus.UnexpectedStructure;
        }

        if (reference.DigestMethod != SignedXml.XmlDsigSHA256Url)
        {
            return XmlSignatureStatus.UnsupportedAlgorithm;
        }

        // So sánh kiểu chính xác, vì XmlDsigC14NWithCommentsTransform kế thừa XmlDsigC14NTransform nhưng là phép biến đổi khác.
        bool expectedTransforms = reference.TransformChain.Count == 2
            && reference.TransformChain[0].GetType() == typeof(XmlDsigEnvelopedSignatureTransform)
            && reference.TransformChain[1].GetType() == typeof(XmlDsigC14NTransform);

        return expectedTransforms ? null : XmlSignatureStatus.UnsupportedAlgorithm;
    }

    private XmlDocument? Parse(string xml)
    {
        // Cấm DOCTYPE hoàn toàn: không có thực thể ngoài (XXE đọc tệp, gọi mạng) và không có thực thể lồng nhau (billion laughs).
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = _maxDocumentBytes
        };

        try
        {
            using var text = new StringReader(xml);
            using var reader = XmlReader.Create(text, settings);

            // Giữ khoảng trắng: chuẩn hóa C14N tính cả chúng, bỏ đi thì chữ ký của tài liệu thụt dòng sẽ sai.
            var document = new XmlDocument { PreserveWhitespace = true };
            document.Load(reader);

            return document.DocumentElement is null ? null : document;
        }
        catch (XmlException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        _privateKey.Dispose();
        _publicKey.Dispose();
    }
}