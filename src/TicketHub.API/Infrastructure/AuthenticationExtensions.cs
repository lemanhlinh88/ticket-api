using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;
using TicketHub.Business.Auth;

namespace TicketHub.API.Infrastructure;

public static class AuthenticationExtensions
{
    private const string BearerSchemeName = "Bearer";

    /// <summary>
    /// Bật xác thực bằng JWT. Luật kiểm tra token lấy từ <see cref="JwtOptions"/> (cùng nguồn với nơi cấp token),
    /// nên khóa ký, issuer và audience chỉ cấu hình một lần.
    /// </summary>
    public static IServiceCollection AddTicketHubAuthentication(this IServiceCollection services)
    {
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();

        // Cấu hình JwtBearer sau cùng, khi đã có IOptions<JwtOptions> (đã bind và kiểm tra lúc khởi động).
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwt) =>
            {
                // Giữ nguyên tên claim ngắn trong token ("sub", "role"), không để .NET đổi ngầm sang tên dài của ClaimTypes.
                bearer.MapInboundClaims = false;
                bearer.TokenValidationParameters = jwt.Value.CreateValidationParameters();
            });

        services.AddAuthorization();

        return services;
    }

    /// <summary>Thêm nút Authorize vào Swagger UI để dán token vào thử các endpoint cần đăng nhập.</summary>
    public static IServiceCollection AddTicketHubSwagger(this IServiceCollection services)
    {
        services.AddSwaggerGen(options =>
        {
            options.AddSecurityDefinition(BearerSchemeName, new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "Dán access token lấy từ POST /api/v1/auth/login (không cần gõ chữ Bearer)."
            });

            // Chỉ endpoint cần đăng nhập mới hiện ổ khóa; endpoint ai cũng gọi được (xem sự kiện, đăng ký, đăng nhập) thì không.
            options.OperationFilter<AuthorizeOperationFilter>();
        });

        return services;
    }

    /// <summary>Gắn yêu cầu "Bearer" vào những operation của Swagger có <c>[Authorize]</c> mà không có <c>[AllowAnonymous]</c>.</summary>
    private sealed class AuthorizeOperationFilter : IOperationFilter
    {
        public void Apply(OpenApiOperation operation, OperationFilterContext context)
        {
            IList<object> metadata = context.ApiDescription.ActionDescriptor.EndpointMetadata;
            bool needsLogin = metadata.OfType<IAuthorizeData>().Any() && !metadata.OfType<IAllowAnonymous>().Any();

            if (!needsLogin)
            {
                return;
            }

            operation.Security ??= [];
            operation.Security.Add(new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference(BearerSchemeName, context.Document)] = []
            });
        }
    }
}