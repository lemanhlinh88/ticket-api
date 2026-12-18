using System.ComponentModel.DataAnnotations;
using TicketHub.Business.Auth;
using TicketHub.Business.Auth.Commands;
using TicketHub.Business.Auth.Models;

namespace TicketHub.UnitTests;

/// <summary>Luật kiểm tra dữ liệu đăng nhập công ty (qua chính command, như pipeline gọi) và hàm thoát ký tự của bộ lọc LDAP.</summary>
public class LdapRulesTests
{
    private const int UsernameMaxLength = 64;
    private const int PasswordMaxLength = 128;

    private static List<string> Errors(string username, string password)
    {
        var command = new LdapLoginCommand(new LdapLoginModel { Username = username, Password = password });

        return [.. command.Validate(new ValidationContext(command)).SelectMany(error => error.MemberNames)];
    }

    [Theory]
    [InlineData("an")]
    [InlineData("nguyen.van-a_1")]
    [InlineData("an@congty.vn")]
    [InlineData("A")]
    public void Ordinary_company_usernames_are_accepted(string username) => Assert.Empty(Errors(username, "mat-khau"));

    [Fact]
    public void A_username_of_exactly_the_maximum_length_is_accepted() => Assert.Empty(Errors(new string('a', UsernameMaxLength), "mat-khau"));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("an an")]
    [InlineData("an*")]
    [InlineData("an)(uid=*")]
    [InlineData("an(")]
    [InlineData("an\\")]
    [InlineData("an,ou=x")]
    [InlineData("an=1")]
    [InlineData("an\0")]
    [InlineData("an\n")]
    public void A_username_with_anything_but_letters_digits_and_a_few_safe_signs_is_rejected(string username) =>
        Assert.Equal([nameof(LdapLoginModel.Username)], Errors(username, "mat-khau"));

    [Fact]
    public void A_username_longer_than_the_maximum_is_rejected() =>
        Assert.Equal([nameof(LdapLoginModel.Username)], Errors(new string('a', UsernameMaxLength + 1), "mat-khau"));

    [Fact]
    public void An_empty_password_is_rejected_because_ldap_servers_treat_it_as_an_anonymous_bind() =>
        Assert.Equal([nameof(LdapLoginModel.Password)], Errors("an", string.Empty));

    [Fact]
    public void A_password_with_a_null_character_is_rejected() => Assert.Equal([nameof(LdapLoginModel.Password)], Errors("an", "ab\0cd"));

    [Fact]
    public void A_password_longer_than_the_maximum_is_rejected() => Assert.Equal([nameof(LdapLoginModel.Password)], Errors("an", new string('x', PasswordMaxLength + 1)));

    [Fact]
    public void A_password_may_be_short_because_the_directory_decides_its_own_policy() => Assert.Empty(Errors("an", "1"));

    [Fact]
    public void Both_fields_wrong_gives_both_errors() => Assert.Equal([nameof(LdapLoginModel.Username), nameof(LdapLoginModel.Password)], Errors("", ""));

    // ---- Thoát ký tự bộ lọc ----

    [Theory]
    [InlineData("an", "an")]
    [InlineData("", "")]
    [InlineData("a*b", "a\\2ab")]
    [InlineData("(a)", "\\28a\\29")]
    [InlineData("a\\b", "a\\5cb")]
    [InlineData("a\0b", "a\\00b")]
    [InlineData("*)(uid=*", "\\2a\\29\\28uid=\\2a")]
    [InlineData("uid=an,ou=people", "uid=an,ou=people")]
    [InlineData("Nguyễn", "Nguyễn")]
    public void Special_filter_characters_are_escaped_as_in_rfc_4515(string input, string expected) => Assert.Equal(expected, LdapFilter.Escape(input));

}