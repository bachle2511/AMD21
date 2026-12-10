# Chuẩn bị chạy backend trên cloud

Backend đã được kiểm chứng cục bộ qua Kestrel, SQL Server LocalDB và WebSocket. Nhóm DevOps cần chọn PaaS, SQL Server, registry, cách định tuyến public origin, lưu khóa và quyền chạy migration. Các mục cấu hình dưới đây phục vụ lần triển khai tiếp theo.

## Cấu hình và hạ tầng

| Cấu hình | Dùng khi triển khai |
|---|---|
| `ASPNETCORE_ENVIRONMENT=Production` | OpenAPI động chỉ được map trong Development. Dùng [bản export](openapi.json) để tích hợp. |
| `ConnectionStrings__PollSurvey` | Trỏ đến SQL Server đích. Cấp qua secret store hoặc managed identity nếu nền tảng hỗ trợ. LocalDB chỉ là mặc định Windows trong Development. Bật mã hóa kết nối và xác minh chứng chỉ SQL Server. |
| `PublicUrls__FrontendBaseUrl` | Đặt URL HTTPS của SPA để `shareUrl` dùng đúng miền và đường dẫn. Nếu bỏ trống, API trả link tương đối `/poll/{code}`. |
| `FrontendCompatibility__AllowedOrigins__0` | Khi triển khai bản PollBuilder ZIP khác origin, khai báo origin HTTPS chính xác của SPA. Danh sách này chỉ mở CORS cho `/api/polls` và hub. [Hợp đồng token và Render](../API_CONTRACT.md) |
| `AllowedHosts` | Đặt tên host công khai được phép, dùng dấu chấm phẩy nếu có nhiều host. Proxy cũng cần kiểm tra host đầu vào. |
| `ReverseProxy__KnownProxies__0` | IP của proxy tin cậy nối trực tiếp tới Kestrel. Có thể thêm các mục `__1`, `__2` cho các last hop hợp lệ. Bỏ cấu hình khi Kestrel nhận TLS trực tiếp. |
| `DataProtection__KeyRingPath` | Đường dẫn tuyệt đối tới thư mục có quyền ghi của tiến trình và volume bền vững, ví dụ `/var/lib/pollsurvey/keys`. Giữ `ApplicationName` là `PollSurvey.Api` khi nâng cấp. |
| `PollExpiry__Enabled`, `PollExpiry__IntervalSeconds` | Giữ bật worker. Mặc định quét mỗi 5 giây. Theo dõi độ trễ trước khi đổi chu kỳ. |
| `Logging__LogLevel__Default`, `Logging__LogLevel__Microsoft__EntityFrameworkCore` | Điểm khởi đầu là `Information` cho app và `Warning` cho EF Core. Giữ log backend trong sink có phân quyền. Không bật EF sensitive-data logging, không log header `Cookie`, `Set-Cookie`, body, chuỗi kết nối hoặc biến chứa bí mật tại proxy và ứng dụng. |

Tệp khóa Data Protection cần phân quyền tối thiểu và cơ chế bảo vệ khóa khi lưu. Khi dùng `PersistKeysToFileSystem`, lần ghi khóa suy ra từ cấu hình này chưa có XML encryptor. Chọn volume riêng được mã hóa, kiểm soát quyền đọc ghi và backup, hoặc tích hợp cơ chế bảo vệ key ring phù hợp với PaaS trước khi phát hành. Khi giữ cùng key ring, khởi động lại host vẫn giải mã cookie voter đã cấp. Khi mất key ring, các phiên cũ không còn được nhận diện và có thể nhận cookie mới. Cookie creator dùng hash lưu trên DB và có cơ chế độc lập. [Data Protection trong container](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/default-settings?view=aspnetcore-10.0) · [Cấu hình Data Protection và mã hóa khi lưu](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview?view=aspnetcore-10.0)

## TLS, WebSocket và origin

Bản PollBuilder ZIP có thể ở domain riêng và dùng hợp đồng token qua header. API dùng cookie tiếp tục phục vụ qua cùng origin. Cấu hình dưới đây áp dụng theo topology của từng client.

- Khuyến nghị cùng một public origin HTTPS. Proxy phục vụ SPA và định tuyến `/polls` cùng `/hubs/polls` vào backend. Giữ nguyên path để cookie creator vẫn có hiệu lực theo từng poll. Chuyển nguyên `Origin` của browser và giữ public `Host` sau khi proxy kiểm tra tên miền.
- Nếu proxy kết thúc TLS và gọi Kestrel bằng HTTP, khai báo chính xác IP last hop. Proxy tạo lại `X-Forwarded-Proto` và `X-Forwarded-For` từ kết nối thực. Middleware xử lý tối đa một hop từ các IP đã cấu hình trước khi route, kiểm tra HTTPS và origin. Host lấy từ HTTP `Host`. Giữ backend ở mạng riêng và dùng TLS trực tiếp tới Kestrel nếu PaaS không cung cấp last hop cố định hoặc cơ chế chuyển tiếp tin cậy đã được kiểm chứng. Tránh bật biến môi trường tự động tin forwarded headers toàn cục.
- Bật WebSocket upgrade, cho phép kết nối dài và định tuyến cả negotiate lẫn WSS vào cùng hub. Kiểm tra trên URL public bằng browser thật, gồm reconnect, vote, close và auto-expiry. Chuẩn bị timeout idle của proxy phù hợp với heartbeat.
- `Secure`, `HttpOnly`, `SameSite=Lax` và đường dẫn cookie vẫn phải giữ nguyên. Dùng code chính tắc từ API khi gọi route creator. Kiểm tra cookie qua origin công khai sau khi thay đổi proxy. [Proxy và forwarded headers](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0) · [Tích hợp frontend](frontend-handover.md)

