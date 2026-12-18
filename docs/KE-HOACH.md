# Kế hoạch học TicketHub (Backend + Frontend)

Cập nhật: 11/12/2026 · Bản gốc: tài liệu "Kế hoạch học TicketHub" trên Claude

## Tổng quan

TicketHub là nền tảng tổ chức sự kiện và bán vé, dùng để học lần lượt từng thư viện của dự án uni-qa: 41 bước backend và 33 bước frontend, mỗi bước thêm đúng một công nghệ. Phiên bản thư viện lấy y hệt uni-qa (.NET 10 / `net10.0`, Angular 15) để kiến thức dùng được ngay ở dự án thật.

**Nguyên tắc học**

- Mỗi bước là một nhánh git và một tính năng chạy được. Xong bước này mới sang bước sau.
- Từ bước B5 trở đi, mỗi bước có ít nhất một test, để khi thêm công nghệ mới không làm hỏng phần cũ.
- Frontend dùng @delon/mock để giả lập API, nên có thể làm song song với backend.
- Bước nào đã thành thạo ở dự án thật thì làm nhanh, dành thời gian cho phần chưa quen.

**Cấu trúc solution (giống uni-qa)**

- `TicketHub.Shared`: MediatR, AutoMapper, cấu hình Serilog, tiện ích dùng chung (giống QA.Shared)
- `TicketHub.Data` và `TicketHub.Business`: entity, DbContext, handler (giống QA.Data, QA.Business)
- `TicketHub.API`: controller, cấu hình (giống QA.API)
- `Identity` service: đăng nhập, người dùng, file, thông báo (giống uni-system-api)
- `Gateway`: Ocelot (giống WebAPIGateway)
- `ExternalClients`: client gọi dịch vụ ngoài, ví dụ dịch vụ ký số (giống VisnamSignServerClient)
- `ticket-ui`: Angular 15 + ng-alain (giống qa-ui)

**Hạ tầng chạy bằng docker-compose:** SQL Server, MongoDB, Elasticsearch, Redis, RabbitMQ, MinIO, Vault, OpenLDAP, MailHog, Loki, Prometheus, Grafana. Thêm từng dịch vụ đúng lúc bước cần đến nó.

## Backend (.NET 10)

Backend đi qua 7 giai đoạn, từ một API CRUD đến hệ thống microservices có giám sát đầy đủ. Mỗi dòng ghi: công nghệ (phiên bản như uni-qa) — việc cần làm — điều học được. Tick khi xong.

### Giai đoạn 0 – Nền móng

- [x] **B1 · ASP.NET Core, Swashbuckle 10.3.1, Asp.Versioning.Mvc 10.2.1** — API CRUD Event (tên, ngày, địa điểm, giá), lưu tạm trong RAM. Học: controller, DI, Swagger, `/api/v1` và `/api/v2`.
- [x] **B2 · EF Core SqlServer + Design + Tools 10.0.14** — lưu Event, Venue, TicketType vào SQL Server. Học: migration, quan hệ 1-n, Fluent API.
- [x] **B3 · MediatR 14.3.0** — tách `CreateEventCommand`, `GetEventsQuery`; Pipeline Behavior để validate và log. Học: CQRS, pipeline.
- [x] **B4 · AutoMapper 16.3.0 + AutoMapper.Collection 13.0.0** — map Entity ↔ DTO, cập nhật danh sách TicketType lồng nhau. Học: Profile, map collection.
- [x] **B5 · xunit 2.9.3, Moq 4.21.0, EF InMemory/Sqlite, coverlet 10.1.0** — test các handler ở B3. Học: unit test, mock, đo coverage.
- [x] **B6 · JetBrains.Annotations, Microsoft.Extensions.* (Configuration, Http, Logging, DI)*\* — tách cấu hình ra appsettings theo môi trường, dùng `IHttpClientFactory`. Học: Options pattern, cấu hình nhiều môi trường.

### Giai đoạn 1 – Người dùng và bảo mật

