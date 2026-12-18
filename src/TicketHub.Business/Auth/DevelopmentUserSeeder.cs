using System.ComponentModel.DataAnnotations;
using JetBrains.Annotations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TicketHub.Data.Entities;
using TicketHub.Data.Repositories;

namespace TicketHub.Business.Auth;

/// <summary>Một tài khoản mẫu trong mục "Seed:Users". Chỉ có ở appsettings.Development.json, không bao giờ ở môi trường thật.</summary>
[UsedImplicitly(ImplicitUseKindFlags.Assign)]
public class SeedUserOptions
{
    public string Email { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

/// <summary>Danh sách tài khoản mẫu (mục "Seed"). Mặc định rỗng.</summary>
[UsedImplicitly(ImplicitUseKindFlags.Assign)]
public class SeedOptions : IValidatableObject
{
    public const string SectionName = "Seed";

    public List<SeedUserOptions> Users { get; set; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        for (int index = 0; index < Users.Count; index++)
        {
            SeedUserOptions user = Users[index];
            string prefix = $"Seed:Users:{index}";

            foreach (ValidationResult error in AuthRules.ValidateEmail(user.Email, $"{prefix}:Email")
                         .Concat(AuthRules.ValidateNewPassword(user.Password, $"{prefix}:Password"))
                         .Concat(AuthRules.ValidateRole(user.Role, $"{prefix}:Role")))
            {
                yield return error;
            }
        }
    }
}

/// <summary>
/// Tạo vài tài khoản mẫu (Admin, Ban tổ chức, Khách) khi chạy Development, để thử phân quyền mà không phải tạo tay rồi sửa vai trò trong database.
/// Chạy cùng cờ <c>Database:SeedSampleData</c> với dữ liệu sự kiện mẫu. Tài khoản đã có thì giữ nguyên (không đè mật khẩu hay vai trò).
/// </summary>
public class DevelopmentUserSeeder(
    IUserRepository repository,
    IPasswordHasher passwordHasher,
    IOptions<SeedOptions> options,
    TimeProvider timeProvider,
    ILogger<DevelopmentUserSeeder> logger)
{
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        int created = 0;

        foreach (SeedUserOptions seed in options.Value.Users)
        {
            AuthRules.TryParseRole(seed.Role, out UserRole role);

            var user = new User
            {
                Id = Guid.NewGuid(),
                Email = AuthRules.NormalizeEmail(seed.Email),
                DisplayName = seed.DisplayName.Trim(),
                PasswordHash = passwordHasher.Hash(seed.Password),
                Role = role,
                CreatedAt = timeProvider.GetUtcNow().UtcDateTime
            };

            if (await repository.TryAddAsync(user, cancellationToken))
            {
                created++;
            }
        }

        // Chỉ log số lượng, không log email hay mật khẩu.
        logger.LogInformation("Đã nạp {Created}/{Total} tài khoản mẫu.", created, options.Value.Users.Count);
    }
}