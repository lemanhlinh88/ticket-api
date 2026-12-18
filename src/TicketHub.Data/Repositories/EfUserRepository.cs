using Microsoft.EntityFrameworkCore;
using TicketHub.Data.Entities;
using TicketHub.Data.Persistence;

namespace TicketHub.Data.Repositories;

/// <summary>Cài đặt <see cref="IUserRepository"/> bằng EF Core.</summary>
public class EfUserRepository(TicketHubDbContext context) : IUserRepository
{
    public Task<User?> FindByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default) =>
        context.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == normalizedEmail, cancellationToken);

    public async Task<bool> TryAddAsync(User user, CancellationToken cancellationToken = default)
    {
        if (await context.Users.AnyAsync(u => u.Email == user.Email, cancellationToken))
        {
            return false;
        }

        context.Users.Add(user);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            // Hai request đăng ký cùng email có thể cùng qua bước kiểm tra ở trên; chỉ mục duy nhất chặn request đến sau.
            // Không đọc mã lỗi riêng của SQL Server mà hỏi lại: email đã có người dùng thì đó là lý do, còn không thì lỗi khác phải đi tiếp.
            context.Entry(user).State = EntityState.Detached;

            if (await context.Users.AnyAsync(u => u.Email == user.Email, cancellationToken))
            {
                return false;
            }

            throw;
        }
    }

    public async Task<bool> UpdateRoleAsync(Guid id, UserRole role, CancellationToken cancellationToken = default)
    {
        int updated = await context.Users.Where(u => u.Id == id).ExecuteUpdateAsync(setters => setters.SetProperty(u => u.Role, role), cancellationToken);

        return updated > 0;
    }
}