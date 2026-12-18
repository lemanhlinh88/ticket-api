using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketHub.Data.Entities;

namespace TicketHub.Data.Persistence.Configurations;

public class UserConfiguration : IEntityTypeConfiguration<User>
{
    /// <summary>Độ dài tối đa của một địa chỉ email theo chuẩn (RFC 5321).</summary>
    public const int EmailMaxLength = 254;

    public const int DisplayNameMaxLength = 100;

    /// <summary>Chuỗi băm BCrypt luôn dài 60 ký tự; chừa dư để đổi thuật toán sau này không phải sửa cột.</summary>
    public const int PasswordHashMaxLength = 100;

    /// <summary>Google ghi rõ "sub" dài tối đa 255 ký tự ASCII.</summary>
    public const int GoogleSubjectMaxLength = 255;

    /// <summary>entryUUID của OpenLDAP là chuỗi 36 ký tự, objectGUID của Active Directory sau khi đổi sang chuỗi cũng vậy; chừa dư.</summary>
    public const int LdapIdMaxLength = 255;

    private const int RoleMaxLength = 20;

    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("Users");
        builder.HasKey(u => u.Id);

        builder.Property(u => u.Email).IsRequired().HasMaxLength(EmailMaxLength);
        builder.Property(u => u.DisplayName).IsRequired().HasMaxLength(DisplayNameMaxLength);
        builder.Property(u => u.PasswordHash).HasMaxLength(PasswordHashMaxLength);
        builder.Property(u => u.GoogleSubject).HasMaxLength(GoogleSubjectMaxLength);
        builder.Property(u => u.LdapId).HasMaxLength(LdapIdMaxLength);
        builder.Property(u => u.Role).HasConversion<string>().IsRequired().HasMaxLength(RoleMaxLength);

        // Email duy nhất: hai người không thể đăng ký cùng một địa chỉ, kể cả khi hai request đến cùng lúc.
        builder.HasIndex(u => u.Email).IsUnique();

        // Một tài khoản Google chỉ ứng với một người dùng. Nhiều dòng GoogleSubject = null (đăng ký bằng mật khẩu) vẫn hợp lệ:
        // SQL Server tự thêm điều kiện "IS NOT NULL" cho chỉ mục duy nhất trên cột cho phép null.
        builder.HasIndex(u => u.GoogleSubject).IsUnique();

        // Cùng cách với GoogleSubject: mỗi tài khoản công ty ứng với đúng một người dùng, nhiều dòng LdapId = null vẫn hợp lệ.
        builder.HasIndex(u => u.LdapId).IsUnique();
    }
}