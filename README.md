# ticket-api – Backend TicketHub (.NET 10)

Dự án học theo kế hoạch "Kế hoạch học TicketHub". Hiện đang ở **bước B12**: API CRUD sự kiện lưu trong SQL Server qua EF Core, tách thành Command và Query bằng MediatR (Pipeline Behavior kiểm tra dữ liệu và ghi log), map dữ liệu bằng AutoMapper, quản lý danh sách hạng vé của từng sự kiện, có Swagger và versioning theo URL, bộ unit test phủ toàn bộ code có logic (đo bằng coverlet), cấu hình theo môi trường bằng Options pattern, một client webhook dùng IHttpClientFactory, và đăng ký, đăng nhập bằng BCrypt + JWT với ba vai trò (Khách, Ban tổ chức, Admin), đăng nhập bằng Google (OpenID Connect), client credentials cho dịch vụ gọi dịch vụ, và đăng nhập bằng tài khoản công ty qua LDAP (OpenLDAP trong Docker, hoặc miền Windows khi chạy trên Windows), mô tả sự kiện dạng HTML được lọc trước khi lưu để chặn XSS, lấy secret (chuỗi kết nối, khóa ký JWT...) từ Vault thay vì file cấu hình, và xuất tập tin cấu hình vé ký số XML để bên khác kiểm tra.

## Chạy

Cần một SQL Server. Cách 1: Docker (cấu hình sẵn trong docker-compose.yml):

```bash
docker compose up -d sqlserver
dotnet restore
dotnet run --project src/TicketHub.API
```

Muốn thử cả đăng nhập LDAP (B9) thì bật thêm OpenLDAP: `docker compose up -d openldap` (xem mục B9), và lấy secret từ Vault (B11) thì `docker compose up -d vault` (xem mục B11).

Cách 2: không có Docker thì dùng SQL Server LocalDB (đi kèm Visual Studio), ghi đè chuỗi kết nối bằng biến môi trường (PowerShell):

```powershell
$env:ConnectionStrings__TicketHub = 'Server=(localdb)\MSSQLLocalDB;Database=TicketHub;Trusted_Connection=True;TrustServerCertificate=True'
dotnet run --project src/TicketHub.API
```

Khi chạy Development, API tự tạo database và áp dụng migration, rồi nạp 6 sự kiện mẫu (`src/TicketHub.Data/Seed/SampleDataSeeder.cs`) nếu bảng Events còn trống, vì `appsettings.Development.json` bật hai cờ `Database:ApplyMigrationsOnStartup` và `Database:SeedSampleData`. Chuỗi kết nối cũng nằm ở file đó (mật khẩu chỉ dùng cho máy học, trùng với `docker-compose.yml`); môi trường khác phải đặt `ConnectionStrings__TicketHub`, không có thì API dừng ngay khi khởi động. Chi tiết ở mục Cấu hình theo môi trường (B6).

`GET /api/v1/events?search=…` lọc theo tên hoặc địa điểm, không phân biệt hoa thường và dấu (`hoi thao` khớp `Hội thảo`, `dem nhac` khớp `Đêm nhạc`): cột tên dùng collation `Latin1_General_100_CI_AI` của SQL Server nên việc so khớp nằm trong câu `LIKE`. Có thể gọi thử bằng file `src/TicketHub.API/TicketHub.API.http` (Visual Studio hoặc Rider).

Chạy test:

```bash
dotnet test
```

Đo độ phủ (coverage) và xem báo cáo HTML:

```powershell
./scripts/coverage.ps1
```

## Cấu trúc (giống uni-qa)

| Project | Vai trò | Tương ứng uni-qa |
| --- | --- | --- |
| `src/TicketHub.Shared` | Code dùng chung | QA.Shared |
| `src/TicketHub.Data` | Entity, DbContext, migration, repository | QA.Data |
| `src/TicketHub.Business` | Command, Query, handler MediatR, pipeline behavior, EventProfile (AutoMapper) | QA.Business |
| `src/TicketHub.API` | Controller, cấu hình | QA.API |
| `tests/TicketHub.UnitTests` | xunit + Moq | UniQA.UnitTests |

`Directory.Build.props` đặt chung `net10.0`, nullable và implicit usings cho mọi project.

## Migration (EF Core)

Công cụ `dotnet-ef` nằm trong `dotnet-tools.json` (cùng phiên bản với gói EF Core):

```bash
dotnet tool restore
# Sau khi sửa entity hoặc cấu hình trong src/TicketHub.Data/Persistence:
dotnet ef migrations add TenMigration --project src/TicketHub.Data --startup-project src/TicketHub.API --output-dir Migrations
dotnet ef database update --project src/TicketHub.Data --startup-project src/TicketHub.API
```

## Việc còn lại của B1 (tự làm để học)

- Thêm `EventsV2Controller` với `[ApiVersion("2.0")]` trả thêm trường mới, ví dụ `EndsAt`.
- Thêm package `Asp.Versioning.Mvc.ApiExplorer` để Swagger tách tài liệu riêng cho v1 và v2.

## Mô hình dữ liệu (B2)

- Ba bảng `Venues`, `Events`, `TicketTypes` **không có khóa ngoại**, và entity **không có navigation**: `Event` chỉ giữ `VenueId`, `TicketType` chỉ giữ `EventId` (cột Guid thường, có chỉ mục để truy vấn nhanh). EF Core không biết quan hệ nào giữa chúng.
- `EfEventRepository` tự ghép dữ liệu bằng truy vấn tường minh và trả `EventDetails` (sự kiện + địa điểm + hạng vé): danh sách tốn 3 truy vấn cho cả danh sách, tìm kiếm dùng `join`.
- Vì CSDL không ràng buộc, code phải tự giữ toàn vẹn: `DeleteAsync` xóa hạng vé rồi xóa sự kiện trong một transaction; tên địa điểm là duy nhất nên tạo sự kiện ở nơi đã có thì dùng lại dòng cũ. Địa điểm không còn sự kiện nào thì vẫn nằm lại trong bảng (chưa có chức năng dọn). Sự kiện trỏ tới địa điểm đã mất thì hiện tên địa điểm rỗng.
- JSON trả ra vẫn có `name`, `startsAt`, `venue`, `price` như B1 (`price` là giá thấp nhất trong các hạng vé), và từ B4 có thêm `ticketTypes` (`id`, `name`, `price`, `quantity`).

## CQRS và pipeline (B3)

- Controller chỉ gửi request qua `ISender`: `GetEventsQuery`, `GetEventByIdQuery` (chỉ đọc) và `CreateEventCommand`, `UpdateEventCommand`, `DeleteEventCommand` (làm thay đổi dữ liệu). Mỗi request nằm cùng file với handler của nó, handler là lớp lồng `Handler` bên trong (ví dụ `CreateEventCommand.Handler` trong `Commands/CreateEventCommand.cs`). Dữ liệu tạo và sửa được gói trong `CreateEventModel` và `UpdateEventModel`; command chỉ giữ model (và Id khi sửa).
- Mọi request đi qua hai Pipeline Behavior theo thứ tự đăng ký (`BusinessServiceCollectionExtensions`): `LoggingBehavior` (log tên request và thời gian, không log nội dung) rồi `ValidationBehavior` (kiểm tra dữ liệu, sai thì handler không chạy).
- Luật kiểm tra nằm ở `EventRules` (tên và địa điểm không rỗng và không vượt độ dài cột, có thời gian bắt đầu, giá ≥ 0). Sai thì API trả **400** dạng ProblemDetails kèm lỗi theo từng trường, do `ValidationExceptionHandler` đổi từ `RequestValidationException`.
- MediatR 13 trở lên in cảnh báo thiếu license key khi khởi động; được phép cho phát triển và thử nghiệm, chỉ cần license khi chạy production.

## AutoMapper và hạng vé (B4)

