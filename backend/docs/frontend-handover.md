# Bàn giao API cho frontend

React PollBuilder Phase 9 dùng token qua header cho cả bốn loại câu hỏi, hạn, câu trả lời riêng và analytics. Cấu hình Vite, CORS và hub cho React nằm trong tài liệu API tương thích. Phần dưới mô tả API dùng cookie và cùng origin. [Hợp đồng /api/polls cho React](../API_CONTRACT.md)

Backend gồm ASP.NET Core Web API dùng controller trên .NET 10, EF Core 10.0.15 và SQL Server. Windows dev dùng SQL Server Express LocalDB. SignalR cung cấp kết quả trực tiếp qua WebSocket. Backend phục vụ API, hub và OpenAPI trong môi trường Development. Đội frontend phụ trách SPA React hoặc Vue.

## Chạy cục bộ

Từ thư mục gốc solution, chạy các lệnh sau khi đã có .NET SDK và SQL Server Express LocalDB. Xem phiên bản SDK trong [README](../README.md).

```powershell
sqllocaldb start MSSQLLocalDB
dotnet tool restore
dotnet ef database update --project PollSurvey.Api -- --environment Development
dotnet run --project PollSurvey.Api --launch-profile https
```

Trong Visual Studio, có thể chọn `PollSurvey.Api` làm startup project và chạy profile **https**. API trực tiếp mặc định ở `https://localhost:7234`. Dùng chứng chỉ phát triển được môi trường của nhóm tin cậy. Mở mẫu [PollSurvey.Api.http](../PollSurvey.Api/PollSurvey.Api.http) để gửi request thử. Với React hoặc Vue, dùng các đường dẫn tương đối `/polls` và `/hubs/polls` qua cùng HTTPS origin của trang web.

## Cookie và lỗi

| Cookie | Cách nhận và dùng |
|---|---|
| `__Host-poll-voter` | Mở `GET /polls/{code}` qua HTTPS trước khi bỏ phiếu hoặc trả lời. Server cấp cookie phiên nếu chưa có cookie hợp lệ. Cookie host-only, `Path=/`, `Secure`, `HttpOnly`, `SameSite=Lax`. Giới hạn một lượt tính theo cookie trên từng poll. Mở profile trình duyệt khác hoặc xóa cookie tạo phiên khác. |
| `poll-creator` | `POST /polls` cấp cookie riêng cho poll với `Path=/polls/{CODE}`, `Secure`, `HttpOnly`, `SameSite=Lax` và thời hạn 30 ngày. Cookie này dùng để đóng poll, đọc nội dung trả lời mở và xem analytics. Browser so khớp `Path` phân biệt hoa thường nên dùng `code` viết hoa từ response. |

Giữ cùng origin và dùng `credentials: "same-origin"` trong `fetch`. Browser tự gửi cookie phù hợp. Credential ở lại trong cookie `HttpOnly`. URL chia sẻ và `code` công khai có thể gửi cho người khác. Khi người dùng xóa cookie hoặc đổi profile, phiên mới không có credential creator của poll cũ. Hướng dẫn họ quản lý poll trên profile đã tạo poll. Trạng thái UI có thể ẩn nút theo ngữ cảnh, còn server xác thực quyền cho từng thao tác.

Lỗi thường dùng `application/problem+json`. Mã nghiệp vụ ở `code` khi endpoint quy định. Lỗi binding hoặc tạo poll dùng `ValidationProblemDetails` và có thể có `errors`. `type`, `detail`, `instance` hoặc `traceId` phụ thuộc trường hợp. Frontend chọn thông báo dựa trên HTTP status, `code` hoặc tên field, vì `title` có thể thay đổi.

```json
{ "title": "This session has already voted.", "status": 409, "code": "duplicate_vote" }
```

```json
{
  "title": "One or more validation errors occurred.",
  "status": 400,
  "errors": { "options": ["Provide between 2 and 6 options."] }
}
```

Dùng `Content-Type: application/json` cho POST. Body sai hoặc sai kiểu có thể trả `400` từ binder, và media type không được hỗ trợ có thể trả `415`. Tạo, vote, gửi văn bản và đóng poll có guard trả `403 invalid_origin` hoặc `https_required`. Hãy gọi HTTPS trực tiếp vì HTTP có thể nhận redirect trước khi vào controller. `204 No Content` có body rỗng, nên chỉ đọc JSON cho response có nội dung.

## Tám endpoint REST

Các giá trị dưới đây là ví dụ minh họa cho UI. Giờ gửi và kết quả thực tế do backend trả về.

