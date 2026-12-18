using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using TicketHub.Business.Signing;

namespace TicketHub.UnitTests;

/// <summary>Luật kiểm tra mục XmlSigning: khóa thiếu hoặc không dùng được làm API không khởi động, và thông báo lỗi không bao giờ chứa nội dung khóa.</summary>
public class XmlSigningOptionsTests
{
    private static string[] Errors(XmlSigningOptions options) =>
        options.Validate(new ValidationContext(options)).Select(result => result.ErrorMessage!).ToArray();

    private static string PublicKeyPem()
    {
        using var rsa = RSA.Create(2048);

        return rsa.ExportSubjectPublicKeyInfoPem();
    }

    [Fact]
    public void A_2048_bit_pkcs8_private_key_is_valid()
    {
        Assert.Empty(Errors(new XmlSigningOptions { PrivateKeyPem = TestConfiguration.FakeXmlSigningKeyPem }));
    }

    [Fact]
    public void A_traditional_rsa_private_key_block_is_valid_too()
    {
        using var rsa = RSA.Create(2048);

        Assert.Empty(Errors(new XmlSigningOptions { PrivateKeyPem = rsa.ExportRSAPrivateKeyPem() }));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_missing_key_is_rejected_with_a_message_that_names_the_environment_variable(string pem)
    {
        string[] errors = Errors(new XmlSigningOptions { PrivateKeyPem = pem });

        Assert.Contains("XmlSigning__PrivateKeyPem", Assert.Single(errors));
    }

    [Fact]
    public void Text_that_is_not_pem_is_rejected()
    {
        Assert.Contains("không dùng được", Assert.Single(Errors(new XmlSigningOptions { PrivateKeyPem = "day-khong-phai-khoa" })));
    }

    [Fact]
    public void A_public_key_is_rejected_because_it_cannot_sign()
    {
        Assert.Contains("không dùng được", Assert.Single(Errors(new XmlSigningOptions { PrivateKeyPem = PublicKeyPem() })));
    }

    [Fact]
    public void A_key_shorter_than_2048_bits_is_rejected_and_the_message_says_why()
    {
        string weak = TestConfiguration.NewRsaPrivateKeyPem(1024);

        string error = Assert.Single(Errors(new XmlSigningOptions { PrivateKeyPem = weak }));

        Assert.Contains("1024", error);
        Assert.Contains("2048", error);
    }

    [Fact]
    public void The_error_message_never_contains_any_part_of_the_key()
    {
        string body = TestConfiguration.FakeXmlSigningKeyPem.Split('\n')[1];
        string broken = TestConfiguration.FakeXmlSigningKeyPem.Replace("PRIVATE KEY", "PRIVATE KAY", StringComparison.Ordinal);

        string error = Assert.Single(Errors(new XmlSigningOptions { PrivateKeyPem = broken }));

        Assert.DoesNotContain(body, error);
    }

    [Theory]
    [InlineData(1023)]
    [InlineData(4_194_305)]
    public void A_document_size_limit_out_of_range_is_rejected(int bytes)
    {
        var options = new XmlSigningOptions { PrivateKeyPem = TestConfiguration.FakeXmlSigningKeyPem, MaxDocumentBytes = bytes };
        var results = new List<ValidationResult>();

        Assert.False(Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true));
        Assert.Contains(results, result => result.MemberNames.Contains("MaxDocumentBytes"));
    }

    [Fact]
    public void The_service_refuses_to_start_with_a_key_the_options_would_reject()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => XmlTestData.NewSigner(pem: "day-khong-phai-khoa"));

        Assert.Contains("XmlSigning:PrivateKeyPem", exception.Message);
    }
}