- `EventProfile` (AutoMapper) khai báo mọi phép map của sự kiện: `CreateEventModel` / `UpdateEventModel` sang `EventDetails`, và `EventDetails` sang `EventDto`. Handler chỉ gọi `mapper.Map`, không còn code map tay. Có test `AssertConfigurationIsValid` để báo ngay khi thiếu hoặc sai một thuộc tính được map.
- Thân `POST`/`PUT` có thể gửi `ticketTypes` (danh sách `name`, `price`, `quantity`):
  - **Không gửi** (như B1): `price` được ghi vào hạng vé `Phổ thông` (tạo mới với 100 vé nếu chưa có). Khi sửa, các hạng vé khác giữ nguyên.
  - **Có gửi**: danh sách đó là toàn bộ hạng vé của sự kiện, `price` không dùng nữa. Khi sửa, hạng trùng tên (không phân biệt hoa thường) được cập nhật và giữ nguyên Id, hạng mới được thêm, hạng không còn trong danh sách bị xóa, danh sách rỗng nghĩa là xóa hết.
- Việc cập nhật danh sách lồng nhau do **AutoMapper.Collection** làm: `UpdateEventCommand` nạp sự kiện hiện có rồi map vào đúng danh sách đó, cách so khớp hạng vé (theo tên) khai báo bằng `EqualityComparison` trong profile. Repository sau đó đưa database về đúng danh sách (khớp theo Id, không có thì theo tên) và xóa hạng không còn.
- Luật kiểm tra hạng vé (`EventRules`): tên không rỗng, tối đa 100 ký tự và không trùng trong cùng sự kiện, giá và số vé không âm. Sai thì trả 400 với tên trường dạng `TicketTypes[1].Name`.
- AutoMapper 15 trở lên cũng in cảnh báo thiếu license key khi khởi động, giống MediatR; được phép cho phát triển và thử nghiệm.
## Unit test và độ phủ (B5)

- **Bộ công cụ:** xunit 2.9.3, Moq 4.21.0, EF Core Sqlite (SQLite trong RAM), coverlet.collector 10.1.0; báo cáo HTML do `dotnet-reportgenerator-globaltool` (khai báo trong `dotnet-tools.json`, `dotnet tool restore` là có).
- **Test theo từng tầng:**
  - Handler (`EventCommandAndQueryHandlersTests`): Moq thay repository, AutoMapper thật.
  - Luật kiểm tra, behavior, bộ xử lý lỗi 400 (`EventRulesTests`, `ValidationBehaviorTests`, `LoggingBehaviorTests`, `ValidationExceptionHandlerTests`) và cả đường gửi request qua MediatR thật (`MediatorPipelineTests`).
  - Map dữ liệu (`EventProfileTests`, có `AssertConfigurationIsValid`).
  - Repository trên SQLite (`EfEventRepositoryTests`), seeder (`SampleDataSeederTests`), đăng ký DI và hình dạng mô hình dữ liệu (`DataLayerSetupTests`: không khóa ngoại, chỉ mục duy nhất, collation, tự thử lại).
  - Controller (`EventsControllerTests`): kiểm mã HTTP 200/201/204/404 và việc gói request đúng Command, Query.
- **Số liệu:** đến B5 là 131 test, phủ 100% số dòng. Từ B7 có thêm test tích hợp chạy cả API trong bộ nhớ, xem số liệu mới nhất ở mục B7 bên dưới.
- **Loại khỏi độ phủ** (`tests/TicketHub.UnitTests/coverlet.runsettings`): thư mục `Migrations` (code EF sinh) và `Program.cs` (chỉ lắp dịch vụ, kiểm bằng cách chạy API thật). Muốn đo cả hai thì sửa `ExcludeByFile`.
- **Giới hạn của SQLite:** không có collation `Latin1_General_100_CI_AI` của SQL Server, nên việc tìm không dấu (`hoi thao` ra `Hội thảo`) chỉ kiểm được trên SQL Server thật. Test chỉ kiểm collation có được khai báo trên model.
- Độ phủ 100% là số dòng đã chạy qua chứ chưa chắc đã kiểm đúng; vì vậy test viết theo hành vi (mã trả về, dữ liệu lưu) chứ không theo từng dòng code.
## Cấu hình theo môi trường (B6)

**Thứ tự đọc cấu hình** (lớp sau ghi đè lớp trước): `appsettings.json` → `appsettings.{Môi trường}.json` → user-secrets (chỉ Development) → biến môi trường → tham số dòng lệnh. Môi trường lấy từ biến `ASPNETCORE_ENVIRONMENT` (`dotnet run` mặc định là Development nhờ `launchSettings.json`; thêm `--no-launch-profile` khi muốn thử môi trường khác). Toàn bộ được gộp vào một `IConfiguration` ngay lúc `WebApplication.CreateBuilder(args)` chạy.

| Mục | Khóa | Mặc định | Development | Staging | Production |
| --- | --- | --- | --- | --- | --- |
| Database | `ApplyMigrationsOnStartup` | tắt | **bật** | tắt | tắt |
| Database | `SeedSampleData` | tắt | **bật** | tắt | tắt |
| Database | `MaxRetryCount` / `MaxRetryDelaySeconds` | 6 / 30 | mặc định | mặc định | 3 / 10 |
| Database | `CommandTimeoutSeconds` | 30 | mặc định | mặc định | mặc định |
| Swagger | `Enabled` | tắt | **bật** | **bật** | tắt |
| Webhook | `Enabled`, `Url`, `TimeoutSeconds` | tắt, rỗng, 5 | mặc định | mặc định | mặc định |
| Jwt | `Issuer`, `Audience`, `ExpiryMinutes` | TicketHub, TicketHub.Client, 60 | mặc định | mặc định | mặc định |
| Jwt | `SigningKey` | **không có** (bắt buộc, từ 32 byte) | khóa riêng cho máy học | phải đặt `Jwt__SigningKey` | phải đặt `Jwt__SigningKey` |
| Password | `WorkFactor` (BCrypt) | 12 | mặc định | mặc định | mặc định |
| Seed | `Users` (tài khoản mẫu) | rỗng | 3 tài khoản (Admin, Ban tổ chức, Khách) | rỗng | rỗng |
| Logging | `LogLevel:Default` | Information | Information | Information | Warning (riêng `TicketHub` là Information) |

- **Options pattern:** mỗi tầng tự đăng ký mục cấu hình của mình: `DatabaseOptions` (tầng Data), `WebhookOptions` (tầng Business), `SwaggerOptions` (API). Mỗi lớp có giá trị mặc định, ràng buộc (`[Range]`, và với webhook là địa chỉ http/https hợp lệ khi bật) và được kiểm tra ngay lúc khởi động (`ValidateOnStart`): đặt sai thì API không chạy và nói rõ khóa nào sai, ví dụ `Database__MaxRetryCount=99`. Code nghiệp vụ không đọc khóa bằng chuỗi mà xin `IOptions<T>` qua DI.
- **Thêm một setting mới:** thêm thuộc tính vào lớp Options tương ứng, thêm khóa cùng tên vào `appsettings.json` (và file môi trường nếu cần giá trị khác), rồi dùng qua `IOptions<T>`. Không phải sửa chỗ `Bind`.
- **Cờ thay cho tên môi trường:** việc tự migrate, nạp dữ liệu mẫu và bật Swagger không còn kiểm tra `IsDevelopment()` trong `Program.cs` mà đọc cờ cấu hình, nên đổi hành vi một môi trường chỉ cần sửa file hoặc đặt biến, không sửa code. Môi trường thật mặc định không tự migrate: chạy `dotnet ef database update` hoặc script migration có kiểm soát.
- **Biến môi trường:** hai dấu gạch dưới thay cho dấu hai chấm, ví dụ `Database__MaxRetryCount=1`, `Webhook__Enabled=true`, `ConnectionStrings__TicketHub=...`.
- **Không có secret trong file dùng chung:** chuỗi kết nối, khóa ký JWT và tài khoản mẫu chỉ nằm trong `appsettings.Development.json` (giá trị dùng cho máy học), các file còn lại không có; địa chỉ webhook cũng không bao giờ ghi vào file vì có thể chứa mã bí mật. Có test giữ điều này. Về sau B11 đưa chuỗi kết nối vào Vault.
- **Thử Production trên máy:**

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Production'
$env:ConnectionStrings__TicketHub = 'Server=localhost,1433;Database=TicketHub;User Id=sa;Password=...;TrustServerCertificate=True'
dotnet run --project src/TicketHub.API --no-launch-profile
```

## Webhook và IHttpClientFactory (B6)

- Khi tạo, sửa hoặc xóa sự kiện thành công, handler tương ứng gọi `IEventNotifier`; bản `WebhookEventNotifier` gửi `POST` JSON tới `Webhook:Url` dạng `{"event":"…","occurredAt":"…(UTC)","data":{…}}`, kèm tiêu đề `User-Agent: TicketHub-Webhook/1.0`. Mặc định tắt. Bật thử: `Webhook__Enabled=true` và `Webhook__Url=http://localhost:9099/hook`.

