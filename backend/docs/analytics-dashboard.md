# Dashboard analytics dành cho creator

Topic 02 của Assignment Brief yêu cầu dashboard gồm biểu đồ số phiếu theo thời gian, phút bỏ phiếu cao điểm và xu hướng của phương án dẫn đầu. Backend cung cấp các số liệu đó qua `GET /polls/{code}/analytics`. Tài liệu này mô tả hợp đồng để nhóm React hoặc Vue triển khai giao diện cho creator.

## Endpoint và quyền truy cập

- Gọi qua HTTPS với cookie `poll-creator` được cấp khi tạo poll. Trình duyệt gửi cookie cùng origin. Dùng mã viết hoa từ response tạo poll vì đường dẫn của cookie phân biệt chữ hoa và chữ thường.
- Backend chuẩn hóa mã, kiểm tra poll tồn tại và đối chiếu thông tin xác thực với `OwnerHash` bằng cơ chế có sẵn trước khi tổng hợp dữ liệu. Kết quả dùng `Cache-Control: no-store`. Body chỉ chứa dữ liệu tổng hợp và thông tin poll cần cho dashboard. Cookie, token, hash và các phiếu riêng lẻ không xuất hiện trong payload.
- Hỗ trợ `singleChoice`, `yesNo` và `rating` khi poll đang mở, đã đóng thủ công hoặc hết hạn. Poll `openText` lưu câu trả lời ngoài `Votes`, vì vậy endpoint analytics trả `409` với credential creator hợp lệ.

| HTTP | Ý nghĩa |
|---|---|
| `200 OK` | Trả analytics của poll trong khoảng đã chọn. |
| `400 Bad Request` | `invalid_time_range` khi tham số thời gian trống, lặp, sai định dạng, bằng nhau, đảo ngược hoặc dài hơn 7 ngày. |
| `401 Unauthorized` | `creator_credential_required` khi thiếu cookie creator. |
| `403 Forbidden` | `invalid_creator_credential` khi credential sai hoặc không thuộc poll. `https_required` nếu request HTTP đến endpoint. |
| `404 Not Found` | `poll_not_found` khi mã không hợp lệ hoặc poll không tồn tại. |
| `409 Conflict` | `question_type_mismatch` khi poll là `openText`. |

Lỗi sử dụng `ProblemDetails`. Giữ dashboard ở trạng thái không có dữ liệu khi quyền truy cập chưa được API xác nhận. Cookie creator có thời hạn 30 ngày và gắn với đường dẫn poll. Nếu cookie hết hạn hoặc không còn trong trình duyệt, người dùng cần quay lại trình duyệt vẫn giữ cookie hợp lệ để mở dashboard.

## Khoảng thời gian UTC

`from` và `to` nhận ISO 8601 có `Z` hoặc offset rõ ràng dạng `±HH:mm`. Server chuẩn hóa sang UTC và dùng khoảng nửa mở `[from, to)`. Phiếu đúng `from` được tính. Phiếu đúng `to` thuộc khoảng tiếp theo. Dùng `URLSearchParams` để encode dấu `+` trong offset.

| Tham số gửi | Mốc dưới `fromUtc` | Mốc trên `toUtc` |
|---|---|---|
| Bỏ cả hai | Thời điểm UTC của server trừ 24 giờ | Thời điểm UTC của server khi xử lý request |
| Chỉ gửi `from` | Giá trị `from` sau chuẩn hóa | Thời điểm UTC của server khi xử lý request |
| Chỉ gửi `to` | Giá trị `to` sau chuẩn hóa trừ 24 giờ | Giá trị `to` sau chuẩn hóa |
| Gửi cả hai | Giá trị `from` sau chuẩn hóa | Giá trị `to` sau chuẩn hóa |

Server dùng `TimeProvider` để lấy `now`. Khoảng kết quả phải có `fromUtc < toUtc` và dài tối đa đúng 7 ngày. API trả lại hai mốc UTC đã giải quyết. Với poll cũ đã đóng, chọn khoảng lịch sử phù hợp hoặc chỉ định `to` theo ngày cần xem. Khoảng mặc định vẫn dựa trên thời điểm request hiện tại.

