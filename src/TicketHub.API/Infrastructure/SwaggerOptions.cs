using JetBrains.Annotations;

namespace TicketHub.API.Infrastructure;

/// <summary>Cấu hình trang tài liệu Swagger (mục "Swagger" trong appsettings). Mặc định tắt, chỉ Development và Staging bật.</summary>
[UsedImplicitly(ImplicitUseKindFlags.Assign)]
public class SwaggerOptions
{
    public const string SectionName = "Swagger";

    /// <summary>Bật trang Swagger UI và tài liệu OpenAPI. Tắt ở môi trường thật để không lộ danh sách API ra ngoài.</summary>
    public bool Enabled { get; set; }
}