| Thao tác | Handler | Tên `event` | `data` | Khi nào báo |
| --- | --- | --- | --- | --- |
| Tạo | `CreateEventCommand` | `event.created` | sự kiện vừa tạo, gồm hạng vé | sau khi lưu thành công |
| Sửa | `UpdateEventCommand` | `event.updated` | sự kiện **sau khi sửa**, gồm danh sách hạng vé mới | sau khi lưu thành công; không báo nếu Id không tồn tại hoặc sự kiện vừa bị xóa lúc lưu |
| Xóa | `DeleteEventCommand` | `event.deleted` | chỉ có `{"id":"…"}` vì sự kiện đã mất | sau khi xóa thành công; không báo nếu Id không tồn tại |

  Lưu hoặc xóa thất bại (ném lỗi) thì không báo gì.
- Client là **typed client** đăng ký bằng `services.AddHttpClient<IEventNotifier, WebhookEventNotifier>(...)`: `IHttpClientFactory` lo vòng đời kết nối (dùng lại kết nối, đổi DNS định kỳ), còn timeout và User-Agent đặt một chỗ ở lúc đăng ký. Code nghiệp vụ không tự `new HttpClient()`.
- **Làm kiểu "cố gắng hết sức":** lỗi mạng, quá thời gian hay mã trả về khác 2xx chỉ ghi log Warning, không làm hỏng thao tác tạo, sửa hay xóa (đã thử với webhook không ai nghe). Log chỉ ghi mã trả về, tên sự kiện và Id, không ghi địa chỉ vì nó có thể chứa mã bí mật. Request bị người dùng hủy thì vẫn được truyền đi chứ không bị nuốt.
- **Giới hạn đã biết:** webhook gọi ngay trong request (tạo, sửa, xóa) nên có thể cộng thêm tối đa `Webhook:TimeoutSeconds`; B23 (RabbitMQ) sẽ đưa việc này ra ngoài request. Chưa có thử lại hay ký (HMAC): B18 (ExternalClients, retry, timeout) làm tiếp phần client gọi dịch vụ ngoài.
- **JetBrains.Annotations:** gói chỉ dùng lúc biên dịch (`PrivateAssets=all`); hiện dùng `[UsedImplicitly]` cho các lớp Options vì chúng chỉ được gán giá trị bằng reflection khi bind cấu hình, để IDE không báo "không dùng".
## Đăng ký, đăng nhập và phân quyền (B7)

**Luồng chung:** đăng ký (`POST /api/v1/auth/register`) tạo tài khoản Khách → đăng nhập (`POST /api/v1/auth/login`) trả `accessToken` (JWT) → các request sau gửi tiêu đề `Authorization: Bearer <token>` → API kiểm tra token rồi mới xét quyền theo vai trò.

| Endpoint | Ai được gọi | Kết quả |
| --- | --- | --- |
| `GET /api/v1/events`, `GET /api/v1/events/{id}` | mọi người | 200 |
| `POST`, `PUT`, `DELETE /api/v1/events…` | Ban tổ chức, Admin | 201/204; không có token **401**; sai vai trò **403** |
| `POST /api/v1/auth/register` | mọi người | 201 (luôn là Khách); email đã dùng **409**; dữ liệu sai **400** |
| `POST /api/v1/auth/login` | mọi người | 200 kèm token; sai email hoặc mật khẩu **401** (cùng một thông báo) |
| `GET /api/v1/auth/me` | đã đăng nhập | 200 (đọc từ token, không hỏi database) |
| `PUT /api/v1/users/{id}/role` | Admin | 204; không có người dùng **404**; vai trò sai hoặc tự đổi của chính mình **400** |

- **Băm mật khẩu (BCrypt.Net-Next):** database chỉ lưu chuỗi băm (60 ký tự, đã gồm muối ngẫu nhiên và hệ số công việc), không lưu mật khẩu. Dùng bản `Enhanced` (băm SHA-384 trước khi BCrypt) vì BCrypt gốc chỉ đọc 72 byte đầu của mật khẩu. Hệ số mặc định 12 (cấu hình `Password:WorkFactor`). Mật khẩu từ 8 đến 128 ký tự.
- **Chống dò tài khoản:** sai mật khẩu và email không tồn tại trả đúng cùng một phản hồi; khi không có tài khoản, API vẫn băm một chuỗi giả để thời gian phản hồi không tiết lộ email nào đã đăng ký. Đăng ký email trùng thì không tránh được việc lộ (phải báo 409).
- **JWT (System.IdentityModel.Tokens.Jwt):** ký HMAC-SHA256, mang `sub` (Id), `email`, `name`, `role`, `jti`, hạn `Jwt:ExpiryMinutes`. Luật kiểm tra token (`JwtOptions.CreateValidationParameters`) đặt một chỗ cho cả nơi cấp lẫn middleware: kiểm tra chữ ký, issuer, audience, hạn (lệch đồng hồ tối đa 30 giây), và **ghim thuật toán vào HS256** nên token tự khai thuật toán khác (kể cả `none`) bị từ chối. Có test cho các kiểu giả mạo: sai khóa, sửa nội dung, không chữ ký, sai thuật toán, hết hạn.
- **Khóa ký:** bắt buộc, tối thiểu 32 byte; thiếu hoặc ngắn thì API không khởi động. Development có khóa riêng cho máy học; Staging và Production phải đặt biến môi trường `Jwt__SigningKey` (B11 sẽ chuyển vào Vault).
- **Vai trò:** `Customer` (Khách), `Organizer` (Ban tổ chức), `Admin`. Tự đăng ký luôn là Khách (vai trò không đọc từ dữ liệu client). Chỉ Admin đổi được vai trò, và không tự đổi của chính mình để không khóa mất quyền quản trị. Vai trò nằm trong token nên đổi vai trò chỉ có hiệu lực ở **lần đăng nhập sau** (token cũ giữ vai trò cũ tới khi hết hạn).
- **Tài khoản mẫu (Development):** khi `Database:SeedSampleData` bật, API tạo 3 tài khoản từ mục `Seed:Users` của `appsettings.Development.json` (email, vai trò và mật khẩu xem trong file đó). Tài khoản đã có thì giữ nguyên.
- **Tạo Admin đầu tiên ở môi trường thật:** chưa có endpoint (cố ý, vì không có cách an toàn để tự phong Admin qua API). Đăng ký tài khoản bình thường rồi đổi vai trò thẳng trong database: `UPDATE Users SET Role = 'Admin' WHERE Email = '...'`.
- **Swagger:** có nút Authorize (dán token lấy từ login); chỉ endpoint cần đăng nhập mới hiện ổ khóa.
- **Cấu trúc:** `Business/Auth` (băm mật khẩu, cấp token, ba command, seeder), `Data` (entity `User`, bảng `Users` với chỉ mục email duy nhất và không có khóa ngoại, `EfUserRepository`), `API` (`AuthController`, `UsersController`, cấu hình JwtBearer). Email được chuẩn hóa (cắt khoảng trắng, chữ thường) trước khi lưu và tra cứu.
- **Test:** ngoài test đơn vị, `TicketHubApiFactory` chạy cả API thật (middleware, controller, MediatR, JWT) trong bộ nhớ với SQLite để kiểm tra mã 401/403, thứ tự xác thực rồi phân quyền, và vòng đăng ký, đăng nhập, đổi vai trò. Số liệu khi hoàn thành B8: 572 test, phủ 100% số dòng và khoảng 96% số nhánh (đo bằng `./scripts/coverage.ps1`).