Phiếu lưu ở độ chính xác mili giây của `datetime2(3)`. Khi người dùng gửi thời gian có phần nhỏ hơn mili giây, truy vấn SQL làm tròn **lên cả hai mốc** để giữ đúng phép so sánh với các thời điểm có thể lưu trong bảng. Ví dụ `09:10:00.0001Z` ở mốc dưới loại phiếu tại `09:10:00.000Z`. Cùng mốc ở đầu trên vẫn bao gồm phiếu tại `09:10:00.000Z`. JSON giữ các mốc UTC chính xác mà client yêu cầu. Mốc trên tối đa mà bộ lọc chấp nhận là `9999-12-31T23:59:59.999Z`.

## Công thức và dữ liệu thưa

| Trường | Cách tính |
|---|---|
| `totalVotes` | Tổng số phiếu trong khoảng lọc của poll. |
| `votesOverTime` | Với mỗi phút UTC có phiếu, cộng số phiếu của tất cả phương án. Kết quả xếp tăng dần theo `minuteUtc`. |
| `peakVotingMinute` | Điểm có số phiếu cao nhất trong `votesOverTime`. Khi hòa, lấy phút UTC sớm nhất. |
| `topOption` | Phương án có số phiếu cao nhất trên toàn khoảng. Khi hòa, lấy `optionNumber` nhỏ nhất. |
| `topOptionTrend` | Số phiếu theo phút UTC của chính phương án được chọn trong `topOption`, xếp tăng dần theo thời gian. Tổng các điểm bằng `topOption.votes`. |
| `revision` và `status` | Revision của poll và trạng thái hiệu lực ở thời điểm server đọc. Chúng có thể thay đổi sau khi đóng poll dù số phiếu trong khoảng giữ nguyên. |

Biểu đồ xu hướng theo dõi **một phương án dẫn đầu trong toàn khoảng**. Nếu phương án khác đứng đầu một phút riêng lẻ, điểm của phút đó vẫn lấy số phiếu của phương án trong `topOption`. Khi không có phiếu, `totalVotes` bằng `0`, hai chuỗi bằng `[]`, và `peakVotingMinute` cùng `topOption` bằng `null`.

Mỗi nhãn `minuteUtc` là đầu phút theo lịch UTC. Nếu `from` nằm giữa phút, nhãn đầu tiên có thể đứng trước `from`, nhưng số đếm vẫn chỉ gồm phiếu từ `from`. Tương tự, chỉ các phiếu trước `to` được tính trong phút cuối. Chuyển nhãn sang giờ địa phương khi hiển thị. Giữ tọa độ biểu đồ theo UTC để thứ tự nhất quán khi đổi múi giờ hoặc qua giờ mùa hè.

## Ví dụ request và payload

Ví dụ minh họa khoảng 5 phút. Client gửi cookie qua HTTPS và nhận `200 OK` cùng JSON `camelCase`.

```http
GET /polls/7K3M9Q2B/analytics?from=2026-12-08T09:10:00Z&to=2026-12-08T09:15:00Z
Accept: application/json
```

```json
{
  "code": "7K3M9Q2B",
  "questionType": "singleChoice",
  "status": "closed",
  "fromUtc": "2026-12-08T09:10:00Z",
  "toUtc": "2026-12-08T09:15:00Z",
  "revision": 8,
  "totalVotes": 7,
  "votesOverTime": [
    { "minuteUtc": "2026-12-08T09:10:00Z", "votes": 3 },
    { "minuteUtc": "2026-12-08T09:12:00Z", "votes": 3 },
    { "minuteUtc": "2026-12-08T09:13:00Z", "votes": 1 }
  ],
  "peakVotingMinute": { "minuteUtc": "2026-12-08T09:10:00Z", "votes": 3 },
  "topOption": { "optionNumber": 1, "label": "Friday", "votes": 4 },
  "topOptionTrend": [
    { "minuteUtc": "2026-12-08T09:10:00Z", "votes": 2 },
    { "minuteUtc": "2026-12-08T09:12:00Z", "votes": 1 },
    { "minuteUtc": "2026-12-08T09:13:00Z", "votes": 1 }
  ]
}
```

## Truy vấn SQL Server và tính nhất quán

