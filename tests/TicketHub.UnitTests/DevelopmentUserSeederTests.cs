using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TicketHub.Business.Auth;
using TicketHub.Data.Entities;
using TicketHub.Data.Persistence;
using TicketHub.Data.Repositories;

namespace TicketHub.UnitTests;

/// <summary>Tài khoản mẫu cho Development: dùng repository và bộ băm mật khẩu thật (SQLite trong RAM, BCrypt hệ số 4).</summary>
public sealed class DevelopmentUserSeederTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2027, 3, 1, 8, 0, 0, TimeSpan.Zero);

    private readonly SqliteConnection _connection = new("DataSource=:memory:;Foreign Keys=False");
    private readonly DbContextOptions<TicketHubDbContext> _options;
    private readonly BcryptPasswordHasher _hasher = new(Options.Create(new PasswordOptions { WorkFactor = 4 }));
    private readonly ListLogger<DevelopmentUserSeeder> _logger = new();

    public DevelopmentUserSeederTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<TicketHubDbContext>().UseSqlite(_connection).Options;

        using var context = new TicketHubDbContext(_options);
        context.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    private static SeedUserOptions Seed(string email, string role, string password = "Dev-Mat-Khau-1", string name = "Tên mẫu") =>
        new() { Email = email, DisplayName = name, Role = role, Password = password };

    private DevelopmentUserSeeder NewSeeder(params SeedUserOptions[] users) => new(
        new EfUserRepository(new TicketHubDbContext(_options)),
        _hasher,
        Options.Create(new SeedOptions { Users = [.. users] }),
        new FixedTimeProvider(Now),
        _logger);

    private async Task<List<User>> StoredAsync()
    {
        await using var context = new TicketHubDbContext(_options);

        return await context.Users.OrderBy(u => u.Email).ToListAsync();
    }

    [Fact]
    public async Task Seeds_every_configured_account_with_its_role()
    {
        await NewSeeder(Seed("admin@x.local", "Admin"), Seed("org@x.local", "organizer"), Seed("khach@x.local", "Customer")).SeedAsync();

        var users = await StoredAsync();
        Assert.Equal([("admin@x.local", UserRole.Admin), ("khach@x.local", UserRole.Customer), ("org@x.local", UserRole.Organizer)], users.Select(u => (u.Email, u.Role)));
    }

    [Fact]
    public async Task Stores_a_hash_that_verifies_and_never_the_plain_password()
    {
        await NewSeeder(Seed("admin@x.local", "Admin", password: "Dev-Mat-Khau-1")).SeedAsync();

        var user = Assert.Single(await StoredAsync());
        Assert.NotEqual("Dev-Mat-Khau-1", user.PasswordHash);
        Assert.True(_hasher.Verify("Dev-Mat-Khau-1", user.PasswordHash));
    }

    [Fact]
    public async Task Normalizes_the_email_and_stamps_the_creation_time()
    {
        await NewSeeder(Seed("  Admin@X.LOCAL ", "Admin")).SeedAsync();

        var user = Assert.Single(await StoredAsync());
        Assert.Equal(("admin@x.local", Now.UtcDateTime), (user.Email, user.CreatedAt));
    }

    [Fact]
    public async Task Running_twice_does_not_duplicate_accounts()
    {
        var seeder = NewSeeder(Seed("admin@x.local", "Admin"));

        await seeder.SeedAsync();
        await NewSeeder(Seed("admin@x.local", "Admin")).SeedAsync();

        Assert.Single(await StoredAsync());
    }

    [Fact]
    public async Task Never_overwrites_the_role_or_password_of_an_existing_account()
    {
        await NewSeeder(Seed("admin@x.local", "Admin", password: "Mat-Khau-Cu-123")).SeedAsync();
        var before = Assert.Single(await StoredAsync());

        await NewSeeder(Seed("admin@x.local", "Customer", password: "Mat-Khau-Moi-123")).SeedAsync();

        var after = Assert.Single(await StoredAsync());
        Assert.Equal((before.Role, before.PasswordHash), (after.Role, after.PasswordHash));
    }

    [Fact]
    public async Task With_no_configured_accounts_it_does_nothing()
    {
        await NewSeeder().SeedAsync();

        Assert.Empty(await StoredAsync());
    }

    [Fact]
    public async Task Logs_only_the_count_never_an_email_or_a_password()
    {
        await NewSeeder(Seed("admin@x.local", "Admin", password: "Dev-Mat-Khau-1"), Seed("org@x.local", "Organizer", password: "Dev-Mat-Khau-1")).SeedAsync();

        var entry = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Contains("2/2", entry.Message);
        Assert.DoesNotContain("x.local", entry.Message);
        Assert.DoesNotContain("Dev-Mat-Khau-1", entry.Message);
    }

    [Fact]
    public async Task Counts_only_the_accounts_it_actually_created()
    {
        await NewSeeder(Seed("admin@x.local", "Admin")).SeedAsync();
        _logger.Entries.Clear();

        await NewSeeder(Seed("admin@x.local", "Admin"), Seed("org@x.local", "Organizer")).SeedAsync();

        Assert.Contains("1/2", Assert.Single(_logger.Entries).Message);
    }
}