**Giới hạn đã biết (chưa làm trong B7):**
- Chưa có refresh token và chưa thu hồi được token đã cấp: token hết hạn mới hết hiệu lực (mặc định 60 phút).
- Chưa giới hạn số lần đăng nhập sai (rate limiting, khóa tạm tài khoản), nên có thể bị dò mật khẩu bằng cách thử liên tục. Cần làm trước khi đưa ra môi trường thật.
- Chưa xác minh email, chưa có quên mật khẩu hay đổi mật khẩu.
- Sự kiện chưa có chủ sở hữu: mọi Ban tổ chức đều sửa, xóa được mọi sự kiện.
- Tài khoản công ty qua LDAP: xem mục B9 bên dưới.

## Đăng nhập Google và client credentials (B8)

Hai luồng OAuth 2.0 / OpenID Connect khác nhau, cùng tạo ra JWT mà phần còn lại của API đã biết kiểm tra.

### 1. Đăng nhập bằng Google (OIDC)
`POST /api/v1/auth/google` với `{ "idToken": "...", "nonce": "..." }`.

**Luồng:** trình duyệt chuyển người dùng sang Google (client lo bước này, F15 sẽ làm bằng oidc-client) → Google trả `id_token` cho trình duyệt → trình duyệt gửi `id_token` cho API → API kiểm tra rồi cấp **JWT của chính TicketHub**. Nhờ vậy mọi endpoint phía sau chỉ phải hiểu một loại token.

**API kiểm tra `id_token` như thế nào** (`OidcGoogleTokenValidator`, dùng `Microsoft.IdentityModel.Protocols.OpenIdConnect`):
- Tải tài liệu discovery ở `{Google:Authority}/.well-known/openid-configuration` rồi lấy khóa công khai ở `jwks_uri`. Khóa được giữ trong bộ nhớ và tự làm mới; khi Google xoay khóa (token ký bằng khóa mới chưa có trong bộ nhớ) thì làm mới đúng một lần rồi thử lại. Token rác với khóa đã biết thì không làm API gọi sang Google.
- Kiểm tra chữ ký **RS256** (ghim thuật toán, nên token tự khai HS256 dùng khóa công khai làm secret, hay token không chữ ký, đều bị từ chối), `iss` (cả hai dạng `https://accounts.google.com` và `accounts.google.com`), `aud` (phải là `Google:ClientId` của mình, nếu không token Google cấp cho ứng dụng khác của kẻ gian cũng vào được) và hạn dùng (lệch đồng hồ tối đa 30 giây).
- `nonce`: nếu client gửi lên thì `id_token` phải mang đúng giá trị đó (chống phát lại). Client nên luôn gửi.
- Chỉ tải tài liệu qua **https**, qua `IHttpClientFactory` (timeout 10 giây).

**Tìm hoặc tạo tài khoản:**
- Nhận ra người dùng bằng `sub` của Google (cột `GoogleSubject`, duy nhất), **không** bằng email: email có thể đổi ở Google, `sub` thì không. Đổi email ở Google không tạo tài khoản mới và không làm mất tài khoản cũ.
- Lần đầu: tạo tài khoản **Khách**, không có mật khẩu (`PasswordHash` null, nên đăng nhập bằng mật khẩu luôn thất bại). Đổi vai trò sau đó vẫn qua `PUT /users/{id}/role`.
- Phải có `email_verified = true`, không thì **403**.
- **Không tự gộp** vào tài khoản đã đăng ký bằng mật khẩu cùng email (**409**). Email đăng ký bằng mật khẩu chưa được xác minh: nếu gộp, kẻ gian đăng ký trước bằng email của nạn nhân sẽ giữ được quyền vào tài khoản mà nạn nhân tưởng là của mình.

| Kết quả | Khi nào |
| --- | --- |
| 200 | Thành công, trả JWT giống `/auth/login` |
| 400 | Thiếu hoặc `id_token` quá 8192 ký tự |
| 401 | `id_token` không hợp lệ (sai chữ ký, sai `aud`, hết hạn, sai `nonce`...) |
| 403 | Google không xác nhận email |
| 404 | Tính năng đang tắt |
| 409 | Email đã thuộc tài khoản đăng ký bằng mật khẩu |

**Bật tính năng:** tạo "OAuth client ID" kiểu Web application ở Google Cloud Console, rồi đặt `Google:Enabled=true` và `Google:ClientId` (biến môi trường `Google__Enabled`, `Google__ClientId`). ClientId không phải bí mật. Mặc định **tắt** ở mọi file cấu hình. Test dùng một "Google giả" (cặp khóa RSA của test) nên không cần tài khoản Google; **chưa thử với Google thật** vì cần ClientId của bạn.

### 2. Client credentials (dịch vụ gọi dịch vụ)
Không có người dùng: một dịch vụ tự chứng minh bằng `client_id` và `client_secret` rồi nhận token có vai trò `Service` (RFC 6749 mục 4.4).

`POST /connect/token` (form `application/x-www-form-urlencoded`, không có số phiên bản theo quy ước OIDC):
```
grant_type=client_credentials
```
- **Client xác thực** bằng tiêu đề `Authorization: Basic base64(client_id:client_secret)` (khuyến nghị; cả hai phần mã hóa dạng form trước khi ghép) hoặc bằng `client_id` và `client_secret` trong form. Gửi cả hai cách cùng lúc là `invalid_request`.
- **Thành công:** `{ "access_token": "...", "token_type": "Bearer", "expires_in": 900 }`, kèm `Cache-Control: no-store`. Token sống `ServiceClients:TokenExpiryMinutes` (mặc định 15 phút), có claim `sub` và `client_id` bằng mã client, `role` là `Service`, không có email hay tên.
- **Lỗi** theo RFC 6749: `invalid_client` (401, kèm `WWW-Authenticate: Basic` nếu client dùng tiêu đề Basic), `invalid_request`, `unsupported_grant_type`, `invalid_scope` (400). Client không tồn tại và secret sai cho phản hồi giống hệt nhau, và API vẫn băm một chuỗi giả để thời gian phản hồi không lộ client nào có thật. Chưa có scope nào nên gửi `scope` là `invalid_scope`.
- **Danh sách client** ở mục `ServiceClients:Clients` (`ClientId` và `SecretHash`). Máy chủ chỉ giữ **chuỗi băm BCrypt** của secret, giống mật khẩu người dùng. Để tạo chuỗi băm, dùng `BcryptPasswordHasher` hoặc `BCrypt.Net.BCrypt.EnhancedHashPassword(secret, 12)`. Ở môi trường thật, đặt qua biến môi trường (`ServiceClients__Clients__0__ClientId`, `ServiceClients__Clients__0__SecretHash`) hoặc Vault (B11).
- **Token dịch vụ chỉ dùng được ở nơi dành cho dịch vụ:** `GET /api/v1/service/ping` (cần vai trò `Service`, trả `clientId`). Người dùng, kể cả Admin, vào đó bị 403; ngược lại token dịch vụ bị 403 ở `POST /events`, `/auth/me` và đổi vai trò, vì `/auth/me` giờ chỉ mở cho ba vai trò người dùng.

**Client phía gọi** (`ServiceTokenProvider`, dùng `RequestClientCredentialsTokenAsync` của `Duende.IdentityModel`): xin token bằng tiêu đề Basic, giữ trong bộ nhớ và dùng lại đến lúc còn 30 giây thì mới xin mới; nhiều request cùng lúc chỉ gây một lần xin. Bật bằng `ServiceAuth:Enabled`, `Authority`, `ClientId`, `ClientSecret`. Development đã trỏ sẵn về chính API này (`http://localhost:5180`) với client `tickethub-dev-service`; secret gốc và chuỗi băm tương ứng nằm trong `appsettings.Development.json` (có test bảo đảm hai giá trị luôn khớp nhau). Hiện chỉ test dùng nó; các bước sau (webhook có chữ ký ở B18, RabbitMQ ở B23) sẽ dùng khi cần gọi dịch vụ khác.