```mermaid
sequenceDiagram
    participant Creator as Trình duyệt creator
    participant API as PollsController
    participant Service as PollAnalyticsService
    participant DB as SQL Server

    Creator->>API: GET /polls/{code}/analytics với cookie creator
    API->>API: Kiểm tra HTTPS và chuẩn hóa khoảng thời gian UTC
    API->>Service: GetAnalyticsAsync
    Service->>DB: Đọc ID, loại câu hỏi và OwnerHash theo mã
    DB-->>Service: Thông tin tối thiểu theo poll
    Service->>Service: Đối chiếu credential rồi kiểm tra loại câu hỏi
    alt Đủ quyền và loại có phiếu
        Service->>DB: Bắt đầu transaction và lấy HOLDLOCK trên PK_Polls
        DB-->>Service: Revision, ClosedAtUtc và ExpiresAtUtc
        Service->>DB: COUNT_BIG theo phút UTC và option, lấy nhãn
        DB-->>Service: Chỉ trả các nhóm có phiếu
        Service->>DB: Commit và giải phóng khóa
        Service->>Service: Tạo chuỗi điểm, peak và top option
        Service-->>API: PollAnalyticsResponse
        API-->>Creator: 200 OK và Cache-Control no-store
    else Không tìm thấy poll, thiếu quyền hoặc loại không tương thích
        Service-->>API: Kết quả lỗi
        API-->>Creator: ProblemDetails
    end
```

EF Core lọc `Votes` bằng `PollId` và khoảng giá trị trực tiếp trên `VotedAtUtc`, nhóm theo `DATEDIFF(minute, anchorUtc, VotedAtUtc)` và `OptionNumber`, rồi `COUNT_BIG`. `anchorUtc` là đầu phút chứa `fromUtc` để `DATEDIFF` chỉ làm việc trên phạm vi tối đa 7 ngày. Truy vấn join nhóm đã đếm với `PollOptions` theo poll và option để lấy nhãn. Mọi lần gọi đọc cùng một truy vấn tổng hợp cho tất cả phương án. Ứng dụng nhận các nhóm thay vì đọc từng phiếu vào bộ nhớ.

Chỉ mục hỗ trợ truy vấn này là `IX_Votes_PollId_VotedAtUtc` với khóa `(PollId, VotedAtUtc)` và `INCLUDE (OptionNumber)`. Biểu thức `DATEDIFF` nằm ở phần nhóm. Điều kiện lọc giữ nguyên cột `VotedAtUtc` nên SQL Server có thể seek theo poll và khoảng giờ. Bộ tối ưu vẫn có thể chọn kế hoạch khác theo số dòng và thống kê. Khóa chính `(PollId, OptionNumber)` của `PollOptions` hỗ trợ lấy nhãn. Phần này tái sử dụng schema và hai bảng hiện có. [Thiết kế dữ liệu và kiểm chứng chỉ mục](database-design.md)

Service xác thực creator trước transaction. Trong transaction, khóa đọc `HOLDLOCK` trên cùng khóa chính poll mà vote, close và worker expiry dùng với `XLOCK` giữ revision và kết quả tổng hợp nhất quán. DB trả số đếm trước khi giải phóng khóa. Ứng dụng tính peak và xu hướng trên nhóm đã đọc sau commit. Ghi vào cùng poll có thể phải chờ truy vấn analytics đang chạy. Lọc trước khi nhóm, giới hạn 7 ngày và gom các lần refresh giúp giảm thời gian chờ. Không có dữ liệu analytics phát qua nhóm SignalR công khai. [Hợp đồng và lượt nhận sự kiện công khai](signalr-integration.md)

## Tích hợp React hoặc Vue

