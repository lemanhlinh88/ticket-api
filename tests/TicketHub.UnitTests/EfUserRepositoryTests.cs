using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using TicketHub.Data.Entities;
using TicketHub.Data.Persistence;
using TicketHub.Data.Repositories;

namespace TicketHub.UnitTests;

/// <summary>
/// Repository người dùng trên SQLite trong RAM (có chỉ mục duy nhất như SQL Server thật).
/// Ca khó nhất là hai request đăng ký cùng một email cùng lúc: kiểm tra "đã có chưa" của cả hai đều qua, chỉ chỉ mục duy nhất chặn được một.
/// </summary>
public sealed class EfUserRepositoryTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:;Foreign Keys=False");
    private readonly DbContextOptions<TicketHubDbContext> _options;

    public EfUserRepositoryTests()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<TicketHubDbContext>().UseSqlite(_connection).Options;

        using var context = new TicketHubDbContext(_options);
        context.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    private TicketHubDbContext NewContext() => new(_options);

    private static User NewUser(string email = "nguoi.dung@example.com", UserRole role = UserRole.Customer) => new()
    {
        Id = Guid.NewGuid(),
        Email = email,
        DisplayName = "Người Dùng",
        PasswordHash = "$2a$04$chuoibamgiadinh",
        Role = role,
        CreatedAt = new DateTime(2027, 3, 1, 8, 0, 0, DateTimeKind.Utc)
    };

    private async Task<int> CountAsync()
    {
        await using var context = NewContext();

        return await context.Users.CountAsync();
    }

    [Fact]
    public async Task A_user_can_be_found_by_their_directory_identifier()
    {
        var user = NewUser();
        user.LdapId = "uuid-cong-ty-1";
        await new EfUserRepository(NewContext()).TryAddAsync(user);

        var found = await new EfUserRepository(NewContext()).FindByLdapIdAsync("uuid-cong-ty-1");

        Assert.Equal(user.Id, found!.Id);
    }

    [Fact]
    public async Task An_unknown_directory_identifier_finds_nobody()
    {
        await new EfUserRepository(NewContext()).TryAddAsync(NewUser());

        Assert.Null(await new EfUserRepository(NewContext()).FindByLdapIdAsync("khong-co"));
    }

    [Fact]
    public async Task A_directory_identifier_can_belong_to_only_one_account_even_with_a_different_email()
    {
        var first = NewUser("mot@example.com");
        first.LdapId = "uuid-chung";
        var second = NewUser("hai@example.com");
        second.LdapId = "uuid-chung";
        await new EfUserRepository(NewContext()).TryAddAsync(first);

        // Không phải "trùng email" nên không được báo là false êm đẹp: đây là dữ liệu mâu thuẫn, chỉ mục duy nhất chặn lại và lỗi phải lộ ra.
        await Assert.ThrowsAsync<DbUpdateException>(() => new EfUserRepository(NewContext()).TryAddAsync(second));
        Assert.Equal(1, await CountAsync());
    }

    [Fact]
    public async Task Many_accounts_without_a_directory_identifier_are_fine()
    {
        await new EfUserRepository(NewContext()).TryAddAsync(NewUser("mot@example.com"));

        bool added = await new EfUserRepository(NewContext()).TryAddAsync(NewUser("hai@example.com"));

        Assert.True(added);
    }

    /// <summary>Chèn một dòng trước khi context kia lưu: dựng đúng tình huống "request khác vừa đăng ký trúng email này".</summary>
    private sealed class InsertCompetingUserInterceptor(Func<Task> insertCompetitor) : SaveChangesInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await insertCompetitor();

            return result;
        }
    }

    // ---- TryAdd ----

    [Fact]
    public async Task TryAdd_saves_a_new_user_and_returns_true()
    {
        var user = NewUser();

        bool added = await new EfUserRepository(NewContext()).TryAddAsync(user);

        Assert.True(added);
        await using var context = NewContext();
        var stored = await context.Users.SingleAsync();
        Assert.Equal((user.Id, user.Email, user.DisplayName, user.PasswordHash), (stored.Id, stored.Email, stored.DisplayName, stored.PasswordHash));
        Assert.Equal((user.Role, user.CreatedAt), (stored.Role, stored.CreatedAt));
    }

    [Fact]
    public async Task TryAdd_returns_false_and_adds_nothing_when_the_email_is_taken()
    {
        await new EfUserRepository(NewContext()).TryAddAsync(NewUser());

        bool added = await new EfUserRepository(NewContext()).TryAddAsync(NewUser());

        Assert.False(added);
        Assert.Equal(1, await CountAsync());
    }

    [Fact]
    public async Task TryAdd_keeps_the_original_account_untouched_when_the_email_is_taken()
    {
        var original = NewUser(role: UserRole.Admin);
        await new EfUserRepository(NewContext()).TryAddAsync(original);

        await new EfUserRepository(NewContext()).TryAddAsync(NewUser());

        await using var context = NewContext();
        Assert.Equal((original.Id, UserRole.Admin), ((await context.Users.SingleAsync()).Id, (await context.Users.SingleAsync()).Role));
    }

    [Fact]
    public async Task Two_users_with_different_emails_are_both_saved()
    {
        await new EfUserRepository(NewContext()).TryAddAsync(NewUser("a@example.com"));
        await new EfUserRepository(NewContext()).TryAddAsync(NewUser("b@example.com"));

        Assert.Equal(2, await CountAsync());
    }

    [Fact]
    public async Task TryAdd_returns_false_when_another_request_wins_the_race_for_the_same_email()
    {
        // Request kia chèn xong ngay trước lúc request này lưu: lúc kiểm tra thì chưa có, lúc lưu thì chỉ mục duy nhất báo trùng.
        var competitor = NewUser();
        var racingOptions = new DbContextOptionsBuilder<TicketHubDbContext>()
            .UseSqlite(_connection)
            .AddInterceptors(new InsertCompetingUserInterceptor(async () =>
            {
                await using var other = NewContext();
                other.Users.Add(competitor);
                await other.SaveChangesAsync();
            }))
            .Options;

        bool added = await new EfUserRepository(new TicketHubDbContext(racingOptions)).TryAddAsync(NewUser());

        Assert.False(added);
        Assert.Equal(1, await CountAsync());
    }

    [Fact]
    public async Task TryAdd_lets_an_unrelated_database_error_through_instead_of_calling_it_a_duplicate()
    {
        // Tên hiển thị rỗng (null) vi phạm ràng buộc NOT NULL: lỗi lưu nhưng không phải trùng email, không được nuốt.
        var broken = NewUser();
        broken.DisplayName = null!;

        await Assert.ThrowsAsync<DbUpdateException>(() => new EfUserRepository(NewContext()).TryAddAsync(broken));
    }

    [Fact]
    public async Task Failed_add_does_not_poison_the_context_for_the_next_query()
    {
        await using var context = NewContext();
        var repository = new EfUserRepository(context);
        await repository.TryAddAsync(NewUser());

        await repository.TryAddAsync(NewUser());

        Assert.NotNull(await repository.FindByEmailAsync("nguoi.dung@example.com"));
    }

    // ---- FindByEmail ----

    [Fact]
    public async Task FindByEmail_returns_the_matching_user()
    {
        var user = NewUser();
        await new EfUserRepository(NewContext()).TryAddAsync(user);

        var found = await new EfUserRepository(NewContext()).FindByEmailAsync("nguoi.dung@example.com");

        Assert.Equal((user.Id, user.PasswordHash), (found!.Id, found.PasswordHash));
    }

    [Fact]
    public async Task FindByEmail_returns_null_for_an_unknown_email()
    {
        await new EfUserRepository(NewContext()).TryAddAsync(NewUser());

        Assert.Null(await new EfUserRepository(NewContext()).FindByEmailAsync("khac@example.com"));
    }

    [Fact]
    public async Task FindByEmail_returns_null_on_an_empty_table()
    {
        Assert.Null(await new EfUserRepository(NewContext()).FindByEmailAsync("nguoi.dung@example.com"));
    }

    // ---- Vai trò ----

    [Theory]
    [InlineData(UserRole.Customer)]
    [InlineData(UserRole.Organizer)]
    [InlineData(UserRole.Admin)]
    public async Task Role_is_stored_as_its_name_so_the_table_stays_readable(UserRole role)
    {
        await new EfUserRepository(NewContext()).TryAddAsync(NewUser(role: role));

        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT Role FROM Users";

        Assert.Equal(role.ToString(), command.ExecuteScalar());
    }

    [Fact]
    public async Task UpdateRole_changes_the_role_and_returns_true()
    {
        var user = NewUser();
        await new EfUserRepository(NewContext()).TryAddAsync(user);

        bool updated = await new EfUserRepository(NewContext()).UpdateRoleAsync(user.Id, UserRole.Organizer);

        Assert.True(updated);
        await using var context = NewContext();
        Assert.Equal(UserRole.Organizer, (await context.Users.SingleAsync()).Role);
    }

    [Fact]
    public async Task UpdateRole_leaves_other_users_alone()
    {
        var target = NewUser("a@example.com");
        var other = NewUser("b@example.com");
        await new EfUserRepository(NewContext()).TryAddAsync(target);
        await new EfUserRepository(NewContext()).TryAddAsync(other);

        await new EfUserRepository(NewContext()).UpdateRoleAsync(target.Id, UserRole.Admin);

        await using var context = NewContext();
        Assert.Equal(UserRole.Customer, (await context.Users.SingleAsync(u => u.Id == other.Id)).Role);
    }

    [Fact]
    public async Task UpdateRole_returns_false_for_an_unknown_user()
    {
        Assert.False(await new EfUserRepository(NewContext()).UpdateRoleAsync(Guid.NewGuid(), UserRole.Admin));
    }
    // ---- Đăng nhập Google (B8) ----

    private static User NewGoogleUser(string subject, string email = "google.user@example.com") => new()
    {
        Id = Guid.NewGuid(),
        Email = email,
        DisplayName = "Người Google",
        PasswordHash = null,
        GoogleSubject = subject,
        Role = UserRole.Customer,
        CreatedAt = new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc)
    };

    [Fact]
    public async Task A_google_only_account_is_saved_without_a_password_hash()
    {
        var user = NewGoogleUser("108234567890");
        await new EfUserRepository(NewContext()).TryAddAsync(user);

        var stored = await new EfUserRepository(NewContext()).FindByEmailAsync(user.Email);

        Assert.Equal((null, "108234567890"), (stored!.PasswordHash, stored.GoogleSubject));
    }

    [Fact]
    public async Task FindByGoogleSubject_returns_the_account_with_that_subject()
    {
        var user = NewGoogleUser("108234567890");
        await new EfUserRepository(NewContext()).TryAddAsync(user);
        await new EfUserRepository(NewContext()).TryAddAsync(NewGoogleUser("999", "khac@example.com"));

        var found = await new EfUserRepository(NewContext()).FindByGoogleSubjectAsync("108234567890");

        Assert.Equal(user.Id, found!.Id);
    }

    [Fact]
    public async Task FindByGoogleSubject_returns_null_for_an_unknown_subject()
    {
        Assert.Null(await new EfUserRepository(NewContext()).FindByGoogleSubjectAsync("khong-co"));
    }

    [Fact]
    public async Task Password_accounts_have_no_google_subject_and_never_match_a_lookup()
    {
        await new EfUserRepository(NewContext()).TryAddAsync(NewUser());

        Assert.Null(await new EfUserRepository(NewContext()).FindByGoogleSubjectAsync(string.Empty));
    }

    [Fact]
    public async Task Many_accounts_without_a_google_subject_can_coexist()
    {
        var repository = new EfUserRepository(NewContext());
        var second = NewUser();
        second.Email = "hai@example.com";

        var results = new[] { await repository.TryAddAsync(NewUser()), await repository.TryAddAsync(second) };

        Assert.All(results, Assert.True);
    }

    [Fact]
    public async Task The_same_google_account_cannot_be_linked_to_two_users()
    {
        await new EfUserRepository(NewContext()).TryAddAsync(NewGoogleUser("108234567890", "mot@example.com"));

        // Khác email nhưng cùng "sub": chỉ mục duy nhất của GoogleSubject chặn. Đây không phải trùng email nên lỗi phải đi tiếp.
        await Assert.ThrowsAsync<DbUpdateException>(() => new EfUserRepository(NewContext()).TryAddAsync(NewGoogleUser("108234567890", "hai@example.com")));
    }
}