### 1. `POST /polls`

Tạo poll rồi lưu `code` để mở trang quản lý hoặc trang vote. `questionType` mặc định là `singleChoice`. Tên loại phân biệt hoa thường. Sau trim, câu hỏi có 1–300 ký tự. Single-choice cần 2–6 lựa chọn dài 1–100 ký tự mỗi nhãn. Nhãn khác nhau khi đã trim và bỏ qua khác biệt hoa thường. Với ba loại còn lại, bỏ `options` hoặc gửi `null`.

```json
{
  "question": "Which day works best for the demo?",
  "questionType": "singleChoice",
  "options": ["Friday", "Saturday"],
  "expiresAtUtc": "2030-06-01T09:30:00Z"
}
```

Ba request đầy đủ cho các loại còn lại, mỗi dòng là một body riêng.

```jsonl
{"question":"Ship the feature?","questionType":"yesNo"}
{"question":"Rate the demo","questionType":"rating"}
{"question":"What could we improve?","questionType":"openText"}
```

`201 Created` trả `Location: /polls/7K3M9Q2B`, cookie creator và body sau. `400` báo sai validation. `403` áp dụng guard của thao tác ghi.

```json
{
  "code": "7K3M9Q2B",
  "shareUrl": "/poll/7K3M9Q2B",
  "question": "Which day works best for the demo?",
  "questionType": "singleChoice",
  "options": [{"optionNumber":1,"label":"Friday"},{"optionNumber":2,"label":"Saturday"}],
  "status": "open",
  "expiresAtUtc": "2030-06-01T09:30:00Z",
  "closedAtUtc": null,
  "closeReason": null
}
```

Ở cùng hình dạng response, `yesNo` sinh `Yes` số 1 và `No` số 2, `rating` sinh nhãn `"1"` đến `"5"` với số lựa chọn tương ứng và `openText` có `options: []`. Khi bỏ thời hạn hoặc gửi `null`, `expiresAtUtc` bằng `null`. `shareUrl` là route SPA `/poll/{code}`. Nếu đã cấu hình `PublicUrls__FrontendBaseUrl`, trường này là URL tuyệt đối của frontend.

### 2. `GET /polls/{code}`

Ví dụ `GET /polls/7k3m9q2b` có body rỗng. `200 OK` trả đầy đủ DTO poll như response `201` phía trên, với `code` chuẩn hóa thành `7K3M9Q2B`, trạng thái hiện tại và cookie voter khi cần. `404 poll_not_found` áp dụng cho mã sai định dạng hoặc chưa tồn tại. Dựa vào `questionType` và `options` để dựng form, đồng thời dùng `expiresAtUtc` và `status` để cập nhật nút gửi.

### 3. `POST /polls/{code}/vote`

Dùng cookie voter và gửi một lựa chọn cho `singleChoice`, `yesNo` hoặc `rating`.

```json
{ "optionNumber": 1 }
```

`200 OK` xác nhận vote được ghi. `400` gồm `invalid_option`, `invalid_voter` và lỗi binding. `403` áp dụng guard. `404` là `poll_not_found`. `409` là `duplicate_vote`, `poll_closed` hoặc `question_type_mismatch`.

```json
{ "accepted": true, "votedAtUtc": "2030-06-01T08:00:24.123Z" }
```

### 4. `GET /polls/{code}/results`

Request body rỗng và không cần cookie. `200 OK` trả snapshot công khai. `404` là `poll_not_found`. Ví dụ đầy đủ cho `rating` khi các mức 1, 3 và 5 có một phiếu mỗi mức.

```json
{
  "code":"5XT3V0F4","status":"open","expiresAtUtc":null,"closedAtUtc":null,
  "closeReason":null,"revision":3,"totalVotes":3,"questionType":"rating","averageRating":3,
  "options":[
    {"optionNumber":1,"label":"1","votes":1,"percentage":33.33},
    {"optionNumber":2,"label":"2","votes":0,"percentage":0},
    {"optionNumber":3,"label":"3","votes":1,"percentage":33.33},
    {"optionNumber":4,"label":"4","votes":0,"percentage":0},
    {"optionNumber":5,"label":"5","votes":1,"percentage":33.33}
  ]
}
```

