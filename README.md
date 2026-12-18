# ticket-api – Backend TicketHub (.NET 10)

Dự án học theo kế hoạch "Kế hoạch học TicketHub". Hiện đang ở **bước B8**: API CRUD sự kiện lưu trong SQL Server qua EF Core, tách thành Command và Query bằng MediatR (Pipeline Behavior kiểm tra dữ liệu và ghi log), map dữ liệu bằng AutoMapper, quản lý danh sách hạng vé của từng sự kiện, có Swagger và versioning theo URL, bộ unit test phủ toàn bộ code có logic (đo bằng coverlet), cấu hình theo môi trường bằng Options pattern, một client webhook dùng IHttpClientFactory, và đăng ký, đăng nhập bằng BCrypt + JWT với ba vai trò (Khách, Ban tổ chức, Admin), đăng nhập bằng Google (OpenID Connect) và client credentials cho dịch vụ gọi dịch vụ.

## Chạy

Cần một SQL Server. Cách 1: Docker (cấu hình sẵn trong docker-compose.yml):

```bash
docker compose up -d sqlserver
dotnet restore
dotnet run --project src/TicketHub.API
```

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
- Tài khoản công ty qua LDAP làm ở B9.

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

## Bước tiếp theo

B9: nhân viên ban tổ chức đăng nhập bằng tài khoản công ty qua LDAP (OpenLDAP trong Docker).

## Kế hoạch học

Xem [docs/KE-HOACH.md](docs/KE-HOACH.md).