- [x] **B7 · BCrypt.Net-Next 4.0.3 + System.IdentityModel.Tokens.Jwt 8.23.0** — đăng ký, đăng nhập; vai trò Khách, Ban tổ chức, Admin. Học: hash mật khẩu, cấp và kiểm tra token.
- [x] **B8 · Protocols.OpenIdConnect 8.23.0, Duende.IdentityModel 8.1.0** — đăng nhập bằng Google; client credentials khi service gọi service. Học: luồng OIDC.
- [x] **B9 · Novell.Directory.Ldap 4.0.0 + System.DirectoryServices.AccountManagement** — nhân viên ban tổ chức đăng nhập bằng tài khoản công ty (OpenLDAP trong Docker). Học: bind, search LDAP; khác nhau giữa chạy Linux và Windows.
- [x] **B10 · HtmlSanitizer 9.2.1039** — lọc HTML mô tả sự kiện trước khi lưu. Học: phòng chống XSS. (Dùng 9.2.1039 thay cho 9.0.892 ghi ban đầu vì 9.0.892 có lỗ hổng mức cao đã công bố.)
- [x] **B11 · VaultSharp 1.17.5.1** — chuyển chuỗi kết nối và khóa JWT vào Vault. Học: quản lý secret.
- [x] **B12 · System.Security.Permissions, Cryptography.Xml** — ký và kiểm tra XML (ví dụ file cấu hình vé). Học: ký số XML. (Chỉ dùng `System.Security.Cryptography.Xml` 10.0.16. `System.Security.Permissions` không thêm vì trong .NET hiện đại nó chỉ còn các kiểu rỗng cho tương thích mã cũ, không có gì để gọi; lý do ghi trong README.)

### Giai đoạn 2 – File và tài liệu

- [ ] **B13 · Minio 7.0.0 + MimeMapping 4.0.0** — upload poster bằng presigned URL. Học: object storage.
- [ ] **B14 · SkiaSharp 4.154.0 + SkiaSharp.NativeAssets.Linux.NoDependencies** — thumbnail và ảnh chia sẻ có chữ. Học: xử lý ảnh đa nền tảng. Phải thêm gói NativeAssets.Linux thì mới chạy được trong Docker Linux, như uni-qa đang làm.
- [ ] **B15 · System.Drawing.Common 6.0.0** — viết lại một chức năng ảnh nhỏ bằng System.Drawing để so sánh. Học: vì sao thư viện này chỉ chạy trên Windows và vì sao nên dùng SkiaSharp.
- [ ] **B16 · QRCoder 1.8.1** — mỗi vé có mã QR chứa ID vé và chữ ký. Học: sinh QR.
- [ ] **B17 · itext 9.8.0 (+ commons, bouncy-castle-adapter), BouncyCastle 2.7.0, Cryptography.Pkcs** — xuất vé PDF có ký số để chống làm giả. Học: tạo PDF, ký số.
- [ ] **B18 · Project ExternalClients (HttpClient)** — làm thêm một client gọi dịch vụ ký số bên ngoài (giả lập bằng một API nhỏ), giống VisnamSignServerClient. Học: tách client tích hợp ngoài, retry, timeout.
- [ ] **B19 · DocumentFormat.OpenXml 3.5.1** — xuất danh sách người tham dự ra Excel. Học: đọc, ghi xlsx.
- [ ] **B20 · Spire.Doc 9.4.18** — điền giấy chứng nhận tham dự từ mẫu Word. Học: thay thế dữ liệu trong template; giới hạn của bản miễn phí.
- [ ] **B21 · FluentEmail 3.0.2 (Core, Smtp, Razor, Liquid)** — gửi vé qua email; ban tổ chức tự sửa mẫu email bằng Liquid. Học: template email (thử bằng MailHog).

### Giai đoạn 3 – Hiệu năng và xử lý bất đồng bộ

- [ ] **B22 · Microsoft.Extensions.Caching.StackExchangeRedis 10.0.14** — cache danh sách sự kiện; giữ ghế 10 phút khi khách thanh toán. Học: cache, khóa phân tán, TTL.
- [ ] **B23 · RabbitMQ.Client 7.2.2** — sự kiện `OrderPaid` → consumer gửi email kèm vé. Học: producer/consumer, retry, dead-letter queue.
- [ ] **B24 · SignalR (có sẵn trong ASP.NET Core)** — sơ đồ ghế cập nhật realtime. Học: hub, group, Redis backplane.
- [ ] **B25 · NCrontab.Signed 3.4.0** — nhắc lịch trước sự kiện 24 giờ; nhả ghế giữ quá hạn. Học: BackgroundService + cron.
- [ ] **B26 · EFCore.BulkExtensions.SqlServer 10.0.1 + System.Text.Encoding.CodePages** — nhập 10.000 khách mời từ CSV/Excel. Học: bulk insert, xử lý encoding Windows-1258.
- [ ] **B27 · System.Data.SqlClient 4.9.1** — viết một truy vấn báo cáo bằng ADO.NET thuần để so với EF Core. Học: SqlCommand, khi nào bỏ ORM.
- [ ] **B28 · UAParser 3.1.47** — thống kê thiết bị và trình duyệt của người mua. Học: phân tích User-Agent.

### Giai đoạn 4 – Dữ liệu mở rộng