`percentage` tính trên tổng phiếu và được làm tròn đến hai chữ số thập phân. Khi chưa có phiếu, mọi tỷ lệ bằng 0. `averageRating` là trung bình có trọng số. Giá trị này là `null` khi chưa có rating cũng như với các loại khác. `openText` trả `totalVotes: 0`, `options: []` và `responseCount` kể cả khi bằng 0. `singleChoice`, `yesNo` và `rating` bỏ `responseCount`. Sau khi đóng, `status` là `closed`, `closedAtUtc` là thời điểm hiệu lực và `closeReason` là `manual` hoặc `expired`. Ví dụ kết quả công khai khi một poll `openText` đã hết hạn.

```json
{
  "code":"3P7V8RQ2","status":"closed","expiresAtUtc":"2030-06-01T09:30:00Z",
  "closedAtUtc":"2030-06-01T09:30:00Z","closeReason":"expired","revision":2,
  "totalVotes":0,"questionType":"openText","averageRating":null,"options":[],"responseCount":1
}
```

### 5. `PUT /polls/{code}/closure`

Gửi cookie creator với body rỗng. `204 No Content` là thành công, gồm cả lần gọi lại hợp lệ hoặc khi poll đã hết hạn. `401 creator_credential_required` báo thiếu cookie. `403 invalid_creator_credential` báo cookie không khớp poll, và guard cũng có thể trả `403`. `404` là `poll_not_found`. Sau `204`, dùng REST hoặc `ResultsUpdated` để lấy trạng thái cuối.

### 6. `POST /polls/{code}/responses`

Dùng cookie voter và gửi `answer` cho `openText`. Sau trim, độ dài hợp lệ là 1–1000 đơn vị ký tự UTF-16, giống `answer.trim().length` trong JavaScript.

```json
{ "answer": "Add a dark mode." }
```

`204 No Content` báo phản hồi được ghi. `400` gồm `invalid_answer`, `invalid_voter` hoặc lỗi binding. `403` áp dụng guard. `404` là `poll_not_found`. `409` là `duplicate_response`, `poll_closed` hoặc `question_type_mismatch`.

### 7. `GET /polls/{code}/responses?limit=20&after=25`

Request body rỗng. Dùng cookie creator. Với trang đầu, bỏ `after`. `limit` mặc định 20, từ 1 đến 100. Gửi `nextCursor` của trang trước làm `after` và dừng phân trang khi giá trị là `null`. `200 OK` trả các mục theo ID tăng dần.

```json
{
  "items": [{ "id": 26, "answer": "Add a dark mode.", "submittedAtUtc": "2030-06-01T08:15:00Z" }],
  "nextCursor": null
}
```

`400 invalid_pagination` báo query không hợp lệ. `401 creator_credential_required`, `403 invalid_creator_credential` hoặc `https_required`, `404 poll_not_found` và `409 question_type_mismatch` áp dụng theo quyền, poll và loại câu hỏi. Đưa `answer` vào nội suy text mặc định của React hoặc Vue. Giữ nội dung ngoài HTML thô, log trình duyệt, theo dõi sự kiện và cache chia sẻ. Trang riêng tiếp tục đọc được sau khi poll đóng nếu cookie creator còn hợp lệ.

### 8. `GET /polls/{code}/analytics`

Request body rỗng và cần cookie creator. Bỏ cả hai tham số để lấy 24 giờ trước mốc UTC hiện tại của server. Chỉ gửi `from` thì `to` là thời điểm hiện tại của server. Chỉ gửi `to` thì `from` lùi 24 giờ. Các mốc ISO 8601 cần `Z` hoặc offset rõ ràng. Dùng `URLSearchParams` để mã hóa dấu `+` của offset. API chuẩn hóa UTC, giới hạn tối đa 7 ngày và lọc từ `from` bao gồm đến `to` loại trừ.

```http
GET /polls/7K3M9Q2B/analytics?from=2030-06-01T08:00:00Z&to=2030-06-01T08:04:00Z
```

`200 OK` trả dữ liệu sau cho ví dụ sáu phiếu. `400 invalid_time_range`, `401 creator_credential_required`, `403 invalid_creator_credential` hoặc `https_required`, `404 poll_not_found` và `409 question_type_mismatch` là các lỗi tương ứng. Analytics áp dụng cho poll có lựa chọn, gồm cả poll đã đóng.