1. Đặt dashboard trong luồng của creator và gửi request cùng HTTPS origin. Dùng `code` chuẩn từ API. Hiển thị trạng thái đang tải và lỗi từ `ProblemDetails`. Khi nhận `401` hoặc `403`, xóa dữ liệu analytics đang hiển thị và báo rằng trình duyệt cần quyền creator. Với `404`, hiển thị poll không tồn tại. Với `409`, giải thích poll câu hỏi mở có trang phản hồi riêng. Với `400`, đánh dấu bộ lọc và cho sửa khoảng thời gian.
2. Hiển thị thẻ `totalVotes`, biểu đồ đường `votesOverTime`, thẻ `peakVotingMinute`, nhãn và tổng phiếu của `topOption`, rồi biểu đồ đường `topOptionTrend`. Khi `totalVotes === 0`, hiển thị trạng thái trống và để người dùng đổi bộ lọc. Khi đã có phiếu, có thể điền các phút thiếu bằng zero để hai biểu đồ có cùng trục thời gian.
3. Dùng trình chọn thời gian của người dùng theo giờ địa phương và chuyển sang UTC bằng `toISOString()` khi gọi API. Phản hồi luôn chứa `fromUtc` và `toUtc` thật đã áp dụng. Dùng `Intl.DateTimeFormat` để định dạng nhãn ở giờ địa phương, gồm ngày và giờ khi khoảng lọc kéo qua nhiều ngày.
4. Join nhóm poll theo [hướng dẫn SignalR](signalr-integration.md). Coi `ResultsUpdated` là tín hiệu để gọi lại endpoint có quyền creator. Gộp các sự kiện đến gần nhau trong khoảng 300 ms và bỏ request cũ nếu người dùng đổi bộ lọc. Reconnect cần join lại rồi tải analytics một lần. Refresh thủ công vẫn hoạt động khi client bỏ lỡ thông báo hoặc muốn xem khoảng mặc định mới.

### Gọi API và gộp các lượt refresh

Ví dụ dùng chung cho React hoặc Vue. Truyền `getFilters` trả về `{ from, to }` với các giá trị ISO hoặc chuỗi rỗng. `render` cập nhật state của component. Dùng `refresh()` khi mở dashboard hoặc đổi bộ lọc. Đăng ký `onResultsUpdated` trước khi join nhóm và bỏ đăng ký khi rời màn hình.

```javascript
export function createAnalyticsLoader(pollCode, getFilters, render) {
  const code = pollCode.toUpperCase();
  let timer = null;
  let current = null;
  let authorized = false;
  let refreshPending = false;

  function scheduleRefresh() {
    if (!authorized || !refreshPending || current !== null || timer !== null) return;
    timer = setTimeout(refresh, 300);
  }

  async function refresh() {
    clearTimeout(timer);
    timer = null;
    refreshPending = false;
    current?.abort();
    const request = new AbortController();
    current = request;

    const { from, to } = getFilters();
    const query = new URLSearchParams();
    if (from) query.set("from", from);
    if (to) query.set("to", to);

    render({ state: "loading" });
    try {
      const response = await fetch(`/polls/${encodeURIComponent(code)}/analytics?${query}`, {
        credentials: "same-origin",
        cache: "no-store",
        signal: request.signal,
      });
      if (request.signal.aborted) return;
      if (response.ok) authorized = true;
      if ([401, 403, 404, 409].includes(response.status)) authorized = false;
      const payload = await response.json();
      if (request.signal.aborted) return;
      render(response.ok
        ? { state: "ready", data: payload }
        : { state: "error", status: response.status, problem: payload });
    } catch (error) {
      if (!request.signal.aborted) render({ state: "error", error });
    } finally {
      if (current === request) {
        current = null;
        scheduleRefresh();
      }
    }
  }

  function onResultsUpdated(snapshot) {
    if (snapshot.code !== code) return;
    refreshPending = true;
    scheduleRefresh();
  }

  function dispose() {
    authorized = false;
    refreshPending = false;
    clearTimeout(timer);
    timer = null;
    current?.abort();
    current = null;
  }

  return { refresh, onResultsUpdated, dispose };
}
```

React có thể giữ loader theo từng `code` trong effect và hủy trong cleanup. Vue có thể gọi `dispose()` trong `onUnmounted`. Dùng `connection.on("ResultsUpdated", loader.onResultsUpdated)` và `connection.off("ResultsUpdated", loader.onResultsUpdated)` cùng hàm handler. Sau khi gọi `JoinPoll` lúc reconnect, gọi lại `loader.refresh()`.

### Điền phút thiếu cho biểu đồ đường

Ví dụ giữ đầu phút UTC làm khóa và trả mảng `{ x, y }` cho chart. `parseUtcMilliseconds` chuẩn hóa phần thập phân về mili giây của JavaScript. Với mốc trên, làm tròn lên nếu còn lẻ dưới mili giây để vẫn vẽ phút có giao với khoảng `[from, to)`.

