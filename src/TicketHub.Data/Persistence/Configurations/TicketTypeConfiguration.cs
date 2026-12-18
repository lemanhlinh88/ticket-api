using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketHub.Data.Entities;

namespace TicketHub.Data.Persistence.Configurations;

public class TicketTypeConfiguration : IEntityTypeConfiguration<TicketType>
{
    public const int NameMaxLength = 100;

    public void Configure(EntityTypeBuilder<TicketType> builder)
    {
        builder.ToTable("TicketTypes");
        builder.HasKey(t => t.Id);

        builder.Property(t => t.Name).IsRequired().HasMaxLength(NameMaxLength);

        // Tiền đồng không có phần lẻ nhưng để 2 chữ số thập phân cho đủ chỗ nếu sau này đổi ngoại tệ.
        builder.Property(t => t.Price).HasPrecision(18, 2);

        // Trong một sự kiện, hai hạng vé không được trùng tên. Chỉ mục này cũng phục vụ việc lấy hạng vé theo EventId.
        builder.HasIndex(t => new { t.EventId, t.Name }).IsUnique();
    }
}