using AutoMapper;
using TicketHub.Business.Auth.Models;
using TicketHub.Data.Entities;

namespace TicketHub.Business.Auth;

/// <summary>Cấu hình AutoMapper cho người dùng. Vai trò (enum) đổi thành chữ; chuỗi băm mật khẩu không có chỗ nào để sang DTO.</summary>
public class AuthProfile : Profile
{
    public AuthProfile()
    {
        CreateMap<User, UserDto>();
    }
}