- [ ] **B29 · MongoDB.Driver 3.13.0** — khảo sát sau sự kiện, ban tổ chức tự tạo câu hỏi. Học: dữ liệu không cố định schema, aggregation.
- [ ] **B30 · NEST 7.17.5 (Elasticsearch)** — tìm sự kiện theo từ khóa không dấu, lọc giá và ngày, tìm gần tôi. Học: index, analyzer, geo query.

### Giai đoạn 5 – Microservices và tính năng nâng cao

- [ ] **B31 · Tách service** — Identity, Event, Order, Notification; dùng chung code qua TicketHub.Shared. Học: ranh giới service.
- [ ] **B32 · Ocelot 25.0.2 + Ocelot.QualityOfService.Polly 25.0.2** — gateway gom route, retry, circuit breaker. Học: API Gateway.
- [ ] **B33 · MMLib.SwaggerForOcelot 11.0.0** — gộp Swagger của mọi service tại gateway. Học: tài liệu API tập trung.
- [ ] **B34 · WorkflowEngine.NETCore-Core + ProviderForMSSQL 23.0.1** — duyệt sự kiện: Ban tổ chức gửi → Kiểm duyệt → Admin duyệt hoặc trả lại. Học: workflow engine, lưu trạng thái quy trình.
- [ ] **B35 · Microsoft.CodeAnalysis (Common, CSharp, Scripting) 5.0.0** — ban tổ chức tự viết luật giá, ví dụ giảm 20% nếu mua trước 30 ngày. Học: chạy code động, sandbox, timeout.

### Giai đoạn 6 – Vận hành

- [ ] **B36 · Serilog 4.4.0 + AspNetCore 10.0.0, Enrichers, Exceptions 8.4.0, Settings.Configuration 10.0.1, Sinks.Console/File/Async** — log có cấu trúc, CorrelationId xuyên service. Học: structured logging.
- [ ] **B37 · Sinks.Elasticsearch 10.0.0, Grafana.Loki 9.0.2, MongoDB 8.0.0, Formatting.Elasticsearch** — đẩy log tập trung, xem trên Grafana. Học: log tập trung.
- [ ] **B38 · Sentry.AspNetCore + Sentry.Serilog 6.12.1** — bắt và theo dõi lỗi. Học: error tracking.
- [ ] **B39 · prometheus-net 8.2.1 (AspNetCore, HealthChecks)** — metric vé bán mỗi phút, `/health`, dashboard Grafana. Học: giám sát.
- [ ] **B40 · Azure.Containers.Tools.Targets 1.23.0 + Docker** — đóng gói toàn bộ hệ thống bằng docker-compose. Học: container hóa.
- [ ] **B41 · DLL nội bộ (giống ThienAn.Machine.dll)** — tham chiếu một DLL đặt trong `lib/` bằng `HintPath`. Học: dùng thư viện không có trên NuGet, đưa vào Docker build.

## Frontend (Angular 15)

Frontend đi qua 6 giai đoạn, từ Angular cơ bản đến tối ưu bundle. Mỗi dòng ghi: công nghệ — việc cần làm — điều học được — bước backend cung cấp API (nếu có).

### Giai đoạn 0 – Nền tảng Angular

- [ ] **F1 · Angular CLI 15, TypeScript 4.8, component** — trang danh sách sự kiện với dữ liệu cứng. Học: binding, `@Input/@Output`, vòng đời component.
- [ ] **F2 · @angular/router** — danh sách → chi tiết `/events/:id`, trang 404, lazy-load module admin. Học: routing, lazy loading.
- [ ] **F3 · RxJS 7.5 + HttpClient** — gọi API sự kiện; ô tìm kiếm dùng `debounceTime` + `switchMap`. Học: operator, `async` pipe, tránh rò rỉ subscription. Ghép B1.
- [ ] **F4 · @delon/mock** — giả lập API khi backend chưa có (thư mục `_mock` như qa-ui). Học: mock dữ liệu, độ trễ giả.
- [ ] **F5 · @angular/forms (Reactive Forms)** — form tạo sự kiện, `FormArray` thêm hoặc xóa loại vé. Học: validator tự viết. Ghép B2–B4.
- [ ] **F6 · Service + BehaviorSubject** — `CartStore` giữ giỏ vé. Học: quản lý state bằng RxJS.

### Giai đoạn 1 – Giao diện admin

