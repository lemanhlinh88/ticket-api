using System.Security.Claims;
using TicketHub.Business.Auth;

namespace TicketHub.API.Infrastructure;

/// <summary>Đọc thông tin người đang gọi API từ claim trong token đã được middleware xác thực.</summary>
public static class CurrentUser
{
    /// <summary>Id người dùng (claim "sub"). False khi request không có token hợp lệ hoặc token không mang id đúng dạng.</summary>
    public static bool TryGetId(this ClaimsPrincipal principal, out Guid id) =>
        Guid.TryParse(principal.FindFirstValue(AuthClaims.Subject), out id);
}