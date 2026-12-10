# Hợp đồng REST và SignalR

Ví dụ bên dưới sử dụng HTTPS của Visual Studio tại `https://localhost:7234`. JSON dùng `camelCase`. OpenAPI trong Development ở `/openapi/v1.json`. Có thể dùng [bản OpenAPI export](openapi.json) cùng [hướng dẫn bàn giao frontend](frontend-handover.md) để xem đủ trình tự cấp cookie, proxy cùng HTTPS origin, SignalR và các điều kiện theo loại câu hỏi.

## Tạo poll

`POST /polls` nhận JSON. API trim câu hỏi và nhãn. Câu hỏi dài 1–300 ký tự. `questionType` nhận `singleChoice`, `yesNo`, `rating` hoặc `openText`. Nếu bỏ trường này, mặc định là `singleChoice`. Single-choice có 2–6 lựa chọn, mỗi nhãn dài 1–100 ký tự và duy nhất sau khi trim và bỏ qua khác biệt hoa thường. Với ba loại còn lại, bỏ `options` hoặc dùng `null`. `expiresAtUtc` là thời hạn ISO 8601 tùy chọn có `Z` hoặc offset `±HH:mm`. API chuẩn hóa sang UTC, cắt tới mili giây và yêu cầu giá trị còn ở tương lai.

```http
POST /polls
Content-Type: application/json

{
  "question": "Which day works best for the demo?",
  "questionType": "singleChoice",
  "options": ["Friday", "Saturday"],
  "expiresAtUtc": "2030-06-01T16:30:00+07:00"
}
```

API trả `201 Created`, header `Location` trỏ đến `/polls/{code}`, và cookie `poll-creator` với `Secure`, `HttpOnly`, `SameSite=Lax`, scope `/polls/{code}` và hạn 30 ngày. Khi bỏ cookie hoặc chuyển trình duyệt, người dùng không còn giữ credential creator đó. `shareUrl` là đường dẫn dành cho frontend. Khi đặt `PublicUrls__FrontendBaseUrl` bằng URL gốc của frontend, `shareUrl` trở thành URL đầy đủ.

```json
{
  "code": "7K3M9Q2B",
  "shareUrl": "/poll/7K3M9Q2B",
  "question": "Which day works best for the demo?",
  "questionType": "singleChoice",
  "options": [
    { "optionNumber": 1, "label": "Friday" },
    { "optionNumber": 2, "label": "Saturday" }
  ],
  "status": "open",
  "expiresAtUtc": "2030-06-01T09:30:00Z",
  "closedAtUtc": null,
  "closeReason": null
}
```

Request sai dữ liệu hoặc sai kiểu câu hỏi nhận `400 Bad Request` với `ValidationProblemDetails`. Hạn bằng hoặc trước giờ UTC của server nhận lỗi `errors.expiresAtUtc`. Chuỗi sai định dạng hoặc thiếu offset cũng trả `400`. Dùng HTTPS để server có thể cấp cookie creator bảo mật. Nếu POST qua HTTP tới controller, server trả `403 Forbidden`.

## Đọc poll

`GET /polls/{code}` nhận mã viết hoa hoặc viết thường và trả `200 OK` cùng hình dạng JSON trên. Mã trong response luôn ở dạng chuẩn viết hoa. Mở poll hợp lệ qua HTTPS sẽ nhận cookie voter nếu chưa có cookie hợp lệ. Mã không đúng định dạng hoặc không tồn tại nhận `404 Not Found`.

```http
GET /polls/7k3m9q2b
Accept: application/json
```

## Phiên voter và origin

`__Host-poll-voter` là cookie phiên `Secure`, `HttpOnly`, `SameSite=Lax`, host-only, `Path=/`. Server sinh token ngẫu nhiên 32 byte và bảo vệ cookie bằng ASP.NET Core Data Protection. Server xác thực cookie trước khi ghi và lưu SHA-256 của token vào bảng `Votes` hoặc `OpenTextResponses` tương ứng. Chi tiết poll, kết quả công khai và trang riêng của creator trả `Cache-Control: no-store`.