### Giới hạn đã biết (chưa làm trong B8)
- Chưa giới hạn số lần thử ở `/connect/token` và `/auth/google` (rate limiting), chưa khóa tạm client sai secret nhiều lần.
- Chưa có refresh token, chưa thu hồi được token đã cấp (token dịch vụ hết hạn sau 15 phút, token người dùng sau 60 phút).
- Chưa có endpoint discovery (`/.well-known/openid-configuration`) và chưa công bố khóa công khai: TicketHub ký bằng khóa đối xứng nên chỉ chính nó kiểm tra được token của mình. Khi cần dịch vụ khác tự kiểm tra token thì phải chuyển sang khóa bất đối xứng.
- Người đã có tài khoản mật khẩu chưa thể liên kết thêm Google; muốn dùng Google phải dùng email khác. Chưa có chức năng liên kết sau khi xác minh email.
- Chưa tự thử với Google thật (cần `Google:ClientId` của bạn); luồng được kiểm bằng "Google giả" trong test.

## Đăng nhập bằng tài khoản công ty qua LDAP (B9)

Nhân viên ban tổ chức dùng đúng tài khoản và mật khẩu họ đang dùng ở công ty; TicketHub không lưu mật khẩu đó. Nếu thông tin đúng thì API cấp JWT của TicketHub giống `/auth/login`, nên phần còn lại của API không biết người dùng đến từ đâu.

`POST /api/v1/auth/ldap` với `{ "username": "...", "password": "..." }` (không cần đăng nhập trước).

### Luồng với LDAP (bind và search)
LDAP không có chuyện "gửi mật khẩu để so sánh". Muốn kiểm tra mật khẩu thì phải **bind**: mở một kết nối rồi đăng nhập bằng DN của người dùng. DN thì chưa biết khi mới có tên đăng nhập, nên cần **search** trước:
1. **Tìm người dùng:** kết nối thứ nhất bind bằng tài khoản dịch vụ chỉ đọc (`BindDn`, `BindPassword`; để trống `BindDn` thì tìm ẩn danh), rồi search dưới `UserSearchBase` bằng `UserFilter` (mặc định `(uid={0})`, `{0}` là tên đăng nhập). Tên đăng nhập được **escape** theo RFC 4515 trước khi đưa vào bộ lọc, nên `an*` hay `an)(uid=*` không thể biến thành bộ lọc khác. Không có kết quả thì sai thông tin; nhiều hơn một kết quả thì là cấu hình sai (trả 503, không đoán).
2. **Kiểm tra mật khẩu:** kết nối **thứ hai** bind bằng DN vừa tìm và mật khẩu người dùng gõ. Mã lỗi LDAP 49 (invalidCredentials) là sai mật khẩu. Mật khẩu rỗng bị chặn từ đầu vì LDAP coi "tên + mật khẩu rỗng" là bind ẩn danh và báo thành công.
3. **Lấy vai trò từ nhóm:** search từng nhóm cấu hình (`AdminGroupDn`, `OrganizerGroupDn`) với bộ lọc `(member=<DN người dùng>)`. Thuộc nhóm quản trị thì là **Admin**, thuộc nhóm ban tổ chức thì là **Ban tổ chức**, không thuộc nhóm nào thì **403** và không tạo tài khoản. Chưa hỗ trợ nhóm lồng nhau.
4. **Tạo hoặc cập nhật tài khoản TicketHub:** nhận ra người dùng bằng mã định danh ổn định của thư mục (`entryUUID`, cột `LdapId`, duy nhất), không bằng email hay tên đăng nhập, vì hai thứ đó có thể đổi. Lần đầu thì tạo tài khoản không có mật khẩu (`PasswordHash` null, nên đăng nhập bằng mật khẩu luôn thất bại). Những lần sau, **nhóm trong thư mục là nguồn quyết định vai trò**: bị rút khỏi nhóm thì lần đăng nhập sau bị 403, được thêm vào nhóm quản trị thì lần sau thành Admin. Token đã cấp giữ vai trò cũ tới khi hết hạn (60 phút), như đã ghi ở B7.
5. **Không tự gộp theo email:** email đã thuộc tài khoản khác thì trả **409**, cùng lý do như B8.

| Kết quả | Khi nào |
| --- | --- |
| 200 | Thành công, trả JWT |
| 400 | Tên đăng nhập không hợp lệ (chỉ chữ, số, `.`, `_`, `@`, `-`, tối đa 64 ký tự), mật khẩu rỗng hoặc quá 128 ký tự |
| 401 | Không có người dùng đó hoặc sai mật khẩu (cùng một thông báo cho cả hai) |
| 403 | Đúng mật khẩu nhưng không thuộc nhóm nào được phép, hoặc thư mục không có email hợp lệ |
| 404 | Tính năng đang tắt (mặc định) |
| 409 | Email đã thuộc tài khoản khác |
| 503 | Không liên lạc được thư mục (tắt, quá thời gian, sai tài khoản dịch vụ, cấu hình trùng người dùng) |

### Cấu hình (mục `Ldap`)
| Khóa | Ý nghĩa |
| --- | --- |
| `Enabled` | Bật tính năng. Mặc định `false`. |
| `Provider` | `Ldap` (Novell, chạy mọi hệ điều hành) hoặc `WindowsDomain` (chỉ Windows, xem dưới). |
| `Host`, `Port`, `TimeoutSeconds` | Máy chủ, cổng, và tổng thời gian tối đa cho **một lần đăng nhập** (1 đến 60 giây). |
| `Security` | `StartTls` (mặc định), `Ssl` (LDAPS), `None`. `None` chỉ được dùng khi `Host` là `localhost`, `127.0.0.1` hoặc `::1`, vì mật khẩu sẽ đi dạng chữ rõ. Chứng chỉ máy chủ luôn được kiểm tra, không có cách tắt. |
| `BindDn`, `BindPassword` | Tài khoản dịch vụ chỉ đọc để tìm người dùng. Mật khẩu **không** nằm trong `appsettings.json`: ngoài Development phải đặt biến `Ldap__BindPassword`. |
| `UserSearchBase`, `UserFilter` | Nơi tìm và bộ lọc (phải chứa `{0}`). |
| `ExternalIdAttribute`, `EmailAttribute`, `DisplayNameAttribute` | Thuộc tính lấy mã định danh, email, tên hiển thị (mặc định `entryUUID`, `mail`, `displayName`; Active Directory dùng `objectGUID`, `mail`, `displayName`). |
| `OrganizerGroupDn`, `AdminGroupDn`, `GroupMemberAttribute` | DN nhóm cấp vai trò và thuộc tính chứa thành viên (mặc định `member`). Phải có ít nhất một nhóm khi bật. |

Sai cấu hình thì API **không khởi động** và nêu đúng khóa sai (ví dụ bật mà thiếu `Host`, `UserFilter` không có `{0}`, `Security=None` với máy chủ ở xa).

### Chạy thử với OpenLDAP trong Docker
```powershell
docker compose up -d openldap
dotnet run --project src/TicketHub.API
```
- Thư mục mẫu nằm ở `docker/ldap/bootstrap.ldif`: bốn người dùng (một Admin, một Ban tổ chức, một người không thuộc nhóm nào, một người không có email) và hai nhóm. Mật khẩu và tài khoản đọc nằm trong `docker-compose.yml`, `bootstrap.ldif` và `appsettings.Development.json`; chỉ dùng cho máy học.
- OpenLDAP lắng nghe ở cổng `1389` của máy bạn (cổng 389 trong container). Development đặt `Security=None` vì đó là `localhost`.
- Gọi thử bằng file `src/TicketHub.API/TicketHub.API.http`. Muốn xem thư mục: `docker exec ticket-api-openldap-1 ldapsearch -x -H ldap://localhost -b dc=tickethub,dc=local -D cn=admin,dc=tickethub,dc=local -W`.