```json
{
  "code":"7K3M9Q2B","questionType":"singleChoice","status":"closed",
  "fromUtc":"2030-06-01T08:00:00Z","toUtc":"2030-06-01T08:04:00Z","revision":7,"totalVotes":6,
  "votesOverTime":[
    {"minuteUtc":"2030-06-01T08:00:00Z","votes":2},
    {"minuteUtc":"2030-06-01T08:01:00Z","votes":3},
    {"minuteUtc":"2030-06-01T08:03:00Z","votes":1}
  ],
  "peakVotingMinute":{"minuteUtc":"2030-06-01T08:01:00Z","votes":3},
  "topOption":{"optionNumber":1,"label":"Friday","votes":3},
  "topOptionTrend":[
    {"minuteUtc":"2030-06-01T08:00:00Z","votes":1},
    {"minuteUtc":"2030-06-01T08:01:00Z","votes":2}
  ]
}
```

`totalVotes` và chuỗi thời gian chỉ gồm phiếu trong khoảng lọc. `status` và `revision` phản ánh snapshot hiện tại. `peakVotingMinute` chọn phút UTC sớm nhất khi hòa. `topOption` chọn `optionNumber` nhỏ nhất khi hòa. `topOptionTrend` theo dõi riêng lựa chọn dẫn đầu của toàn khoảng. Khi không có phiếu, tổng là 0, hai chuỗi là mảng rỗng và hai mục tổng hợp là `null`.

## SignalR, revision và expiry

1. Dùng `@microsoft/signalr` với URL tương đối `/hubs/polls`. Chọn transport `WebSockets` khi cần xác nhận WSS. Đăng ký `ResultsUpdated` trước khi kết nối. Gọi `JoinPoll(code)` sau `start()` rồi đọc `GET /polls/{code}/results`.
2. Chỉ áp dụng event của poll đang mở trên màn hình. Bỏ revision nhỏ hơn snapshot hiện tại. Với cùng revision, giữ `closed` khi bản `open` đến muộn. REST có thể trả `closed` và `expired` ở revision cũ khi worker chưa ghi nhận hết hạn.
3. Bật `withAutomaticReconnect()`. Với kết nối mới sau reconnect, gọi lại `JoinPoll` rồi đồng bộ REST. Khi rời trang hoặc đổi mã, gọi `LeavePoll` cho nhóm cũ và gỡ handler. React có thể đặt trình tự này trong `useEffect` và cleanup, Vue dùng `onMounted` và `onUnmounted` hoặc watcher theo `code`. [Ví dụ client SignalR](signalr-integration.md)

Người tạo đặt hạn bằng timestamp của thời điểm đã chọn, ví dụ dùng `Date.toISOString()` sau khi UI đã xác định timezone. Countdown chỉ hướng dẫn hiển thị. Khi về 0, đọc lại REST. Nếu nhận `409 poll_closed` hoặc thấy `status: "closed"`, khóa nút gửi, lấy số liệu cuối và hiện banner với lý do đóng. Không cần chờ worker để server bắt đầu từ chối phiếu ở đúng mốc `expiresAtUtc`. [Vòng đời và sai lệch đồng hồ](poll-expiry.md)

## UI theo loại và dashboard

| Loại | Input | Kết quả |
|---|---|---|
| `singleChoice` | Một radio hoặc một nút cho mỗi lựa chọn | Biểu đồ số phiếu và tỷ lệ |
| `yesNo` | Hai nút Yes/No | So sánh hai phương án |
| `rating` | Năm mức chọn 1–5 | Phân bố năm mức sao và `averageRating` |
| `openText` | Textarea và bộ đếm sau trim | Bộ đếm `responseCount` công khai. Nội dung và phân trang dành riêng cho creator. |

Dashboard creator dùng đầu mút REST riêng để hiển thị tổng phiếu, đường `votesOverTime`, thẻ phút cao điểm, lựa chọn dẫn đầu và đường `topOptionTrend`. Điền phút trống bằng 0 trong khoảng lọc và hiển thị nhãn giờ theo timezone người dùng. Xử lý độc lập trạng thái loading, khoảng rỗng, lỗi mạng và `401`/`403`. Giữ bộ lọc đã chọn khi `ResultsUpdated` kích hoạt refresh. Có thể debounce khoảng 400 ms, rồi hủy request cũ hoặc bỏ response nếu người dùng đã đổi bộ lọc. Event công khai cung cấp tín hiệu refresh. Dữ liệu dashboard được tải qua REST có cookie creator. [Công thức và ví dụ frontend](analytics-dashboard.md)

## Proxy HTTPS cho React và Vue

