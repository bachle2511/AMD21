# Backend Phase 9 — PollPulse integration note

This backend is integrated with the unchanged PollPulse React frontend in the repository-level `frontend/` folder. For the complete local Docker Compose setup, environment variables, URLs, frontend contract, live-vote walkthrough, and CI instructions, follow the repository root [`README.md`](../README.md).

The original Phase 9 `/polls` REST routes and `/hubs/polls` hub alias remain available. PollPulse uses the compatibility API at `/api/polls` and SignalR at `/hubs/poll`.

---

# Poll & Survey Builder

Backend cho AMD201 Topic 02. API hỗ trợ single-choice, yes/no, rating 1–5 và câu trả lời mở, với thời hạn tùy chọn và kết quả trực tiếp qua SignalR. Creator có thể đóng poll, đọc câu trả lời mở theo trang và xem analytics theo phút UTC cho poll có lựa chọn. [Kiến trúc](docs/architecture.md) · [Thiết kế dữ liệu](docs/database-design.md) · [Hợp đồng API](docs/api-contract.md) · [Loại câu hỏi](docs/question-types.md) · [Analytics Dashboard](docs/analytics-dashboard.md).

Backend đã hoàn tất QA Phase 7. Phase 9 ghép React với API token và SQL Server LocalDB. Docker, GitHub Actions và URL cloud cần kiểm chứng trong repo nhóm. [Bàn giao frontend](docs/frontend-handover.md) · [OpenAPI đã export](docs/openapi.json) · [Ma trận yêu cầu](docs/requirements-traceability.md) · [Review cuối](docs/final-backend-review.md) · [Production readiness](docs/production-readiness.md)

Phase 8 chuẩn bị bản nguồn bàn giao và quy trình ghép vào repository sẵn có của nhóm. [Danh sách tệp, kiểm chứng bản sạch và hướng dẫn Git](docs/git-handover.md)

ZIP frontend PollBuilder dùng hợp đồng token qua header ở `/api/polls`. Chọn profile `frontend-compat` để chạy với Vite cổng 62520, rồi tắt mock trong cấu hình frontend. [Hợp đồng tương thích, CORS và cấu hình Render](API_CONTRACT.md)

## Chạy React với API thật

Sau khi áp dụng các migration trong mục LocalDB, chạy `dotnet run --project PollSurvey.Api --launch-profile frontend-compat` từ solution. Mở một cửa sổ PowerShell ở thư mục React có `package.json` và chạy:

```powershell
$env:VITE_USE_MOCK = 'false'
$env:VITE_API_URL = 'http://localhost:5000'
npm run dev -- --host localhost --port 62520 --strictPort
```

Mở `http://localhost:62520/create`. Tạo từng loại poll, mở link bỏ phiếu ở profile trình duyệt khác và quan sát trang kết quả của creator. Với open text, creator có thể đọc câu trả lời theo trang. Với poll có lựa chọn, creator có thể mở analytics. Cấu hình expiry trong form để kiểm tra tự đóng và thời điểm từ chối gửi phiếu. [JSON và SignalR dành cho nhóm tích hợp](API_CONTRACT.md)

## Yêu cầu môi trường

- Windows, Visual Studio 2026 với workload ASP.NET và SQL Server Express LocalDB.
- Project target `net10.0`. Có thể kiểm tra công cụ bằng `dotnet --list-sdks` và `sqllocaldb versions`.
- `global.json` hiện chọn Microsoft Testing Platform cho xUnit v3. Để dev và CI dùng cùng SDK, đề xuất cùng cài SDK `10.0.404`, rồi thêm phần `sdk` vào file này như dưới đây. Máy phát triển hiện có SDK `11.0.100`, đã dùng để build `net10.0`. Khi tạo CI, cho runner lấy SDK từ cùng `global.json`.

```json
{
  "sdk": {
    "version": "10.0.404",
    "rollForward": "disable",
    "allowPrerelease": false
  },
  "test": {
    "runner": "Microsoft.Testing.Platform"
  }
}
```

## Khởi tạo LocalDB và chạy test

Chạy các lệnh sau trong PowerShell tại thư mục gốc solution.