- [ ] **F7 · ng-zorro-antd 15** — làm lại F1–F5 bằng Card, Table, Form, Modal. Học: thư viện UI, theme LESS.
- [ ] **F8 · ng-alain + @delon/theme** — layout admin: sidebar, header, menu, breadcrumb; thử `ng g ng-alain:...` và `_cli-tpl`. Học: cấu trúc project ng-alain, `_HttpClient`.
- [ ] **F9 · @delon/abc (st, se, sv)** — bảng đơn hàng bằng `st`, trang chi tiết bằng `sv`. Học: component cấp cao của delon. Ghép B1.
- [ ] **F10 · @delon/util + dayjs** — format tiền, ngày giờ, đếm ngược "còn 3 ngày". Học: pipe tự viết.
- [ ] **F11 · ag-grid 29 (community → enterprise)** — trang quản lý sự kiện: lọc, sắp xếp, phân trang phía server; sau đó group và pivot doanh thu. Học: server-side row model, cell renderer. Chỉ dùng một kiểu package (xem phần Đối chiếu). Ghép B1.
- [ ] **F12 · perfect-scrollbar, screenfull, @angular/animations** — cuộn mượt, nút toàn màn hình, hiệu ứng mở thẻ. Học: tích hợp thư viện JS thuần, animation.

### Giai đoạn 2 – Đăng nhập và phân quyền

- [ ] **F13 · @delon/auth + @auth0/angular-jwt** — trang đăng nhập, interceptor gắn token, về trang login khi gặp 401. Học: interceptor, giải mã JWT. Ghép B7.
- [ ] **F14 · @delon/acl + Route Guard** — menu và nút thay đổi theo vai trò. Học: `CanActivate`, `*aclIf`. Ghép B7.
- [ ] **F15 · oidc-client** — nút đăng nhập bằng Google, trang callback, silent renew. Học: OIDC phía client. Ghép B8.
- [ ] **F16 · @delon/cache + js-base64** — cache danh mục; mã hóa tham số URL chia sẻ. Học: cache phía client.

### Giai đoạn 3 – Nội dung và media

- [ ] **F17 · CKEditor 5 (build-classic 41.2, angular 7, watchdog)** — mô tả sự kiện bằng rich text, upload ảnh vào nội dung. Học: upload adapter tự viết, watchdog tự khôi phục editor khi lỗi. Ghép B10, B13.
- [ ] **F18 · quill 1.3.7 + quill-image-resize-module** — ô bình luận dưới sự kiện. Học: so sánh hai editor.
- [ ] **F19 · nz-upload** — upload poster lên MinIO qua presigned URL, có thanh tiến trình. Học: `HttpEventType.UploadProgress`. Ghép B13.
- [ ] **F20 · ng-gallery + masonry-layout** — thư viện ảnh dạng lưới, xem phóng to. Học: lightbox, layout động. Ghép B14.
- [ ] **F21 · ng2-pdf-viewer + file-saver** — xem vé PDF trên web, tải vé và Excel danh sách khách. Học: xử lý Blob. Ghép B17, B19.

### Giai đoạn 4 – Realtime, lịch, bản đồ, biểu đồ

- [ ] **F22 · @microsoft/signalr 8** — sơ đồ ghế đổi màu ngay khi người khác giữ hoặc mua; đếm ngược 10 phút. Học: tự kết nối lại, chạy ngoài `NgZone`. Ghép B22, B24.
- [ ] **F23 · sortablejs** — kéo thả lịch trình và thứ tự loại vé. Học: drag & drop.
- [ ] **F24 · @fullcalendar 6 (daygrid, timegrid, list, interaction)** — lịch sự kiện theo tháng, tuần, dạng danh sách. Học: các view, xử lý kéo thả trên lịch.
- [ ] **F25 · @angular/google-maps (+ angular-baidu-maps)** — bản đồ địa điểm, trang "sự kiện gần tôi". Học: marker, geolocation. Ghép B30.
- [ ] **F26 · @delon/form** — ban tổ chức tự tạo phiếu khảo sát từ JSON Schema. Học: form động. Ghép B29.
- [ ] **F27 · ngx-charts, @delon/chart, ngx-trend** — dashboard doanh thu, vé bán theo ngày, tỉ lệ thiết bị. Học: các loại biểu đồ. Ghép B28.
- [ ] **F28 · @optimajet/workflow-designer-angular 9.1** — màn hình vẽ quy trình duyệt; màn hình duyệt và trả lại. Học: nhúng designer. Ghép B34.

### Giai đoạn 5 – Chất lượng code và tối ưu