```javascript
const minuteMs = 60_000;

function parseUtcMilliseconds(iso, ceiling = false) {
  const fraction = iso.match(/\.(\d+)Z$/)?.[1] ?? "";
  const millisecondIso = iso.replace(/\.(\d+)Z$/, (_, digits) =>
    `.${digits.slice(0, 3).padEnd(3, "0")}Z`);
  const timestamp = Date.parse(millisecondIso);
  return timestamp + (ceiling && /[1-9]/.test(fraction.slice(3)) ? 1 : 0);
}

export function fillChartMinutes(series, fromUtc, toUtc) {
  const firstMinute = Math.floor(parseUtcMilliseconds(fromUtc) / minuteMs) * minuteMs;
  const end = parseUtcMilliseconds(toUtc, true);
  const counts = new Map(series.map(point => [Date.parse(point.minuteUtc), point.votes]));
  const points = [];

  for (let instant = firstMinute; instant < end; instant += minuteMs) {
    points.push({ x: instant, y: counts.get(instant) ?? 0 });
  }

  return points;
}
```

Ví dụ `09:11Z` trong payload trên có thể hiển thị thành `0` ở cả hai biểu đồ. Việc điền dữ liệu ở UI không đổi giá trị `peakVotingMinute` và `topOption` từ server. Nếu cần hiển thị nhiều ngày trên màn hình nhỏ, thư viện chart có thể giảm số nhãn trục hoặc gộp điểm để trình bày.

## Kiểm thử và giới hạn

```powershell
dotnet build PollSurveyBuilder.slnx
dotnet test --solution PollSurveyBuilder.slnx --no-build
```

Unit tests kiểm tra tổng, thứ tự, quy tắc hòa và khoảng thời gian. Integration tests dùng SQL Server LocalDB riêng và gọi endpoint qua `WebApplicationFactory`. Để thử thủ công qua HTTPS, chọn `PollSurvey.Api` làm startup project, dùng profile `https` trong Visual Studio, cấu hình một database LocalDB kiểm chứng đã áp dụng migrations và chạy F5. Tạo poll bằng `POST /polls`, giữ cookie trong một session creator, mở poll từ session voter khác để nhận cookie rồi vote. Xem `/analytics` từ session creator, thử lại bằng session không có cookie và so sánh kết quả trước, sau khi creator đóng poll. Có thể bắt đầu từ các request trong [PollSurvey.Api.http](../PollSurvey.Api/PollSurvey.Api.http) và sử dụng trình duyệt hoặc `Invoke-RestMethod` với các `WebRequestSession` riêng để giữ cookie tự động.

Có thể chạy API với catalog mới từ **View → Terminal** trong Visual Studio. Dừng phiên F5 đang dùng cổng `7234` trước khi chạy luồng này. Các request trong file `.http` vẫn dùng cùng địa chỉ HTTPS.

```powershell
sqllocaldb start MSSQLLocalDB
dotnet tool restore
$catalog = "PollSurveyAnalyticsSmoke_$([guid]::NewGuid().ToString('N'))"
$connection = "Server=(localdb)\MSSQLLocalDB;Database=$catalog;Integrated Security=True;Encrypt=True;TrustServerCertificate=True"
dotnet ef database update --project PollSurvey.Api --connection $connection -- --environment Development
if ($LASTEXITCODE -eq 0) {
    dotnet run --project PollSurvey.Api --launch-profile https -- "--ConnectionStrings:PollSurvey=$connection"
}
```

Khi cần so sánh số liệu lịch sử hoặc execution plan, dùng dữ liệu có timestamp và số phiếu biết trước trong catalog cô lập. Ghi lại phiếu nào đi qua HTTP và phiếu nào được chèn trực tiếp để dựng fixture. So sánh API với truy vấn đếm trong cùng poll và khoảng `[from, to)`. Với kiểm thử SignalR thật, ghi nhận WSS và HTTP `101` riêng với các kiểm thử TestServer. Xem [hướng dẫn chạy local](../README.md) và [thiết kế dữ liệu](database-design.md).

Chi phí vẫn phụ thuộc số phiếu trong khoảng đã chọn vì SQL Server phải tổng hợp từ dữ liệu gốc. Khoảng 7 ngày có thể chạm 10.081 phút UTC nếu bắt đầu giữa một phút. Chọn khoảng ngắn hơn khi chỉ cần xem một buổi demo. Khi lưu lượng tăng, dùng số liệu thực tế để đánh giá thời gian khóa, độ trễ refresh và chi phí truy vấn trước khi cân nhắc tổng hợp trước hoặc chiến lược đọc theo snapshot của SQL Server.
