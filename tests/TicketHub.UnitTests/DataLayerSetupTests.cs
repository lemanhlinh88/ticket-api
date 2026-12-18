using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using TicketHub.Data;
using TicketHub.Data.Entities;
using TicketHub.Data.Persistence;
using TicketHub.Data.Repositories;

namespace TicketHub.UnitTests;

/// <summary>
/// Đăng ký DI của tầng Data và hình dạng mô hình dữ liệu (không cần kết nối SQL Server: chỉ dựng model và đọc cấu hình).
/// Các test mô hình giữ cho những quyết định ở B2 không bị phá lặng lẽ: không khóa ngoại, chỉ mục duy nhất, collation tìm không dấu.
/// </summary>
public class DataLayerSetupTests
{
    // Chuỗi kết nối giả: EF chỉ đọc nó chứ không mở kết nối khi dựng model hay đọc cấu hình.
    private const string FakeSqlServerConnectionString = "Server=localhost,1433;Database=TicketHubTest;User Id=test;Password=test;TrustServerCertificate=True";

    private static ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddTicketHubData(FakeSqlServerConnectionString);
        return services.BuildServiceProvider();
    }

    private static TicketHubDbContext SqlServerContext() =>
        new(new DbContextOptionsBuilder<TicketHubDbContext>().UseSqlServer(FakeSqlServerConnectionString).Options);

    /// <summary>Collation và vài cấu hình riêng của relational chỉ có trong model lúc thiết kế, không có trong model chạy.</summary>
    private static IModel DesignModel(DbContext context) => context.GetService<IDesignTimeModel>().Model;

    private static TicketHubDbContext SqliteContext(SqliteConnection connection) =>
        new(new DbContextOptionsBuilder<TicketHubDbContext>().UseSqlite(connection).Options);

    // ---- Đăng ký DI ----

    [Fact]
    public void AddTicketHubData_registers_the_repository_as_the_EF_implementation()
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();

        Assert.IsType<EfEventRepository>(scope.ServiceProvider.GetRequiredService<IEventRepository>());
    }

    [Fact]
    public void AddTicketHubData_uses_SQL_Server_with_the_given_connection_string()
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<TicketHubDbContext>();

        Assert.True(context.Database.IsSqlServer());
        // SqlClient chuẩn hóa lại chuỗi kết nối (Server -> Data Source, Database -> Initial Catalog) nên so từng phần.
        var connection = new SqlConnectionStringBuilder(context.Database.GetConnectionString());
        Assert.Equal(("localhost,1433", "TicketHubTest"), (connection.DataSource, connection.InitialCatalog));
    }

    [Fact]
    public void AddTicketHubData_retries_on_transient_connection_failures()
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<TicketHubDbContext>();

        Assert.True(context.Database.CreateExecutionStrategy().RetriesOnFailure);
    }

    [Fact]
    public void Repository_and_context_are_shared_inside_a_request_but_not_between_requests()
    {
        using var provider = BuildProvider();

        using var firstScope = provider.CreateScope();
        var sameScopeA = firstScope.ServiceProvider.GetRequiredService<IEventRepository>();
        var sameScopeB = firstScope.ServiceProvider.GetRequiredService<IEventRepository>();

        using var secondScope = provider.CreateScope();
        var otherScope = secondScope.ServiceProvider.GetRequiredService<IEventRepository>();

        Assert.Same(sameScopeA, sameScopeB);
        Assert.NotSame(sameScopeA, otherScope);
    }

    // ---- Mô hình dữ liệu ----

    [Fact]
    public void Accent_insensitive_collation_is_applied_to_event_and_venue_names_on_SQL_Server()
    {
        using var context = SqlServerContext();

        string? eventCollation = DesignModel(context).FindEntityType(typeof(Event))!.FindProperty(nameof(Event.Name))!.GetCollation();
        string? venueCollation = DesignModel(context).FindEntityType(typeof(Venue))!.FindProperty(nameof(Venue.Name))!.GetCollation();

        Assert.Equal(TicketHubDbContext.AccentInsensitiveCollation, eventCollation);
        Assert.Equal(TicketHubDbContext.AccentInsensitiveCollation, venueCollation);
    }

    [Fact]
    public void Collation_is_not_applied_on_other_providers_such_as_the_SQLite_used_in_tests()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        using var context = SqliteContext(connection);

        Assert.Null(DesignModel(context).FindEntityType(typeof(Event))!.FindProperty(nameof(Event.Name))!.GetCollation());
    }

    [Fact]
    public void No_table_has_a_foreign_key()
    {
        using var context = SqlServerContext();

        var foreignKeys = context.Model.GetEntityTypes().SelectMany(entityType => entityType.GetForeignKeys());

        Assert.Empty(foreignKeys);
    }

    [Fact]
    public void Entities_have_no_navigation_properties()
    {
        using var context = SqlServerContext();

        var navigations = context.Model.GetEntityTypes().SelectMany(entityType => entityType.GetNavigations());

        Assert.Empty(navigations);
    }

    [Fact]
    public void Ticket_type_names_are_unique_within_an_event()
    {
        using var context = SqlServerContext();

        IIndex index = Assert.Single(
            context.Model.FindEntityType(typeof(TicketType))!.GetIndexes(),
            i => i.IsUnique);

        Assert.Equal([nameof(TicketType.EventId), nameof(TicketType.Name)], index.Properties.Select(p => p.Name));
    }

    [Fact]
    public void Link_columns_are_indexed_because_there_are_no_foreign_keys_to_index_them_automatically()
    {
        using var context = SqlServerContext();

        var eventVenueIndexed = context.Model.FindEntityType(typeof(Event))!.GetIndexes()
            .Any(i => i.Properties.Select(p => p.Name).SequenceEqual([nameof(Event.VenueId)]));

        Assert.True(eventVenueIndexed);
    }

    [Fact]
    public void Money_columns_keep_two_decimal_places()
    {
        using var context = SqlServerContext();

        var price = context.Model.FindEntityType(typeof(TicketType))!.FindProperty(nameof(TicketType.Price))!;

        Assert.Equal((18, 2), (price.GetPrecision(), price.GetScale()));
    }
}