### Linux và Windows khác nhau thế nào
- **`Provider = Ldap`** (Novell.Directory.Ldap.NETStandard 4.0.0) nói giao thức LDAP thuần qua TCP nên chạy giống hệt nhau trên Linux, macOS và Windows, kể cả với Active Directory (đổi `ExternalIdAttribute`, `UserFilter` thành `(sAMAccountName={0})`).
- **`Provider = WindowsDomain`** (`System.DirectoryServices.AccountManagement`) dùng API của hệ điều hành: máy phải là Windows và thường đã tham gia miền. `ValidateCredentials` thay cho bước bind, `UserPrincipal.FindByIdentity` thay cho search, `IsMemberOf` thay cho tìm nhóm (hai khóa nhóm vẫn là DN; `Host` là tên miền hoặc máy chủ miền, tên đăng nhập là `sAMAccountName`; các khóa `UserSearchBase`, `UserFilter` và `BindDn` không dùng vì hệ điều hành tự lo). Ưu điểm là không phải tự lo escape, TLS hay phân trang; nhược điểm là không chạy được trên Linux hay trong container Linux. Chọn `WindowsDomain` trên máy không phải Windows thì API không khởi động.
- Gói AccountManagement chỉ nạp được trên Windows, nên mọi lệnh gọi đều nằm sau kiểm tra hệ điều hành và lớp này bị loại khỏi số liệu độ phủ. **Mình chưa chạy thử nhánh này trên một miền thật.**

### Những điểm an toàn đã xử lý
- **Tiêm bộ lọc LDAP:** tên đăng nhập được escape (RFC 4515) và còn bị giới hạn ký tự; test gửi `an*`, `an)(uid=*`, ký tự `\`, NUL và kiểm tra bộ lọc đến máy chủ là chuỗi nguyên văn.
- **Bind ẩn danh:** mật khẩu rỗng bị từ chối trước khi chạm tới thư mục.
- **Gõ sai DN nhóm không được làm mọi người thành thành viên:** khi nhóm không tồn tại, OpenLDAP vẫn trả "có kết quả" và chỉ báo lỗi khi đọc kết quả đó. Mã kiểm tra đọc hẳn kết quả, nên nhóm sai DN cho ra "lỗi thư mục" (503) chứ không phải "ai cũng là thành viên". Đây là lỗi mình bắt được khi thử với OpenLDAP thật, và có test giữ lại.
- **Thời gian chờ có hiệu lực thật:** thư mục nhận kết nối rồi im lặng hoặc đóng ngay không làm treo request. Novell không tự dừng khi bị hủy lúc đang chờ trả lời, nên mã chờ độc lập và đóng kết nối khi hết hạn.
- **Log không chứa dữ liệu nhạy cảm:** chỉ ghi mã kết quả LDAP, không ghi tên đăng nhập, DN hay mật khẩu (có test).
- **Hai bind trên hai kết nối:** mật khẩu người dùng không bao giờ đi cùng kết nối đang giữ quyền tài khoản dịch vụ.

### Giới hạn đã biết (chưa làm trong B9)
- Chưa giới hạn số lần thử (rate limiting) và chưa khóa tạm tài khoản sai nhiều lần; cần làm trước khi đưa ra môi trường thật.
- Chưa hỗ trợ nhóm lồng nhau (người trong nhóm con của nhóm ban tổ chức không được tính).
- Thời gian trả lời giữa "không có người dùng" và "sai mật khẩu" có thể khác nhau chút ít (bước bind thứ hai chỉ chạy khi có người dùng), nên về lý thuyết đoán được tên đăng nhập nào tồn tại.
- Chưa kiểm tự động với TLS thật (test chỉ kiểm: máy chủ từ chối StartTLS thì không gửi mật khẩu đi, và bắt tay LDAPS thất bại thì báo lỗi thư mục). Chưa thử nhánh `WindowsDomain` trên miền thật.
- Khóa bind của tài khoản dịch vụ ở Development là mật khẩu học tập; nơi khác phải dùng biến môi trường hoặc kho bí mật.
## Mô tả sự kiện dạng HTML và lọc XSS (B10)

Sự kiện có thêm trường `description`: HTML do Ban tổ chức nhập (sau này từ trình soạn thảo rich text ở F17) rồi hiển thị cho mọi khách. Nếu lưu nguyên văn thì một đoạn `<script>` hay `<img onerror=...>` trong mô tả sẽ chạy trên trình duyệt của **mọi người xem trang** (XSS lưu trữ). Vì vậy server lọc HTML **trước khi lưu**.

### Cách hoạt động
- `POST` và `PUT /api/v1/events` nhận `description` (HTML). Server lọc bằng **HtmlSanitizer** (`EventDescriptionSanitizer`) rồi mới lưu; thứ được lưu, thứ trả về trong phản hồi, và thứ gửi qua webhook đều là bản đã lọc. Cái bạn gửi lên và cái nhận lại có thể khác nhau.
- `description`: bỏ trống (`null`) thì không đụng tới (tạo thì để trống, **sửa thì giữ mô tả hiện có**, nên client cũ không biết trường này không làm mất mô tả); chuỗi rỗng `""` thì xóa mô tả.
- Bản chưa lọc **không bao giờ nằm trong bộ nhớ của `EventDetails`**: bước lọc là `SanitizeDescriptionAction`, chạy trong cấu hình AutoMapper, nên mọi đường tạo và sửa đều đi qua, không thể quên. Đăng ký dịch vụ này trong DI là bắt buộc (có test chạy qua MediatR thật canh chuyện này).
- Độ dài tối đa 20.000 ký tự **trước khi lọc** (vượt thì 400, lỗi ở trường `Description`), để chặn request quá lớn trước khi tốn công lọc. Cột trong database là `nvarchar(max)`.

### Cái gì được giữ, cái gì bị bỏ (danh sách trắng)
| Giữ | Bỏ |
| --- | --- |
| Thẻ định dạng: `p br hr h2 h3 h4 strong b em i u s sub sup code pre blockquote ul ol li a img figure figcaption table thead tbody tr th td div span` | Mọi thẻ khác (`script style iframe object embed form input button link meta base svg math template noscript...`), **cùng nội dung bên trong** |
| Thuộc tính `href src alt title width height colspan rowspan` | Mọi thuộc tính khác: `on*` (onclick, onerror...), `style`, `class`, `id`, `data-*`, `target`... |
| Giao thức `http`, `https`, `mailto` và đường dẫn tương đối | `javascript:`, `vbscript:`, `data:` (kể cả khi viết hoa, chèn tab hay mã hóa ký tự) |

- Liên kết có `href` luôn được gắn `rel="noopener noreferrer"` (trang mở ra không điều khiển được trang này qua `window.opener`, và không nhận `Referer`). Thuộc tính `target` bị bỏ.
- Dùng **danh sách trắng** chứ không phải danh sách đen: không ai liệt kê hết được cách chạy mã trong HTML, còn thứ không có trong danh sách thì mặc định bị bỏ.
- Thẻ lạ bị bỏ **cả nội dung**, nên chữ trong `<script>` không sót lại thành văn bản. Vì thế mới cho phép `div` và `span` (vô hại khi không còn thuộc tính) để văn bản dán từ Word hay trang web không mất chữ.
- Lọc xong lọc lại cho kết quả y hệt (idempotent): có test cho cả payload tấn công lẫn nội dung hợp lệ.
- Mỗi lần lọc dựng một bộ lọc mới (không chia sẻ thể hiện giữa các luồng, vì HtmlSanitizer cho phép đổi cấu hình khi đang dùng). Tạo hoặc sửa sự kiện ít xảy ra nên chi phí không đáng kể.

### Phiên bản thư viện khác với kế hoạch
Kế hoạch ghi `HtmlSanitizer 9.0.892`, nhưng bản đó có **lỗ hổng mức cao đã công bố** (GHSA-464h-4j8h-q5mf) và kéo theo `AngleSharp 0.17.1` cũng có lỗ hổng. Dùng thư viện lọc XSS mà có lỗ hổng thì mất ý nghĩa của bước này, nên mình dùng **9.2.1039** (cùng phiên bản chính, cùng API; `dotnet list package --vulnerable` không báo gì). Không nhảy lên 11.x vì đó là bản chính mới.

### Giới hạn đã biết
- **Chỉ lọc khi ghi, không lọc khi đọc.** Dữ liệu ghi thẳng vào database mà bỏ qua API (SQL, import, công cụ khác) không qua bộ lọc. Dữ liệu cũ trước B10 có `Description` rỗng nên không có gì để lọc. Muốn phòng thủ nhiều lớp thì client vẫn nên hiển thị bằng cơ chế an toàn của framework (Angular tự lọc khi gắn `[innerHTML]`) và đặt `Content-Security-Policy`.
- **Ảnh từ máy chủ khác được phép** (`https://...`): đây là cách chèn ảnh bình thường nhưng cũng cho phép ảnh theo dõi từ bên thứ ba. Khi có tải ảnh lên máy chủ (B13, F17) nên giới hạn về ảnh của chính TicketHub.
- **Không có `style` và `class`** nên căn lề, màu chữ và kích cỡ từ trình soạn thảo sẽ bị bỏ; nếu F17 cần thì phải thêm có chọn lọc (ví dụ chỉ vài lớp CSS cụ thể).
- Danh sách sự kiện (`GET /events`) trả luôn `description` của từng sự kiện; nếu mô tả dài và danh sách lớn thì nên tách riêng sau này.
- Dữ liệu mẫu của Development chỉ có mô tả cho sự kiện nạp lần đầu: database đã có sự kiện từ trước thì mô tả vẫn rỗng cho tới khi xóa dữ liệu rồi nạp lại.
## Quản lý secret bằng Vault (B11)

