using AutoMapper.EquivalencyExpression;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using TicketHub.Business.Auth;
using TicketHub.Business.Common.Behaviors;
using TicketHub.Business.Events;
using TicketHub.Business.Notifications;
using TicketHub.Business.Signing;

namespace TicketHub.Business;

public static class BusinessServiceCollectionExtensions
{
    /// <summary>
    /// Đăng ký MediatR (tự tìm mọi handler trong assembly này, rồi gắn các Pipeline Behavior), AutoMapper (tự tìm mọi Profile)
    /// client webhook (mục Webhook) và phần đăng nhập: băm mật khẩu, cấp JWT (mục Jwt, Password, Seed của <paramref name="configuration"/>).
    /// Repository mà handler cần do tầng Data đăng ký (AddTicketHubData).
    /// </summary>
    public static IServiceCollection AddTicketHubBusiness(this IServiceCollection services, IConfiguration configuration)
    {
        var businessAssembly = typeof(BusinessServiceCollectionExtensions).Assembly;

        services.AddMediatR(mediator =>
        {
            mediator.RegisterServicesFromAssembly(businessAssembly);

            // Thứ tự đăng ký là thứ tự bọc từ ngoài vào trong: Logging -> Validation -> handler.
            mediator.AddOpenBehavior(typeof(LoggingBehavior<,>));
            mediator.AddOpenBehavior(typeof(ValidationBehavior<,>));
        });

        // Không giữ trạng thái (mỗi lần lọc dựng bộ lọc mới) nên dùng chung một thể hiện.
        services.AddSingleton<IDescriptionSanitizer, EventDescriptionSanitizer>();

        // AutoMapper lấy các lớp phụ của nó (ở đây là bước lọc mô tả) từ container DI, và overload AddAutoMapper có hàm cấu hình không tự đăng ký chúng.
        // Quên dòng này thì tạo hoặc sửa sự kiện văn bản lỗi 500 lúc map ("Cannot create an instance"), không lỗi lúc khởi động.
        services.AddTransient<SanitizeDescriptionAction>();

        services.AddAutoMapper(mapper =>
        {
            // AutoMapper.Collection: cho phép map vào danh sách đã có (cập nhật, thêm, bỏ theo cách so khớp mà Profile khai báo).
            mapper.AddCollectionMappers();
            mapper.AddMaps(businessAssembly);
        });

        AddWebhookNotifier(services, configuration);
        AddAuthentication(services, configuration);
        AddXmlSigning(services, configuration);

        return services;
    }

    private static void AddXmlSigning(IServiceCollection services, IConfiguration configuration)
    {
        // Thiếu khóa ký XML hoặc khóa không dùng được thì API dừng ngay lúc khởi động, như khóa ký JWT.
        services.AddOptions<XmlSigningOptions>()
            .Bind(configuration.GetSection(XmlSigningOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // Giữ một khóa RSA suốt đời ứng dụng; DI giải phóng nó khi tắt.
        services.AddSingleton<IXmlSignatureService, XmlSignatureService>();
    }

    private static void AddAuthentication(IServiceCollection services, IConfiguration configuration)
    {
        // Thiếu khóa ký JWT (hoặc khóa quá ngắn) làm API dừng ngay lúc khởi động thay vì chạy mà không ai đăng nhập được.
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<PasswordOptions>()
            .Bind(configuration.GetSection(PasswordOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        AddGoogleLogin(services, configuration);
        AddLdapLogin(services, configuration);
        AddServiceClients(services, configuration);

        services.AddOptions<SeedOptions>()
            .Bind(configuration.GetSection(SeedOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // Đồng hồ đi qua TimeProvider để test đặt được giờ giả (kiểm tra token hết hạn mà không phải chờ).
        services.TryAddSingleton(TimeProvider.System);

        // Singleton: không giữ trạng thái theo request; hasher giữ sẵn một chuỗi băm giả cho đăng nhập email không tồn tại.
        services.AddSingleton<IPasswordHasher, BcryptPasswordHasher>();
        services.AddSingleton<ITokenService, JwtTokenService>();

        services.AddScoped<DevelopmentUserSeeder>();
    }

    private static void AddGoogleLogin(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<GoogleOptions>()
            .Bind(configuration.GetSection(GoogleOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // Tài liệu discovery và khóa công khai của Google tải qua IHttpClientFactory (xem HttpsDocumentRetriever), giữ trong bộ nhớ
        // và tự làm mới. Singleton: mọi request dùng chung một bộ nhớ khóa, không tải lại ở mỗi lần đăng nhập.
        services.AddHttpClient(HttpsDocumentRetriever.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
        services.TryAddSingleton<IConfigurationManager<OpenIdConnectConfiguration>>(serviceProvider => new ConfigurationManager<OpenIdConnectConfiguration>(
            serviceProvider.GetRequiredService<IOptions<GoogleOptions>>().Value.GetMetadataAddress().ToString(),
            new OpenIdConnectConfigurationRetriever(),
            new HttpsDocumentRetriever(serviceProvider.GetRequiredService<IHttpClientFactory>())));
        services.AddSingleton<IGoogleTokenValidator, OidcGoogleTokenValidator>();
    }

    private static void AddLdapLogin(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<LdapOptions>()
            .Bind(configuration.GetSection(LdapOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // Không giữ kết nối nào giữa các request (mỗi lần đăng nhập tự mở và đóng), nên singleton an toàn. Chọn cách cài đặt theo cấu hình:
        // WindowsDomain chỉ có trên Windows (cấu hình sai đã bị chặn lúc khởi động), còn lại dùng LDAP chuẩn chạy mọi hệ điều hành.
        services.AddSingleton<ILdapDirectory>(serviceProvider =>
            serviceProvider.GetRequiredService<IOptions<LdapOptions>>().Value.Provider == LdapProvider.WindowsDomain && OperatingSystem.IsWindows()
                ? ActivatorUtilities.CreateInstance<WindowsDomainDirectory>(serviceProvider)
                : ActivatorUtilities.CreateInstance<NovellLdapDirectory>(serviceProvider));
    }

    private static void AddServiceClients(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ServiceClientsOptions>()
            .Bind(configuration.GetSection(ServiceClientsOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<ServiceAuthOptions>()
            .Bind(configuration.GetSection(ServiceAuthOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddHttpClient(ServiceTokenProvider.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
        services.AddSingleton<IServiceTokenProvider, ServiceTokenProvider>();
    }

    private static void AddWebhookNotifier(IServiceCollection services, IConfiguration configuration)
    {
        // Options pattern: cấu hình sai (ví dụ bật webhook mà thiếu địa chỉ) làm API dừng ngay lúc khởi động.
        services.AddOptions<WebhookOptions>()
            .Bind(configuration.GetSection(WebhookOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // IHttpClientFactory: client có kiểu (typed client). Factory quản lý vòng đời kết nối nên không tự new HttpClient trong code nghiệp vụ.
        services.AddHttpClient<IEventNotifier, WebhookEventNotifier>((serviceProvider, client) =>
        {
            WebhookOptions webhook = serviceProvider.GetRequiredService<IOptions<WebhookOptions>>().Value;

            client.Timeout = TimeSpan.FromSeconds(webhook.TimeoutSeconds);
            client.DefaultRequestHeaders.UserAgent.ParseAdd(WebhookOptions.UserAgent);
        });
    }
}