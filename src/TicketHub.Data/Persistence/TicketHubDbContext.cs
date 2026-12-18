using Microsoft.EntityFrameworkCore;
using TicketHub.Data.Entities;

namespace TicketHub.Data.Persistence;

/// <summary>
/// Cầu nối giữa entity và SQL Server. Mỗi <see cref="DbSet{TEntity}"/> tương ứng một bảng.
/// Cách ánh xạ từng entity nằm ở thư mục Configurations (Fluent API) để class này gọn.
/// </summary>
public class TicketHubDbContext(DbContextOptions<TicketHubDbContext> options) : DbContext(options)
{
    /// <summary>
    /// Collation không phân biệt hoa thường và dấu của SQL Server. Gán cho cột tên để tìm "hoi thao" ra "Hội thảo"
    /// ngay trong câu LIKE, không phải tải hết dữ liệu về RAM rồi lọc.
    /// </summary>
    public const string AccentInsensitiveCollation = "Latin1_General_100_CI_AI";

    public DbSet<Event> Events => Set<Event>();
    public DbSet<Venue> Venues => Set<Venue>();
    public DbSet<TicketType> TicketTypes => Set<TicketType>();
    public DbSet<User> Users => Set<User>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(TicketHubDbContext).Assembly);

        // Collation là tính năng riêng của SQL Server (SQLite dùng trong test không có tên này).
        if (Database.IsSqlServer())
        {
            modelBuilder.Entity<Event>().Property(e => e.Name).UseCollation(AccentInsensitiveCollation);
            modelBuilder.Entity<Venue>().Property(v => v.Name).UseCollation(AccentInsensitiveCollation);
        }
    }
}