Một cookie có tối đa một phiếu trên mỗi poll. Xóa cookie, mở profile riêng hoặc dùng thiết bị khác tạo phiên mới. Việc trình duyệt khôi phục phiên có thể giữ cookie. Phương thức này nhận diện phiên trình duyệt. Cookie creator được tạo riêng khi POST tạo poll và có thời hạn 30 ngày, theo đường dẫn poll. Các thao tác của creator gồm đóng poll, đọc câu trả lời mở và đọc analytics.

Frontend nên gọi API từ cùng HTTPS origin, qua reverse proxy ở môi trường phát triển nếu cần. Khi browser gửi `Origin`, API kiểm tra scheme, host và port trên mọi thao tác ghi. Origin khác, `null` hoặc sai định dạng trả `403 invalid_origin`. Ứng dụng chặn cả tín hiệu Fetch Metadata khác origin khi thiếu `Origin`. Dùng client native qua HTTPS khi kiểm thử thủ công. Giữ key ring Data Protection bền vững qua các lần khởi động và dùng chung giữa các instance của cùng deployment khi mở rộng hệ thống.

Các thao tác ghi kiểm tra HTTPS. Request HTTP có thể được redirect trước khi tới controller hoặc bị từ chối với `403 https_required`. Một JSON body sai kiểu hoặc sai định dạng có thể nhận `ValidationProblemDetails` với `errors`. `ProblemDetails.code` là mã nghiệp vụ khi có. Client xử lý `204` với body rỗng.

## Bỏ phiếu

Mở poll trước để nhận cookie phiên, rồi gửi một `optionNumber` thuộc poll đó. Yes/no dùng `1 = Yes`, `2 = No`. Rating dùng giá trị `1–5`. Open-text trả `409 question_type_mismatch` khi gọi `/vote`.

```http
POST /polls/7K3M9Q2B/vote
Content-Type: application/json

{"optionNumber":1}
```

```json
{"accepted":true,"votedAtUtc":"2026-12-08T09:30:00Z"}
```

| HTTP | Điều kiện |
|---|---|
| `200 OK` | Phiếu được commit và revision tăng một. |
| `400 Bad Request` | Số lựa chọn hoặc body không hợp lệ, lựa chọn không có trong poll, thiếu cookie voter hoặc xác thực cookie thất bại. |
| `403 Forbidden` | `invalid_origin` hoặc `https_required`. |
| `404 Not Found` | Không tìm thấy poll. |
| `409 Conflict` | Đã bỏ phiếu (`duplicate_vote`), poll đã đóng hoặc hết hạn (`poll_closed`), hoặc kiểu câu hỏi không tương thích (`question_type_mismatch`). |

Ví dụ `ProblemDetails` cho lần bỏ phiếu trùng.

```json
{"title":"This session has already voted.","status":409,"code":"duplicate_vote"}
```

## Đọc kết quả

`GET /polls/{code}/results` trả `200` hoặc `404`. Cookie không bắt buộc cho endpoint công khai này. Trường `votes` của một lựa chọn là số phiếu, còn `percentage` là phần trăm trên `totalVotes`, làm tròn đến hai chữ số thập phân. Khi tổng bằng 0, mọi tỷ lệ bằng 0. `closedAtUtc` biểu diễn thời điểm đóng có hiệu lực. `closeReason` là `manual`, `expired` hoặc `null` tùy trạng thái. Khi đến hạn, REST trả `closed` và `expired` ngay cả trong khoảng chờ worker. Worker tăng revision sau khi ghi nhận đóng và dùng cùng hình dạng JSON để phát `ResultsUpdated` qua `/hubs/polls`.