```powershell
sqllocaldb start MSSQLLocalDB
dotnet tool restore
dotnet restore PollSurveyBuilder.slnx
dotnet ef database update --project PollSurvey.Api -- --environment Development
dotnet build PollSurveyBuilder.slnx
dotnet test --solution PollSurveyBuilder.slnx
```

Để chạy từng nhóm, dùng `dotnet test --project tests/PollSurvey.UnitTests` hoặc `dotnet test --project tests/PollSurvey.IntegrationTests`. Integration tests dùng `WebApplicationFactory` và tạo catalog riêng `PollSurveyIntegration_<guid>`. LocalDB là mặc định. Có thể cấp `POLLSURVEY_TEST_CONNECTION_STRING` trỏ đến SQL Server thử nghiệm có quyền tạo catalog. Fixture thay tên catalog được cung cấp bằng tên ngẫu nhiên. Database kiểm thử được giữ để kiểm tra sau đó. [Cách cấu hình SQL test](docs/database-design.md)

`database update` tạo `PollSurveyDb` trên LocalDB nếu database chưa tồn tại và áp dụng các migration đang thiếu. LocalDB dùng Windows Integrated Authentication. Khi dùng SQL Server bên ngoài, cung cấp `ConnectionStrings__PollSurvey` qua môi trường hoặc secret store và chọn đúng môi trường trước khi chạy migration.

Với `PollSurveyDb` đã có, dùng các lệnh chỉ đọc sau để kiểm tra migration đã áp dụng và model hiện tại.

```powershell
dotnet ef migrations list --project PollSurvey.Api -- --environment Development
dotnet ef migrations has-pending-model-changes --project PollSurvey.Api -- --environment Development
```

## Chạy thủ công trong Visual Studio

1. Mở `PollSurveyBuilder.slnx` và chọn `PollSurvey.Api` làm startup project. Mở **View → Terminal** và chạy các lệnh khởi tạo phía trên.
2. Chọn launch profile **https** rồi bấm **F5** hoặc **Ctrl+F5**. Địa chỉ mặc định là `https://localhost:7234`. Khi Visual Studio yêu cầu tin cậy chứng chỉ phát triển của máy, xác nhận nếu phù hợp với thiết lập cục bộ của bạn.
3. Mở [PollSurvey.Api.http](PollSurvey.Api/PollSurvey.Api.http). Gửi `createPoll` rồi `openPoll`. Hai request trả `201` và `200`. Gửi request kết quả để thấy `totalVotes: 0`. Để gửi vote và close trong editor, lấy riêng giá trị của `__Host-poll-voter` từ response `openPoll` và `poll-creator` từ `createPoll`, đặt vào file `PollSurvey.Api/.env` cục bộ với tên `POLL_VOTER_COOKIE`, `POLL_CREATOR_COOKIE`. File này đã được Git ignore. Tránh chia sẻ giá trị thật. Để giữ cookie tự động trong bộ nhớ và thử nhiều phiên, dùng PowerShell bên dưới.
4. Có thể chạy bài test từ **Test → Test Explorer → Run All Tests** hoặc Terminal. OpenAPI JSON trong Development ở `https://localhost:7234/openapi/v1.json`.
5. Để kiểm tra dữ liệu trong Visual Studio, mở **View → SQL Server Object Explorer**, kết nối `(localdb)\MSSQLLocalDB` bằng Windows Authentication, mở `PollSurveyDb` và chạy truy vấn trong [thiết kế dữ liệu](docs/database-design.md).

### Kiểm tra luồng vote và close từ Terminal

Chạy bằng PowerShell 7 sau khi API khởi động. Ba session giữ cookie riêng và các lệnh in mã HTTP hoặc số liệu công khai.

