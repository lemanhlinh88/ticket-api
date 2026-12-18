using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketHub.Data.Entities;

namespace TicketHub.Data.Persistence.Configurations;

public class VenueConfiguration : IEntityTypeConfiguration<Venue>
{
    public const int NameMaxLength = 200;

    public void Configure(EntityTypeBuilder<Venue> builder)
    {
        builder.ToTable("Venues");
        builder.HasKey(v => v.Id);

        builder.Property(v => v.Name).IsRequired().HasMaxLength(NameMaxLength);

        // Tên địa điểm là duy nhất: tạo sự kiện mới ở nơi đã có thì dùng lại dòng cũ.
        builder.HasIndex(v => v.Name).IsUnique();
    }
}