`questionType` và `averageRating` là hai trường bổ sung. `averageRating` là trung bình có trọng số, làm tròn hai chữ số thập phân. Giá trị là `null` khi chưa có rating hoặc poll thuộc loại khác. Riêng open-text có `responseCount`, `totalVotes: 0` và `options: []`. Các trường công khai này dùng chung cho REST và SignalR. [Ví dụ kết quả theo từng loại](question-types.md#ví-dụ-json)

```json
{
  "code":"7K3M9Q2B",
  "status":"open",
  "expiresAtUtc":null,
  "closedAtUtc":null,
  "closeReason":null,
  "revision":3,
  "questionType":"singleChoice",
  "averageRating":null,
  "totalVotes":3,
  "options":[
    {"optionNumber":1,"label":"Friday","votes":2,"percentage":66.67},
    {"optionNumber":2,"label":"Saturday","votes":1,"percentage":33.33}
  ]
}
```

## Đóng poll

`PUT /polls/{code}/closure` nhận cookie creator cùng poll, body rỗng. Dùng mã viết hoa từ response vì đường dẫn cookie phân biệt hoa thường. Thành công trả `204 No Content`. Gọi lặp bằng credential hợp lệ vẫn trả `204`, giữ timestamp, revision và lịch sử phiếu. Creator gọi với poll đã hết hạn cũng nhận `204`.

| HTTP | Điều kiện |
|---|---|
| `401 Unauthorized` | Thiếu cookie creator. |
| `403 Forbidden` | Cookie creator không hợp lệ hoặc không khớp với poll. Kiểm tra origin hoặc HTTPS cũng có thể từ chối thao tác ghi. |
| `404 Not Found` | Không tìm thấy poll. |

Một lần đóng thủ công trước hạn giữ lý do `manual` về sau. Gọi đóng sau hạn trả `204` cho creator hợp lệ và giữ lý do `expired`. Xem [vòng đời hết hạn](poll-expiry.md) và [hướng dẫn SignalR](signalr-integration.md) để tích hợp đồng hồ đếm ngược và đồng bộ kết quả.

## Gửi câu trả lời mở

`POST /polls/{code}/responses` dùng cookie voter và kiểm tra origin như `/vote`. Body ví dụ `{"answer":"Add a dark mode."}`. Server trim rồi kiểm tra độ dài từ 1 đến 1000 ký tự UTF-16. Mỗi phiên có một câu trả lời trên mỗi poll.

| HTTP | Điều kiện |
|---|---|
| `204` | Đã ghi phản hồi và tăng revision. |
| `400` | `invalid_answer`, `invalid_voter` hoặc body không hợp lệ. |
| `403` | `invalid_origin` hoặc `https_required`. |
| `404` | `poll_not_found`. |
| `409` | `duplicate_response`, `poll_closed` hoặc `question_type_mismatch`. |

## Đọc câu trả lời mở với quyền creator

`GET /polls/{code}/responses?limit=20&after=25` dùng cookie creator qua HTTPS. `limit` mặc định 20, từ 1 đến 100. Bỏ `after` để bắt đầu. Khi có trang tiếp theo, gửi `nextCursor` dương của trang hiện tại làm `after`. Nội dung vẫn có thể đọc sau khi poll đóng.

| HTTP | Điều kiện |
|---|---|
| `200` | Response có `items` theo ID tăng dần và `nextCursor` có thể là `null`. |
| `400` | `invalid_pagination`. |
| `401` | `creator_credential_required`. |
| `403` | `invalid_creator_credential` hoặc thiếu HTTPS. |
| `404` | `poll_not_found`. |
| `409` | `question_type_mismatch`. |

Cookie creator cần khớp poll. Mỗi mục chỉ có `id`, `answer`, `submittedAtUtc`. [Ví dụ trang phản hồi](question-types.md#opentext)

## Đọc analytics với quyền creator

`GET /polls/{code}/analytics` dùng HTTPS và cookie creator của đúng poll. Dùng mã chuẩn hóa từ response tạo poll vì `Path` của cookie phân biệt hoa thường. Response có `Cache-Control: no-store`. Endpoint hỗ trợ `singleChoice`, `yesNo` và `rating` khi đang mở hoặc đã đóng, kể cả sau khi hết hạn.

| Query | Khoảng hiệu lực |
|---|---|
| Bỏ cả `from` và `to` | `to` là giờ UTC server khi nhận request, `from` lùi 24 giờ. |
| Chỉ gửi `from` | `to` là giờ UTC server khi nhận request. |
| Chỉ gửi `to` | `from` lùi 24 giờ từ `to`. |
| Gửi cả hai | Dùng hai mốc đã gửi sau khi chuẩn hóa UTC. |

Khoảng truy vấn tính từ `from` trở đi và kết thúc trước `to` theo `[from, to)`. `from` phải nhỏ hơn `to` và khoảng tối đa là bảy ngày. Chuỗi ISO 8601 cần phần ngày, giờ và phút, có thể thêm giây và 1–7 chữ số phần lẻ của giây. Dùng `Z` hoặc offset `±HH:mm`. Client tạo query bằng `URLSearchParams` để mã hóa dấu `+` trong offset dương thành `%2B`. Mốc UTC phải nằm trong phạm vi SQL Server tới `9999-12-31T23:59:59.999Z`. Tham số rỗng hoặc lặp bị từ chối.

```http
GET /polls/7K3M9Q2B/analytics?from=2030-06-01T08:00:00Z&to=2030-06-01T08:04:00Z
Accept: application/json
```

| HTTP | Điều kiện |
|---|---|
| `200` | Trả analytics của poll và khoảng đã chọn. |
| `400` | `invalid_time_range`. |
| `401` | `creator_credential_required`. |
| `403` | `invalid_creator_credential` hoặc `https_required` nếu request HTTP tới controller. |
| `404` | `poll_not_found` cho mã sai định dạng hoặc không tồn tại. |
| `409` | `question_type_mismatch` cho poll `openText`. |

Ví dụ sau dùng sáu phiếu minh họa. Hai lựa chọn có cùng số phiếu nên lựa chọn số 1 dẫn đầu. `status` và `revision` thuộc snapshot hiện tại của poll, còn `totalVotes` và các biểu đồ theo khoảng được chọn.

```json
{
  "code": "7K3M9Q2B",
  "questionType": "singleChoice",
  "status": "closed",
  "fromUtc": "2030-06-01T08:00:00Z",
  "toUtc": "2030-06-01T08:04:00Z",
  "revision": 7,
  "totalVotes": 6,
  "votesOverTime": [
    {"minuteUtc":"2030-06-01T08:00:00Z","votes":2},
    {"minuteUtc":"2030-06-01T08:01:00Z","votes":3},
    {"minuteUtc":"2030-06-01T08:03:00Z","votes":1}
  ],
  "peakVotingMinute": {"minuteUtc":"2030-06-01T08:01:00Z","votes":3},
  "topOption": {"optionNumber":1,"label":"Friday","votes":3},
  "topOptionTrend": [
    {"minuteUtc":"2030-06-01T08:00:00Z","votes":1},
    {"minuteUtc":"2030-06-01T08:01:00Z","votes":2}
  ]
}
```

Khi khoảng đã chọn chưa có phiếu, `totalVotes` bằng 0, hai chuỗi là `[]` và `peakVotingMinute` cùng `topOption` là `null`. Khi có dữ liệu, chuỗi trả các phút có phiếu theo thứ tự tăng dần. Frontend điền các phút trống bằng 0 để vẽ trục đều. Nếu nhiều phút cùng đạt đỉnh, API chọn phút sớm nhất. `topOptionTrend` theo dõi lựa chọn được chọn làm `topOption` cho toàn khoảng, với ưu tiên `optionNumber` nhỏ hơn khi hòa. [Công thức và tích hợp dashboard](analytics-dashboard.md)