SignalR đang giữ connection và nhóm trong process. Khởi đầu với một replica phù hợp cho demo. Khi cần tăng replica, chọn managed SignalR hoặc backplane có hỗ trợ nhóm, kiểm tra yêu cầu affinity của transport và dùng key ring dùng chung được bảo vệ. Workload nhiều replica cũng chạy nhiều worker expiry. Khóa SQL giữ chuyển trạng thái đúng một lần nhưng các worker sẽ tranh công quét. Cân nhắc tách quyền chạy worker theo cấu hình sau khi đo tải. [Scale-out SignalR](https://learn.microsoft.com/en-us/aspnet/core/signalr/scale?view=aspnetcore-10.0)

## Health checks và vận hành

- `GET /health/live` trả `200 Healthy` nếu tiến trình xử lý được request. Dùng cho liveness.
- `GET /health/ready` thử mở kết nối SQL Server trong tối đa 3 giây theo timeout probe, trả `200 Healthy` hoặc `503 Unhealthy`. Body chỉ chứa trạng thái. Readiness kiểm tra kết nối và quyền mở DB. Kiểm tra migration, quyền ghi và schema trong bước phát hành trước khi chuyển traffic. Giới hạn probe ở mạng quản trị hoặc proxy nội bộ nếu nền tảng hỗ trợ. [ASP.NET Core health checks](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/health-checks?view=aspnetcore-10.0)
- Đặt giới hạn tốc độ và kích thước request tại ingress theo từng luồng tạo poll, ghi phiếu/phản hồi, mở phiên và negotiate hub. Đo lưu lượng mẫu trước khi chọn ngưỡng. IP dùng chung và mạng trường học có thể có nhiều người hợp lệ phía sau cùng NAT. Unique index bảo đảm một lần trên mỗi cookie mỗi poll. Người dùng có thể xóa cookie hoặc dùng profile khác.
- Theo dõi 5xx, 409, độ trễ SQL và khóa, số kết nối WebSocket, nhịp expiry và lỗi push. Kiểm tra và loại thông tin xác thực ở log pipeline trước khi chia sẻ log. Trong một nhánh lỗi SQL hiếm, thông báo lỗi unique có thể chứa hash nhị phân. Sử dụng sink hạn quyền và đưa vào dashboard vận hành theo loại lỗi và số lần, tránh log SQL thô công khai.

## Migration và CI/CD

1. Dùng SQL Server thử riêng, cấp biến `POLLSURVEY_TEST_CONNECTION_STRING` cho bài test. Fixture thay catalog bằng tên ngẫu nhiên và cần quyền tạo DB trên server thử. Dùng identity khác với production. LocalDB vẫn là fallback cho Windows. [Cấu hình kiểm thử SQL](database-design.md)
2. Thống nhất phiên bản SDK với nhóm và runner, bên cạnh .NET 10 runtime cho các assembly `net10.0`. Phiên kiểm chứng dùng chính xác SDK `11.0.100`. Root `global.json` đang chọn Microsoft Testing Platform. Khi nhóm có .NET 10 SDK đã xác nhận đồng nhất, có thể pin SDK đó với `rollForward: disable`, giữ mục `test.runner` và chạy lại toàn bộ suite trước khi ghép.
3. CI chạy restore, NuGet Audit, build, `dotnet format ... --verify-no-changes --severity warn` và toàn bộ unit/integration. Phát hiện advisory qua NuGet Audit trong restore và cấu hình policy fail theo mức độ của nhóm. Lệnh liệt kê package chỉ cho biết kết quả tra cứu. [Kết quả và lệnh QA](final-backend-review.md) · [NuGet Audit](https://learn.microsoft.com/en-us/nuget/concepts/auditing-packages) · [global.json](https://learn.microsoft.com/en-us/dotnet/core/tools/global-json)
4. Dùng Docker multi-stage với SDK đã chốt để build và publish, image runtime ASP.NET Core 10 để chạy, user hạn quyền, dữ liệu và key ring ngoài image. Bỏ course materials, secret, test output và verification artifacts khỏi build context qua `.dockerignore` khi tạo Dockerfile.
5. Tạo SQL idempotent có thể review hoặc EF migration bundle từ cùng revision với image. Chạy thử trên DB trống và staging có dữ liệu, kiểm tra backup, tên DB, schema và khả năng phục hồi. Một job có quyền thay đổi schema chạy trước app. Tài khoản runtime chỉ cần quyền ứng dụng.

```powershell
dotnet tool restore
dotnet ef migrations has-pending-model-changes --project PollSurvey.Api -- --environment Development
New-Item -ItemType Directory -Path artifacts -Force | Out-Null
dotnet ef migrations script --idempotent --project PollSurvey.Api --output artifacts/pollsurvey-migrations.sql -- --environment Development
```

6. Khi được duyệt, cấu hình GitHub Actions build image sau push lên `main`, push registry sau khi kiểm tra đạt rồi chạy migration và cập nhật PaaS. Dùng secrets của GitHub Environment hoặc identity liên kết. Sau rollout, smoke test HTTPS/WSS public, đóng/mở lại container để thử cookie, xác minh probe và cập nhật URL live trong README. [Chiến lược áp dụng migration EF Core](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying)