Ví dụ chung cho React hoặc Vue dùng Vite. Thêm `server` vào cấu hình hiện tại và giữ plugin React hoặc Vue của dự án. Chỉ phục vụ dev trên loopback. Thiết lập các biến đường dẫn tới chứng chỉ PEM đã được phê duyệt và private key của Vite trên máy cục bộ. Nếu Node chưa tin cậy upstream Kestrel, trỏ `NODE_EXTRA_CA_CERTS` tới PEM tin cậy phù hợp trước khi khởi động Vite. Giữ xác minh TLS cho upstream và dùng chứng chỉ có tên `localhost`. [Cấu hình HTTPS và proxy của Vite](https://vite.dev/config/server-options) · [Node.js và chứng chỉ tin cậy bổ sung](https://nodejs.org/api/cli.html#node_extra_ca_certsfile)

```javascript
import { readFileSync } from "node:fs";
import { defineConfig } from "vite";

const target = "https://localhost:7234";

export default defineConfig({
  server: {
    host: "localhost",
    port: 5173,
    strictPort: true,
    https: {
      key: readFileSync(process.env.FRONTEND_HTTPS_KEY_FILE),
      cert: readFileSync(process.env.FRONTEND_HTTPS_CERT_FILE),
    },
    proxy: {
      "^/polls(?:/|$)": { target, changeOrigin: false, secure: true },
      "^/hubs/polls(?:/|$)": {
        target, changeOrigin: false, secure: true, ws: true, rewriteWsOrigin: false,
      },
    },
  },
});
```

Mở SPA tại `https://localhost:5173`. Proxy giữ `Host: localhost:5173` và `Origin` gốc mà browser gửi, đồng thời gọi upstream cũng bằng HTTPS. Backend kiểm tra scheme, host và port theo origin mà browser đang dùng. Đường dẫn hub phục vụ cả negotiate và WebSocket upgrade. Giữ certificate private key ngoài repo và cấu hình môi trường ngoài mã nguồn.

Ở môi trường triển khai, phục vụ SPA, REST và hub cùng public origin. Proxy biên xác thực `Host`, giữ public `Host` đã kiểm tra, chuyển `Origin` nguyên vẹn và hỗ trợ WebSocket upgrade. Khi TLS kết thúc ở proxy và upstream dùng HTTP, khai báo địa chỉ last-hop tin cậy qua `ReverseProxy__KnownProxies__0` và để proxy chuyển `X-Forwarded-Proto: https` chính xác. API dựa vào public `Host` và scheme được chuyển tiếp, vì vậy proxy cần giữ public `Host`. Xem cấu hình và quyết định triển khai dành cho DevOps. [Production readiness](production-readiness.md) · [Forwarded headers trong ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0)

## OpenAPI và chẩn đoán tích hợp

Mở `/openapi/v1.json` trực tiếp trên API Development hoặc dùng bản export từ Kestrel để xem schema REST. Bản export gồm tám operation `/polls` và năm operation tương thích `/api/polls`. Địa chỉ `servers[0].url` dùng profile HTTPS mặc định. Dùng tài liệu này để xác định cookie, thứ tự mở poll trước khi ghi, validation tùy loại, lỗi theo origin và cách dùng SignalR. [OpenAPI 3.1.1](openapi.json) · [Hợp đồng API](api-contract.md)

| Vấn đề | Cách kiểm tra |
|---|---|
| `403 invalid_origin` khi vote hoặc connect hub | Kiểm tra URL trang đang mở là HTTPS và proxy giữ nguyên public Host, Origin và port. Tránh chuyển trực tiếp từ Vite sang API khác origin trong browser. |
| `400 invalid_voter` | Gọi GET chi tiết từ cùng browser và đúng origin trước khi gửi, kiểm tra cookie thuộc host hiện tại và còn được phiên lưu. |
| `401` hoặc `403` ở route creator | Dùng đúng profile đã tạo poll, đúng canonical code và cùng HTTPS origin. Cookie creator thuộc từng poll và có hạn. |
| GET trả HTML hoặc WSS không upgrade | Kiểm tra rule proxy cho `/polls`, `/hubs/polls` và phần negotiate. Kiểm tra `ws: true`, chứng chỉ upstream được tin cậy và trạng thái Network. Với WebSocket HTTP/1.1, upgrade đúng trả `101`. |
| `409 poll_closed` khi countdown chưa hết | Đọc lại REST và ưu tiên trạng thái server. Hiện banner theo `closeReason`. |
| `400 invalid_time_range` khi nhập giờ địa phương | Chuyển mốc sang ISO UTC hoặc dùng offset có mã hóa. Kiểm tra `from < to` và giới hạn bảy ngày. |
| Biểu đồ không thấy cập nhật sau reconnect | Kiểm tra đã gọi lại `JoinPoll`, đọc REST và áp dụng revision theo từng poll và bộ lọc. |
