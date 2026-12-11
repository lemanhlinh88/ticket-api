# ticket-api – Backend TicketHub (.NET 10)

Dự án học theo kế hoạch "Kế hoạch học TicketHub". Hiện đang ở **bước B1**: API CRUD sự kiện, lưu trong RAM, có Swagger và versioning theo URL.

## Chạy

```bash
dotnet restore
dotnet run --project src/TicketHub.API
```

Mở http://localhost:5180/swagger. Khi chạy Development, API tự nạp sẵn 6 sự kiện mẫu (`src/TicketHub.Data/Seed/SampleEventSeeder.cs`); dữ liệu nằm trong RAM nên chạy lại API là về đúng bộ mẫu.

`GET /api/v1/events?search=…` lọc theo tên hoặc địa điểm, không phân biệt hoa thường và dấu (`hoi thao` khớp `Hội thảo`). Có thể gọi thử bằng file `src/TicketHub.API/TicketHub.API.http` (Visual Studio hoặc Rider).

Chạy test:

```bash
dotnet test
```

## Cấu trúc (giống uni-qa)

| Project | Vai trò | Tương ứng uni-qa |
| --- | --- | --- |
| `src/TicketHub.Shared` | Code dùng chung | QA.Shared |
| `src/TicketHub.Data` | Entity, DbContext (từ B2) | QA.Data |
| `src/TicketHub.Business` | Handler MediatR, mapping (từ B3) | QA.Business |
| `src/TicketHub.API` | Controller, cấu hình | QA.API |
| `tests/TicketHub.UnitTests` | xunit + Moq | UniQA.UnitTests |

`Directory.Build.props` đặt chung `net10.0`, nullable và implicit usings cho mọi project.

## Việc còn lại của B1 (tự làm để học)

- Thêm validate cho `SaveEventRequest` (tên không rỗng, giá ≥ 0) và trả lỗi 400.
- Thêm `EventsV2Controller` với `[ApiVersion("2.0")]` trả thêm trường mới, ví dụ `EndsAt`.
- Thêm package `Asp.Versioning.Mvc.ApiExplorer` để Swagger tách tài liệu riêng cho v1 và v2.

## Bước tiếp theo

B2: thêm EF Core SqlServer vào `TicketHub.Data`, chạy SQL Server bằng `docker compose up -d sqlserver`.

## Kế hoạch học

Xem [docs/KE-HOACH.md](docs/KE-HOACH.md).