- [ ] **F29 · Jasmine + Karma + @delon/testing** — test service (mock HttpClient), test component form. Học: `TestBed`, `HttpTestingController`, helper của delon.
- [ ] **F30 · Protractor 7** — test luồng đăng nhập → chọn ghế → thanh toán. Học: E2E. Protractor đã ngừng phát triển; học để đọc hiểu thư mục `e2e` của qa-ui.
- [ ] **F31 · ESLint (@angular-eslint 15.1 + plugin import, jsdoc, deprecation, prefer-arrow), Prettier, Stylelint (rational-order)** — chuẩn hóa TS, HTML, LESS theo cấu hình giống qa-ui. Học: rule, auto-fix.
- [ ] **F32 · lint-staged** — chạy lint và format trên file đã stage. Học: giữ code sạch trước commit. Husky là tùy chọn, qa-ui không dùng.
- [ ] **F33 · webpack-bundle-analyzer, source-map-explorer** — tìm thư viện làm bundle nặng (ag-grid, CKEditor…). Học: phân tích bundle, `OnPush`, `trackBy`, build bộ nhớ cao (`--max_old_space_size`) như script của qa-ui.

## Thứ tự làm song song

Làm theo 8 đợt dưới đây: mỗi đợt có bước backend và frontend đi cùng nhau, để giao diện luôn có API thật (hoặc mock) để gọi.

| Đợt | Backend | Frontend | Kết quả cuối đợt |
| --- | --- | --- | --- |
| 1 | B1–B6 | F1–F6 | Xem, tạo, sửa sự kiện; có test |
| 2 | — | F7–F12 | Giao diện admin ng-alain hoàn chỉnh |
| 3 | B7–B12 | F13–F16 | Đăng nhập JWT, Google, LDAP; phân quyền |
| 4 | B13–B21 | F17–F21 | Poster, vé QR, PDF ký số, email |
| 5 | B22–B28 | F22–F23 | Giữ ghế realtime, hàng đợi, job định kỳ |
| 6 | B29–B30 | F24–F27 | Khảo sát, tìm kiếm, bản đồ, dashboard |
| 7 | B31–B35 | F28 | Microservices, gateway, duyệt sự kiện |
| 8 | B36–B41 | F29–F33 | Log, giám sát, Docker; test và tối ưu FE |

B22–B23 (giữ ghế bằng Redis, RabbitMQ) và F22 (SignalR + sơ đồ ghế) là các bước đáng làm kỹ nhất.

## Đối chiếu với dự án uni-qa

Kế hoạch đã có mọi thư viện mà 15 file `.csproj` (đều `net10.0`) và `qa-ui/package.json` của uni-qa đang dùng. Trên toàn solution, mỗi package chỉ có một phiên bản. Dưới đây là những điểm đã đưa vào kế hoạch sau khi đối chiếu.

| Điểm trong uni-qa | Ở kế hoạch |
| --- | --- |
| `SkiaSharp.NativeAssets.Linux.NoDependencies` 4.154.0 để SkiaSharp chạy trong Docker Linux | Thêm vào B14 |
| Các gói con Serilog có phiên bản riêng (AspNetCore 10.0.0, Loki 9.0.2, MongoDB 8.0.0…) | Ghi rõ trong B36–B37 |
| Project `ExternalClients` (DHTNExternalClient, VisnamSignServerClient) | Thêm B18: client gọi dịch vụ ký số ngoài |
| `System.Drawing.Common` 6.0.0, `System.Data.SqlClient` 4.9.1, `System.Security.Permissions` | Thêm B15, B27, B12 |
| `ThienAn.Machine.dll` tham chiếu qua `HintPath` trong `lib/` | Thêm B41: dùng DLL nội bộ |
| Các gói CKEditor tách lẻ (build-classic, core, engine, utils, watchdog) | F17 dùng build-classic + watchdog |
| `@delon/testing` | F29 |
| Plugin ESLint, Stylelint cấu hình giống qa-ui | F31 |
| Chỉ có `lint-staged`, không có husky | F32: husky là tùy chọn |
| Có Protractor và thư mục `e2e` | F30, kèm ghi chú Protractor đã ngừng phát triển |

**Lưu ý khi học từ dự án thật:** qa-ui cài cùng lúc hai kiểu package ag-grid: kiểu module (`@ag-grid-community/core`, `@ag-grid-enterprise/core`) và kiểu gói gộp (`ag-grid-community`, `ag-grid-enterprise`). Trộn hai kiểu dễ làm ag-grid bị nạp hai lần, bundle nặng hơn và có thể báo lỗi license hoặc module. Ở F11 chỉ chọn một kiểu.

**Giới hạn của lần đối chiếu:** thư mục `qa-api` có rất nhiều file nên danh sách bị cắt bớt. Có thể còn `.csproj` chưa được đọc, nhưng mọi project trong `UniQA.Solution.sln` và `UniSystem.Solution.sln` đã được đọc đủ.