Chuỗi kết nối và khóa ký JWT là secret: nằm trong file cấu hình thì lộ theo kho mã, theo bản sao lưu, theo ảnh chụp màn hình. Vault là nơi chuyên giữ secret: có kiểm soát ai được đọc, có nhật ký truy cập, đổi secret mà không phải sửa hay build lại ứng dụng. API đọc secret từ Vault **một lần lúc khởi động** (thư viện VaultSharp 1.17.5.1) rồi đưa vào cấu hình như một nguồn bình thường.

### Cách hoạt động
- Mục `Vault` trong cấu hình, **tắt mặc định**. Bật (`Vault:Enabled=true`) thì ngay sau `CreateBuilder`, `Program.cs` gọi `AddVaultSecrets()`: đăng nhập Vault, đọc secret `secret/tickethub` (KV phiên bản 2), mỗi cặp khóa-giá trị trong đó thành một khóa cấu hình, ví dụ khóa `Jwt:SigningKey` thành `Jwt:SigningKey`.
- Vault là nguồn **đứng cuối** chuỗi cấu hình, nên thắng file JSON, biến môi trường và cả tham số dòng lệnh, nhưng **chỉ cho các khóa nó có**. Khóa nào Vault không nhắc tới giữ nguyên giá trị từ nguồn khác.
- Các tầng khác (Data, Business, xác thực) không biết gì về Vault: chúng vẫn đọc `ConnectionStrings:TicketHub`, `Jwt:SigningKey`... qua `IConfiguration` và Options như trước.

### Khóa được phép
Chỉ năm khóa: `ConnectionStrings:TicketHub`, `Jwt:SigningKey`, `Ldap:BindPassword`, `ServiceAuth:ClientSecret`, `XmlSigning:PrivateKeyPem` (B12; danh sách ở `VaultSecretKeys`). Secret trong Vault có khóa khác (gõ sai như `Jwt:SigninKey`, hay ai đó cố ghi đè một cấu hình không phải secret như `Swagger:Enabled`) thì **API không khởi động** và nêu đúng khóa sai, thay vì lặng lẽ bỏ qua. Viết `Jwt__SigningKey` (kiểu biến môi trường) cũng được và được chuẩn hóa thành `Jwt:SigningKey`; viết cùng một khóa theo cả hai kiểu thì dừng vì không biết nên lấy cái nào. Giá trị rỗng cũng bị từ chối.

### Cấu hình (mục `Vault`)
| Khóa | Ý nghĩa |
| --- | --- |
| `Enabled` | Bật Vault. Mặc định `false`. |
| `Address` | Địa chỉ Vault. Phải là `https`, trừ khi Vault chạy ngay trên máy này (`localhost`, `127.0.0.1`, `::1`) vì token và secret đi trên đường truyền. |
| `AuthMethod` | `Token` (mặc định) hoặc `AppRole`. |
| `Token` | Dùng với `Token`. Không đặt trong `appsettings.json`; ngoài Development phải đưa qua biến môi trường `Vault__Token`. |
| `RoleId`, `SecretId` | Dùng với `AppRole`: dịch vụ có RoleId (gần như công khai) và SecretId (bí mật, biến môi trường `Vault__SecretId`), đổi hai thứ lấy token ngắn hạn. Nên dùng cách này ngoài môi trường học. |
| `MountPoint`, `Path` | Nơi gắn kho KV (mặc định `secret`) và đường dẫn secret (mặc định `tickethub`). |
| `TimeoutSeconds` | Tổng thời gian chờ Vault (1 đến 60 giây, mặc định 5). |

Bật Vault mà **không đọc được** (sai token, không có secret, Vault tắt hay treo quá thời gian) thì API **dừng ngay lúc khởi động**, không bao giờ lặng lẽ quay về secret trong file. Thông báo lỗi chỉ nêu mã HTTP và đường dẫn, không có token hay giá trị secret.

### Chạy thử với Vault trong Docker
```powershell
docker compose up -d vault
./scripts/vault-seed.ps1
$env:Vault__Enabled = 'true'
dotnet run --project src/TicketHub.API
```
- `docker-compose.yml` chạy Vault ở **chế độ dev**: lưu trong bộ nhớ (dừng container là mất hết, nạp lại bằng `vault-seed.ps1`), tự mở khóa, kho KV v2 gắn sẵn ở `secret`. Token gốc dev nằm trong `docker-compose.yml` và `appsettings.Development.json`; chỉ dùng cho máy học.
- `scripts/vault-seed.ps1` đọc năm giá trị đang có trong `appsettings.Development.json` rồi ghi lên Vault (không in giá trị ra màn hình). Muốn thấy rõ API lấy từ Vault: đổi một khóa trên Vault cho khác file, ví dụ `docker exec -e VAULT_ADDR=http://127.0.0.1:8200 -e VAULT_TOKEN=<token dev> <container> vault kv patch -mount=secret tickethub "Jwt:SigningKey=<khóa mới>"`, khởi động lại API, đăng nhập: token mới ký bằng khóa trên Vault. Giao diện Vault ở http://localhost:8200 (đăng nhập bằng token dev).
- Development vẫn chạy được **không cần Vault** (mặc định tắt, dùng các giá trị mẫu trong `appsettings.Development.json`), nên máy nào không bật Docker vẫn chạy API bình thường.

### Giới hạn đã biết (chưa làm trong B11)
- **Chỉ đọc một lần lúc khởi động.** Đổi secret trên Vault thì phải khởi động lại API mới có hiệu lực; chưa tự nạp lại, chưa xoay khóa JWT không gián đoạn (cần chấp nhận cùng lúc khóa cũ và khóa mới).
- **Vault dev không dùng thật được:** không lưu bền, không mã hóa lưu trữ, token gốc cố định. Môi trường thật cần Vault chạy chế độ server có lưu trữ, mở khóa (unseal), AppRole và chính sách chỉ cho đọc đúng secret này.
- **Chưa dùng secret động của Vault** (ví dụ cấp tài khoản SQL Server tạm thời cho mỗi lần chạy) và chưa có cơ chế gia hạn token.
- **Cấu hình trong file vẫn còn mật khẩu mẫu ở Development** (`sa`, khóa JWT dev...): đó là giá trị cho máy học, và các file Staging/Production không có secret nào (có test canh chuyện này).
- Test chạy VaultSharp thật với một Vault **giả** nói đúng giao thức (đọc KV v2, đăng nhập AppRole); chưa có test tự động với Vault thật. Việc đó mình thử tay với Vault trong Docker.
## Ký số XML (B12)

