using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketHub.Data.Entities;

namespace TicketHub.Data.Persistence.Configurations;

public class EventConfiguration : IEntityTypeConfiguration<Event>
{
    public const int NameMaxLength = 200;

    public void Configure(EntityTypeBuilder<Event> builder)
    {
        builder.ToTable("Events");
        builder.HasKey(e => e.Id);

        builder.Property(e => e.Name).IsRequired().HasMaxLength(NameMaxLength);

        // nvarchar(max): mô tả là HTML nên dài tùy ý. Giới hạn độ dài đặt ở tầng Business (EventRules), trước khi lọc.
        builder.Property(e => e.Description).IsRequired();

        builder.Property(e => e.StartsAt).HasColumnType("datetime2");

        // Danh sách luôn sắp theo thời gian bắt đầu nên đánh chỉ mục cột này.
        builder.HasIndex(e => e.StartsAt);

        // VenueId chỉ là một cột Guid: không khai báo quan hệ nên EF không tự tạo chỉ mục, phải tự đánh
        // cho việc tìm các sự kiện của một địa điểm.
        builder.HasIndex(e => e.VenueId);
    }
}