```powershell
$base = 'https://localhost:7234'
$origin = @{ Origin = $base }
$create = Invoke-WebRequest "$base/polls" -Method Post -Headers $origin -ContentType 'application/json' -Body '{"question":"Which day?","options":["Friday","Saturday"]}' -SessionVariable creator
$pollUrl = "$base/polls/$(($create.Content | ConvertFrom-Json).code)"
Invoke-WebRequest $pollUrl -SessionVariable voterA | Select-Object StatusCode
Invoke-WebRequest $pollUrl -SessionVariable voterB | Select-Object StatusCode
(Invoke-WebRequest "$pollUrl/vote" -Method Post -Headers $origin -ContentType 'application/json' -Body '{"optionNumber":1}' -WebSession $voterA).StatusCode
(Invoke-WebRequest "$pollUrl/vote" -Method Post -Headers $origin -ContentType 'application/json' -Body '{"optionNumber":1}' -WebSession $voterA -SkipHttpErrorCheck).StatusCode
(Invoke-WebRequest "$pollUrl/vote" -Method Post -Headers $origin -ContentType 'application/json' -Body '{"optionNumber":2}' -WebSession $voterB).StatusCode
Invoke-RestMethod "$pollUrl/results"
(Invoke-WebRequest "$pollUrl/closure" -Method Put -Headers $origin -WebSession $voterB -SkipHttpErrorCheck).StatusCode
(Invoke-WebRequest "$pollUrl/closure" -Method Put -Headers $origin -WebSession $creator).StatusCode
(Invoke-WebRequest "$pollUrl/vote" -Method Post -Headers $origin -ContentType 'application/json' -Body '{"optionNumber":2}' -WebSession $voterB -SkipHttpErrorCheck).StatusCode
Invoke-RestMethod "$pollUrl/results"
```

Hai lần đọc đầu trả `200`. Ba lần bỏ phiếu đầu trả `200`, `409`, `200`. Kết quả có hai phiếu và mỗi lựa chọn chiếm 50%. Yêu cầu đóng với cookie voter trả `401`, với cookie creator trả `204`, rồi vote tiếp trả `409`. Kết quả cuối có `status: "closed"`, `revision: 3` và giữ nguyên hai phiếu.

### Theo dõi kết quả trực tiếp

Khởi động profile `https` và kết nối SignalR tới `https://localhost:7234/hubs/polls`. Đăng ký `ResultsUpdated` trước khi gọi `JoinPoll` bằng mã nhận từ `POST /polls`. Mở hai client theo dõi cùng poll rồi dùng file `.http` hoặc PowerShell để bỏ phiếu. Cả hai client đang kết nối có thể nhận snapshot mà không phải gọi lại GET. Cách kết nối từ React hoặc Vue, kiểm thử transport và đồng bộ lại sau reconnect có trong [hướng dẫn SignalR](docs/signalr-integration.md).

### Thử tự đóng poll

Áp dụng migration trước khi chạy API. Trong file `.http`, chạy `createExpiringPoll` để tạo poll có hạn sau một phút, mở poll rồi gửi một phiếu. Sau hạn, kết quả REST trả `closed` với `closeReason: "expired"`, vote trả `409`, và worker phát snapshot cuối cho nhóm SignalR. Worker chạy ngay khi khởi động và chờ mặc định 5 giây giữa các lượt. Dùng `PollExpiry__IntervalSeconds` để đổi chu kỳ cho tiến trình API. [Vòng đời, countdown và kiểm thử hết hạn](docs/poll-expiry.md)

### Thử từng loại câu hỏi