Một tập tin cấu hình vé cho sự kiện (tên, thời gian, địa điểm, các hạng vé với giá và số lượng) là thứ hệ thống khác sẽ tin để soát vé hay bán vé. Nếu ai đó sửa giá trong tập tin trước khi đưa cho bên nhận thì sao? Ký số trả lời câu đó: TicketHub ký bằng khóa riêng RSA, bên nhận kiểm tra bằng khóa công khai; sửa **bất kỳ** ký tự nào là chữ ký sai. Dùng chuẩn XML-DSig qua `System.Security.Cryptography.Xml` 10.0.16.

### Ba endpoint (`/api/v1/ticket-configs`)
| Endpoint | Ai gọi được | Làm gì |
| --- | --- | --- |
| `GET events/{eventId}` | Ban tổ chức, Admin | Trả XML (`application/xml`) cấu hình vé của sự kiện, đã ký. Không có sự kiện thì 404. |
| `POST verify` | Mọi người đã đăng nhập, kể cả tài khoản dịch vụ | Thân JSON `{ "xml": "..." }`. Luôn trả 200 kèm `isValid`, `status`, `message`; khi hợp lệ có thêm `eventId`, `eventName`, `issuedAt`. Thiếu `xml` thì 400. |
| `GET public-key` | Ai cũng được | `keyId`, `algorithm` (`RSA-SHA256`) và khóa công khai dạng PEM, để bên ngoài tự kiểm tra không cần gọi API. |

Ví dụ tài liệu (đã rút gọn giá trị chữ ký): phần tử gốc `ticketConfig` (không gian tên `urn:tickethub:ticket-config:1`) chứa `event` với `name`, `startsAt`, `venue`, `ticketTypes`, rồi phần tử `Signature` ngay dưới gốc.

### Dạng chữ ký và cách kiểm tra
- **Dạng ký (chỉ một):** chữ ký bọc ngoài, phủ cả tài liệu (`Reference URI=""` kèm phép biến đổi enveloped), chuẩn hóa C14N 1.0, băm SHA-256, ký RSA-SHA256, khóa tối thiểu 2048 bit. Phần tử `KeyName` chứa `keyId` (16 ký tự đầu của SHA-256 khóa công khai) chỉ để biết bản nào ký bằng khóa nào.
- **Kiểm tra chỉ chấp nhận đúng dạng đó.** Thư viện ký rất linh hoạt (nhiều thuật toán, nhiều kiểu tham chiếu), và chính sự linh hoạt là nơi tấn công, nên `Verify` từ chối mọi thứ khác. Mỗi chỗ đều có test:
  - **Khóa của máy chủ, không phải khóa trong tài liệu:** kẻ tấn công tự ký bằng khóa của hắn rồi đính kèm khóa đó vào `KeyInfo`. Hàm kiểm tra không tham số của thư viện sẽ tin khóa đính kèm và cho qua (có test chứng minh), nên máy chủ luôn dùng khóa công khai của chính nó.
  - **Chống "signature wrapping":** đúng một chữ ký, nằm ngay dưới phần tử gốc, và một tham chiếu phủ cả tài liệu. Chữ ký chỉ phủ một phần tử con (`#id`) bị từ chối vì phần còn lại sửa tùy ý mà chữ ký vẫn đúng.
  - **Thuật toán yếu hoặc lạ bị từ chối:** SHA-1, chuẩn hóa loại trừ (exclusive) hay có chú thích, thiếu phép biến đổi enveloped, thêm phép biến đổi XPath (có thể giấu một phần tài liệu khỏi chữ ký).
  - **DOCTYPE bị cấm hoàn toàn** (`DtdProcessing.Prohibit`, không resolver): chặn XXE (đọc tệp, gọi mạng qua thực thể ngoài) và "billion laughs" (thực thể lồng nhau làm tràn bộ nhớ).
  - **Giới hạn kích thước** (`XmlSigning:MaxDocumentBytes`, mặc định 256 KB, đếm theo byte UTF-8) kiểm trước khi đọc; action còn giới hạn thân request 1 MiB.
  - **Chỉ đọc dữ liệu từ tài liệu đã kiểm tra:** `isValid = true` mới có `eventId` và `eventName`; kết quả sai không trả lại nội dung nào.
- **Nhạy với khoảng trắng:** chữ ký phủ cả khoảng trắng giữa các thẻ, nên tập tin đã ký mà bị in đẹp (thụt dòng lại) thì chữ ký sai. Ngược lại, ghi lại bằng cách khác nhưng cùng nội dung chuẩn hóa (đổi tiền tố không gian tên, thứ tự thuộc tính) vẫn đúng.
- **Chữ ký chứng minh "do TicketHub cấp và chưa sửa", không chứng minh "còn đúng với dữ liệu hiện tại":** sự kiện đổi giá sau đó thì bản cũ vẫn có chữ ký hợp lệ; `issuedAt` cho biết nó cấp lúc nào.

### Khóa ký (mục `XmlSigning`)
| Khóa | Ý nghĩa |
| --- | --- |
| `PrivateKeyPem` | Khóa riêng RSA, PEM (`PRIVATE KEY` hoặc `RSA PRIVATE KEY`), không mã hóa bằng mật khẩu. **Bắt buộc ở mọi môi trường**, và API không khởi động nếu thiếu, không đọc được, chỉ là khóa công khai hoặc ngắn hơn 2048 bit. Thông báo lỗi không bao giờ chứa nội dung khóa. |
| `MaxDocumentBytes` | Giới hạn kích thước tài liệu cần kiểm tra (1024 đến 4194304, mặc định 262144). |

Development có sẵn một khóa riêng cho máy học trong `appsettings.Development.json` (như khóa ký JWT, không dùng ở nơi khác). Staging và Production phải đặt biến `XmlSigning__PrivateKeyPem` hoặc nạp từ Vault (khóa `XmlSigning:PrivateKeyPem` nằm trong danh sách được phép của B11, và `scripts/vault-seed.ps1` nạp luôn khóa này). Tạo khóa mới: `openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:2048`, hoặc trong PowerShell `[Security.Cryptography.RSA]::Create(2048).ExportPkcs8PrivateKeyPem()`.

### Giới hạn đã biết (chưa làm trong B12)
- **Chưa xoay khóa:** đổi khóa thì mọi tập tin đã ký bằng khóa cũ kiểm tra thành sai. `keyId` đã có trong chữ ký để sau này cho phép nhiều khóa cùng lúc, nhưng hiện chỉ có một.
- **Chưa có chứng chỉ X.509 hay chuỗi tin cậy:** bên nhận phải tự có khóa công khai từ nơi tin được (endpoint `public-key` trả qua cùng API, nên nếu cần chống kẻ đứng giữa thì phải lấy qua kênh khác).
- **Chưa chống phát lại:** cùng một tập tin hợp lệ dùng lại được mãi; chưa có hạn dùng hay số lần dùng.
- **Chưa giới hạn tần suất** gọi `verify` và xuất bản (như các endpoint khác, xem phần chưa làm của B7).
- **Gói `System.Security.Permissions` không dùng:** kế hoạch ghi kèm gói này, nhưng trong .NET hiện đại nó chỉ còn các kiểu rỗng cho tương thích mã cũ (mô hình phân quyền mã nguồn CAS đã bị bỏ), không có gì để gọi. Không thêm để khỏi có một phụ thuộc không dùng.
## Bước tiếp theo

B13: upload poster lên MinIO bằng presigned URL (Minio, MimeMapping).

## Kế hoạch học

Xem [docs/KE-HOACH.md](docs/KE-HOACH.md).
