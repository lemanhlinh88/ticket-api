using Microsoft.Extensions.Options;
using TicketHub.Business.Auth;

namespace TicketHub.UnitTests;

/// <summary>Băm mật khẩu bằng BCrypt. Hệ số công việc thấp nhất (4) để test chạy nhanh; thuật toán và cách dùng không đổi.</summary>
public class PasswordHasherTests
{
    private readonly BcryptPasswordHasher _hasher = new(Options.Create(new PasswordOptions { WorkFactor = 4 }));

    [Fact]
    public void Hash_never_contains_the_plain_password()
    {
        var hash = _hasher.Hash("MatKhau-Manh-1");

        Assert.DoesNotContain("MatKhau", hash);
    }

    [Fact]
    public void Hash_is_a_bcrypt_string_with_the_configured_work_factor()
    {
        var hash = _hasher.Hash("MatKhau-Manh-1");

        Assert.Equal(60, hash.Length);
        Assert.StartsWith("$2a$04$", hash);
    }

    [Fact]
    public void Hashing_the_same_password_twice_gives_different_hashes_because_of_the_random_salt()
    {
        Assert.NotEqual(_hasher.Hash("MatKhau-Manh-1"), _hasher.Hash("MatKhau-Manh-1"));
    }

    [Fact]
    public void Verify_accepts_the_right_password()
    {
        var hash = _hasher.Hash("MatKhau-Manh-1");

        Assert.True(_hasher.Verify("MatKhau-Manh-1", hash));
    }

    [Theory]
    [InlineData("matkhau-manh-1")]
    [InlineData("MatKhau-Manh-2")]
    [InlineData("MatKhau-Manh-1 ")]
    [InlineData("")]
    public void Verify_rejects_a_different_password(string attempt)
    {
        var hash = _hasher.Hash("MatKhau-Manh-1");

        Assert.False(_hasher.Verify(attempt, hash));
    }

    [Fact]
    public void Passwords_that_share_the_first_72_bytes_are_still_told_apart()
    {
        // BCrypt gốc chỉ đọc 72 byte đầu; bản Enhanced băm SHA-384 trước nên không bị giới hạn này.
        var shared = new string('a', 72);
        var hash = _hasher.Hash(shared + "X");

        Assert.False(_hasher.Verify(shared + "Y", hash));
        Assert.True(_hasher.Verify(shared + "X", hash));
    }

    [Fact]
    public void Verify_handles_unicode_passwords()
    {
        var hash = _hasher.Hash("Mật-khẩu-tiếng-Việt-123");

        Assert.True(_hasher.Verify("Mật-khẩu-tiếng-Việt-123", hash));
    }

    [Fact]
    public void Verify_returns_false_when_there_is_no_hash_because_the_account_does_not_exist()
    {
        Assert.False(_hasher.Verify("MatKhau-Manh-1", hash: null));
    }

    [Theory]
    [InlineData("")]
    [InlineData("khong-phai-bcrypt")]
    [InlineData("$2a$04$quangan")]
    public void Verify_returns_false_for_a_corrupted_hash_instead_of_throwing(string corrupted)
    {
        Assert.False(_hasher.Verify("MatKhau-Manh-1", corrupted));
    }
}