Chạy `createPoll`, `createYesNoPoll`, `createRatingPoll` hoặc `createOpenTextPoll` trong file `.http`. Sau khi mở poll để nhận cookie voter, gửi `/vote` cho ba loại có lựa chọn hoặc `/responses` cho câu trả lời mở. Gửi bằng các phiên cookie khác nhau để mô phỏng nhiều người. Dùng riêng cookie creator của poll đang thử khi gọi `GET /responses`. Kết quả công khai và sự kiện `ResultsUpdated` của open-text chỉ hiển thị số lượng phản hồi. [Các bước thử trong Visual Studio](docs/question-types.md#kiểm-thử-trong-visual-studio)

### Thử Analytics Dashboard

1. Trong file `.http`, gửi `createPoll` và giữ cookie của đúng poll. Gửi `analyticsDefault`. API trả `200`, `totalVotes: 0`, hai chuỗi rỗng và hai chỉ số nổi bật bằng `null`.
2. Dùng một hoặc nhiều phiên voter để gửi phiếu. Gọi lại `analyticsDefault` và `analyticsFrom`. Nếu cần đối chiếu phút UTC, gửi phiếu ở các phút khác nhau. Chọn khoảng bao gồm thời điểm đã bỏ phiếu.
3. Gửi `analyticsInvalidRange` để thấy `400`. Có thể gọi bằng một cửa sổ PowerShell hoặc profile trình duyệt không mang cookie để kiểm tra `401`.
4. Đóng poll bằng phiên creator và đọc lại analytics. Trạng thái chuyển thành `closed` và các phiếu trong cùng khoảng vẫn được tính. Dùng SQL Server Object Explorer để đối chiếu theo `PollId`, `VotedAtUtc` và `OptionNumber`. [Các bước, ví dụ JSON và tích hợp biểu đồ](docs/analytics-dashboard.md)

## Kết quả kiểm chứng Phase 1

Ngày 08/12/2026, build thành công với **0 lỗi và 0 cảnh báo**. xUnit chạy **34 test đạt, 0 thất bại, 0 bỏ qua**. EF CLI `10.0.15` xác nhận `20261207000000_InitialCreate` đã áp dụng và model khớp migration gần nhất.

`POST /polls` qua HTTPS trả `201` và lưu poll cùng hai lựa chọn vào `PollSurveyDb`. `GET /polls/{code}` trả `200` khi dùng mã viết thường và không gửi cookie. Sáu POST sai đầu vào trả `400`, hai GET dùng mã sai hoặc không tồn tại trả `404`. Cookie creator có `Secure`, `HttpOnly`, `SameSite=Lax`, thời hạn 30 ngày và giới hạn đường dẫn theo poll. Hash SHA-256 tính từ credential nhận được khớp với `OwnerHash` 32 byte trong SQL Server.

Sau khi gỡ ví dụ `WeatherForecast` và khởi động lại API, poll đã lưu vẫn đọc được. `/weatherforecast` trả `404` và OpenAPI liệt kê hai route của Phase 1.

## Kết quả kiểm chứng Phase 2

Build solution có 0 lỗi và 0 cảnh báo. Chạy toàn bộ solution đạt 54 unit tests và 19 integration tests, với 0 thất bại và 0 bỏ qua. Integration tests bao phủ dữ liệu lưu trong SQL Server, bỏ phiếu đồng thời, vote chạy cùng lúc với thao tác đóng, cookie không hợp lệ và origin khác.

Luồng HTTPS trên LocalDB tạo và đọc poll, nhận hai phiếu từ hai phiên cookie độc lập, chặn phiếu trùng, chặn đóng khi thiếu cookie creator và chặn bỏ phiếu sau khi đóng. SQL Server lưu đúng hai phiếu. API trả tỷ lệ 50% cho mỗi lựa chọn. Revision tăng từ 0 lên 3 sau hai lần bỏ phiếu và một lần đóng. Lần gọi đóng lặp giữ nguyên kết quả.

## Kết quả kiểm chứng Phase 3

Build solution thành công với 0 lỗi và 0 cảnh báo. Bộ test đầy đủ có 57 unit tests và 30 integration tests đạt, 0 thất bại, 0 bỏ qua. Integration tests chạy qua WebSocket trong bộ nhớ của TestServer và database LocalDB riêng. Kiểm thử bao phủ reconnect tự động, join lại, đồng bộ REST, rollback và hai revision nhất quán từ vote đồng thời.

Lượt Kestrel riêng dùng ba kết nối WSS nhận HTTP `101`. Hai client ở cùng poll nhận `ResultsUpdated` sau vote và close. Client ở poll khác không nhận sự kiện trong khoảng quan sát 750 ms. Phiếu trùng và lần đóng lặp không phát sự kiện trong khoảng quan sát. Payload khớp REST và dữ liệu trong catalog SQL Server dành riêng cho kiểm thử.

## Kết quả kiểm chứng Phase 4

Build solution có 0 lỗi và 0 cảnh báo. Chạy toàn bộ solution đạt 71 unit tests và 48 integration tests, với 0 thất bại và 0 bỏ qua. Kiểm thử TestServer và LocalDB riêng kiểm tra biên thời gian, các request đồng thời, khởi động lại worker và cách ly nhóm SignalR.

Lượt Kestrel riêng có ba client WSS nhận HTTP `101`. Hai client cùng poll nhận snapshot vote ở revision 1 rồi snapshot `closed` và `expired` ở revision 2 dù không có thao tác ghi mới. REST khớp payload, SQL Server xác nhận `ClosedAtUtc = ExpiresAtUtc` và một phiếu còn nguyên. Sau hai chu kỳ worker, revision và số phiếu vẫn giữ nguyên. Migration `20261208053339_AddPollExpiryIndex` đã được áp dụng trên `PollSurveyDb` hiện có.

## Kết quả kiểm chứng Phase 5

Build solution có 0 lỗi và 0 cảnh báo. Toàn bộ suite đạt 89 unit tests và 87 integration tests, 0 thất bại và 0 bỏ qua. Integration tests dùng TestServer và SQL Server LocalDB riêng. Kiểm thử gồm chống ghi trùng đồng thời, close và expiry, quyền creator, phân trang và quyền riêng tư SignalR.

Lượt Kestrel riêng kiểm tra đủ bốn loại poll qua HTTPS. Rating `1, 3, 5` trả `averageRating: 3`. Hai client WSS nhận `responseCount: 1` trước khi gọi GET results, với `totalVotes: 0` và không có nội dung phản hồi. Chỉ creator lấy được nội dung qua REST. `sqlcmd` xác nhận dữ liệu đã lưu ở catalog riêng. Phase 5 dùng lại hai migration đang có.

## Kết quả kiểm chứng Phase 6

Build solution có **0 lỗi, 0 cảnh báo**. Toàn bộ suite có **215 test đạt**, gồm 104 unit tests và 111 integration tests. Có 0 thất bại và 0 bỏ qua. Cả 176 test của Phase 5 tiếp tục đạt.

Lượt Kestrel qua HTTPS dùng LocalDB riêng. SQL có 10 phiếu lịch sử tổng hợp, với 8 phiếu nằm trong khoảng thử. API trả chuỗi tổng `3 / 3 / 2`, phút cao điểm sớm nhất, và lựa chọn Beta có 5 phiếu với xu hướng `1 / 3 / 1`. `sqlcmd` xác nhận từng nhóm. Một phiếu gửi qua HTTP sau đó đưa tổng công khai lên 11. WebSocket thật nhận HTTP `101` và nhận `ResultsUpdated` sau vote và close. Analytics lịch sử vẫn trả 8 phiếu sau khi đóng. Lượt thử HTTPS tắt worker hết hạn riêng cho tiến trình này. Lịch sử sau hết hạn được kiểm tra trong integration tests.

EF xác nhận model khớp hai migration đã có. Kế hoạch truy vấn thực tế trên 24.000 phiếu tổng hợp cho thấy SQL Server dùng index thời gian khi truy vấn khoảng một giờ. [SQL và kết quả đo](docs/database-design.md#truy-vấn-analytics-và-chỉ-mục)

## Kết quả kiểm chứng Phase 7

Build có **0 lỗi, 0 cảnh báo**. Toàn bộ **220 test đạt**, gồm 104 unit và 116 integration, với 0 thất bại và 0 bỏ qua. Năm test mới kiểm tra forwarded headers từ peer tin cậy, liveness/readiness khi thiếu SQL configuration, OpenAPI ở Production và cookie voter qua hai host dùng chung key ring.

Smoke trên Kestrel dùng HTTPS và ba WebSocket thật nhận `101`. Hai probe healthy. Tám operation đã có trong OpenAPI. SQL Server xác nhận 5 poll, 7 phiếu gửi qua HTTP, 1 phản hồi mở và hai migration trong catalog riêng. `PollSurveyDb` giữ dữ liệu ban đầu. [Lệnh, kết quả và các giới hạn đã ghi nhận](docs/final-backend-review.md)
