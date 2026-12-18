# ticket-api – Backend TicketHub (.NET 10)

Dự án học theo kế hoạch "Kế hoạch học TicketHub". Hiện đang ở **bước B3**: API CRUD sự kiện lưu trong SQL Server qua EF Core, tách thành Command và Query bằng MediatR, có Pipeline Behavior kiểm tra dữ liệu và ghi log, Swagger và versioning theo URL.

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

## Cấu trúc (giống uni-qa)

| Project | Vai trò | Tương ứng uni-qa |
| --- | --- | --- |
| `src/TicketHub.Shared` | Code dùng chung | QA.Shared |
| `src/TicketHub.Data` | Entity, DbContext, migration, repository | QA.Data |
| `src/TicketHub.Business` | Command, Query, handler MediatR, pipeline behavior (mapping bằng AutoMapper từ B4) | QA.Business |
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
- JSON trả ra không đổi so với B1 (`name`, `startsAt`, `venue`, `price`): `price` là giá thấp nhất trong các hạng vé. `POST`/`PUT` ghi giá vào hạng vé `Phổ thông`; `PUT` không xóa các hạng vé khác. Danh sách hạng vé đầy đủ sẽ lộ ra API ở B4.

## CQRS và pipeline (B3)

- Controller chỉ gửi request qua `ISender`: `GetEventsQuery`, `GetEventByIdQuery` (chỉ đọc) và `CreateEventCommand`, `UpdateEventCommand`, `DeleteEventCommand` (làm thay đổi dữ liệu). Mỗi request nằm cùng file với handler của nó, handler là lớp lồng `Handler` bên trong (ví dụ `CreateEventCommand.Handler` trong `Commands/CreateEventCommand.cs`). Dữ liệu tạo và sửa được gói trong `CreateEventModel` và `UpdateEventModel`; command chỉ giữ model (và Id khi sửa).
- Mọi request đi qua hai Pipeline Behavior theo thứ tự đăng ký (`BusinessServiceCollectionExtensions`): `LoggingBehavior` (log tên request và thời gian, không log nội dung) rồi `ValidationBehavior` (kiểm tra dữ liệu, sai thì handler không chạy).
- Luật kiểm tra nằm ở `EventRules` (tên và địa điểm không rỗng và không vượt độ dài cột, có thời gian bắt đầu, giá ≥ 0). Sai thì API trả **400** dạng ProblemDetails kèm lỗi theo từng trường, do `ValidationExceptionHandler` đổi từ `RequestValidationException`.
- MediatR 13 trở lên in cảnh báo thiếu license key khi khởi động; được phép cho phát triển và thử nghiệm, chỉ cần license khi chạy production.

## Bước tiếp theo

B4: dùng AutoMapper (và AutoMapper.Collection) để map Entity - DTO, cập nhật danh sách TicketType lồng nhau.

## Kế hoạch học

Xem [docs/KE-HOACH.md](docs/KE-HOACH.md).
