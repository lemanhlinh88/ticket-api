# ticket-api – Backend TicketHub (.NET 10)

Dự án học theo kế hoạch "Kế hoạch học TicketHub". Hiện đang ở **bước B5**: API CRUD sự kiện lưu trong SQL Server qua EF Core, tách thành Command và Query bằng MediatR (Pipeline Behavior kiểm tra dữ liệu và ghi log), map dữ liệu bằng AutoMapper, quản lý danh sách hạng vé của từng sự kiện, có Swagger và versioning theo URL, và bộ unit test phủ toàn bộ code có logic (đo bằng coverlet).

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

Khi chạy Development, API tự tạo database và áp dụng migration, rồi nạp 6 sự kiện mẫu (`src/TicketHub.Data/Seed/SampleDataSeeder.cs`) nếu bảng Events còn trống. Chuỗi kết nối nằm ở `appsettings.Development.json` (mật khẩu chỉ dùng cho máy học, trùng với `docker-compose.yml`); môi trường khác phải đặt `ConnectionStrings__TicketHub`, không có thì API dừng ngay khi khởi động.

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
- **Số liệu hiện tại:** 131 test, phủ 100% số dòng và khoảng 98% số nhánh.
- **Loại khỏi độ phủ** (`tests/TicketHub.UnitTests/coverlet.runsettings`): thư mục `Migrations` (code EF sinh) và `Program.cs` (chỉ lắp dịch vụ, kiểm bằng cách chạy API thật). Muốn đo cả hai thì sửa `ExcludeByFile`.
- **Giới hạn của SQLite:** không có collation `Latin1_General_100_CI_AI` của SQL Server, nên việc tìm không dấu (`hoi thao` ra `Hội thảo`) chỉ kiểm được trên SQL Server thật. Test chỉ kiểm collation có được khai báo trên model.
- Độ phủ 100% là số dòng đã chạy qua chứ chưa chắc đã kiểm đúng; vì vậy test viết theo hành vi (mã trả về, dữ liệu lưu) chứ không theo từng dòng code.
## Bước tiếp theo

B6: tách cấu hình ra appsettings theo môi trường (Options pattern), dùng IHttpClientFactory.

## Kế hoạch học

Xem [docs/KE-HOACH.md](docs/KE-HOACH.md).
