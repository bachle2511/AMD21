# Tích hợp kết quả trực tiếp qua SignalR

## Hub và sự kiện

Kết nối HTTPS tới `/hubs/polls`. Client WebSocket dùng `wss` khi nâng cấp kết nối. Dữ liệu kết quả là công khai. Hub chỉ quản lý nhóm theo từng mã poll, còn thao tác tạo, vote và close đi qua REST.

| Thành phần | Hành vi |
|---|---|
| `JoinPoll(code)` | Chuẩn hóa mã Crockford Base32 sang chữ hoa, kiểm tra poll tồn tại rồi đăng ký kết nối hiện tại vào nhóm của poll. |
| `LeavePoll(code)` | Kiểm tra định dạng, chuẩn hóa mã và rời nhóm của poll đó. Có thể gọi lặp lại. |
| `ResultsUpdated(snapshot)` | Gửi tới nhóm của poll sau khi phiếu, câu trả lời mở, đóng thủ công hoặc ghi nhận hết hạn được commit. Payload dùng cùng `PollResultsResponse` với `GET /polls/{code}/results`. |

Mã sai định dạng trả lỗi hub `invalid_poll_code`. Join một mã hợp lệ nhưng chưa có poll trả `poll_not_found`. Snapshot bổ sung `questionType` và `averageRating` bên cạnh các trường trạng thái, revision và kết quả trước đây. Open-text dùng `responseCount`, `totalVotes: 0` và `options: []`. Nội dung câu trả lời chỉ có qua endpoint REST dành cho creator. [Ví dụ JSON công khai](question-types.md#ví-dụ-json)

## Trình tự bỏ phiếu và phát thông báo

```mermaid
sequenceDiagram
    participant Voter as Client bỏ phiếu
    participant API as REST API
    participant DB as SQL Server
    participant Notify as PollResultsNotifier
    participant Group as Nhóm SignalR của poll
    Note over Group: Các client đã gọi JoinPoll
    Voter->>API: POST /polls/{code}/vote
    API->>DB: Mở transaction và khóa bản ghi poll
    alt Phiếu hợp lệ
        API->>DB: Lưu phiếu, tăng Revision, đọc snapshot
        API->>DB: Commit
        DB-->>API: Thành công, khóa được giải phóng
        API->>Notify: PublishAsync(snapshot)
        Notify-->>Group: ResultsUpdated(snapshot)
        API-->>Voter: 200 OK
    else Request bị từ chối hoặc transaction lỗi
        API->>DB: Kết thúc transaction, rollback khi cần
        API-->>Voter: Lỗi REST tương ứng
    end
```

Thao tác đóng thủ công lần đầu tuân theo trình tự tương tự và trả `204`. Lần đóng lặp giữ revision. Khi worker ghi nhận hết hạn, nó phát `closed` và `closeReason: "expired"` cùng kết quả cuối sau commit, dù không có phiếu mới. Gửi SignalR là best-effort, với thời gian chờ tối đa 2 giây. Lỗi sau commit được log kèm mã poll, revision và loại lỗi. REST cung cấp snapshot hiện tại nếu client bỏ lỡ sự kiện. [Vòng đời hết hạn và đồng hồ đếm ngược](poll-expiry.md)

## Ví dụ JavaScript cho React hoặc Vue

Thêm package `@microsoft/signalr` vào frontend. Gọi `watchPoll` khi vào trang kết quả, truyền mã poll đã nhận từ API và hàm cập nhật state hoặc dữ liệu biểu đồ. Gọi hàm dọn dẹp trả về khi rời trang. [SignalR JavaScript client](https://learn.microsoft.com/en-us/aspnet/core/signalr/javascript-client?view=aspnetcore-10.0)

```javascript
import {
  HubConnectionBuilder,
  HubConnectionState,
  HttpTransportType,
} from "@microsoft/signalr";

export async function watchPoll(pollCode, render, reportError) {
  const code = pollCode.toUpperCase();
  const connection = new HubConnectionBuilder()
    .withUrl("/hubs/polls", { transport: HttpTransportType.WebSockets })
    .withAutomaticReconnect()
    .build();

  let latest = null;
  let stopped = false;

  function apply(snapshot) {
    if (stopped || snapshot.code !== code) return;
    if (latest && snapshot.revision < latest.revision) return;
    if (latest && snapshot.revision === latest.revision &&
        (snapshot.status === latest.status || latest.status === "closed")) return;

    latest = snapshot;
    render(snapshot);
  }

  async function joinAndRead() {
    if (stopped) return;
    await connection.invoke("JoinPoll", code);
    const response = await fetch(`/polls/${encodeURIComponent(code)}/results`, {
      credentials: "same-origin",
      cache: "no-store",
    });
    if (!response.ok) throw new Error(`Results HTTP ${response.status}`);
    apply(await response.json());
  }

  connection.on("ResultsUpdated", apply);
  connection.onreconnected(() => joinAndRead().catch(reportError));
  connection.onclose(error => { if (!stopped) reportError(error); });

  try {
    await connection.start();
    await joinAndRead();
  } catch (error) {
    stopped = true;
    await connection.stop();
    throw error;
  }

  return async () => {
    stopped = true;
    try {
      if (connection.state === HubConnectionState.Connected) {
        await connection.invoke("LeavePoll", code);
      }
    } finally {
      connection.off("ResultsUpdated", apply);
      await connection.stop();
    }
  };
}
```

Dùng `snapshot.questionType` để chọn cách hiển thị. Biểu đồ cho poll có lựa chọn đọc `options`, rating đọc thêm `averageRating`, open-text cập nhật `responseCount`. Đăng ký handler trước khi join để nhận sự kiện trong lúc chờ REST. Bỏ snapshot có revision nhỏ hơn và giữ trạng thái đóng nếu snapshot `open` cùng revision đến muộn. Khi reconnect, join lại rồi đọc REST. Creator có thể tải thêm câu trả lời từ endpoint riêng. Khi `start()` lỗi hoặc hết lượt thử reconnect, UI hiển thị lỗi và cho người dùng thử lại.

## Làm mới dashboard của creator

`ResultsUpdated` tiếp tục mang snapshot kết quả công khai. Trên dashboard đã mở thành công bằng cookie creator, dùng sự kiện của đúng mã poll để lên lịch đọc lại `GET /polls/{code}/analytics` với khoảng thời gian đang chọn. Giữ cookie ở REST qua `credentials: "same-origin"`. Ví dụ dùng debounce 300 ms để gom nhiều phiếu gần nhau thành một lần refresh. Khi đổi bộ lọc, hủy request cũ hoặc kiểm tra bộ lọc đã gửi trước khi áp dụng response. Khi reconnect, join lại nhóm rồi đọc analytics để lấy snapshot hiện tại. Nếu REST trả `401` hoặc `403`, dừng tự làm mới và hiển thị trạng thái quyền truy cập. [Tích hợp Analytics Dashboard](analytics-dashboard.md)

## HTTPS, origin và giới hạn triển khai

- Phục vụ SPA, REST và hub cùng HTTPS origin. Proxy dev của React hoặc Vue cần chuyển cả HTTP negotiate và WebSocket upgrade. Hub kiểm tra origin cho cả kết nối và negotiate. Phase 3 không bật CORS cross-origin. Nếu sau này tách origin, cần quyết định allowlist CORS, cấu hình WebSocket origin và cookie cùng nhau. [SignalR security](https://learn.microsoft.com/en-us/aspnet/core/signalr/security?view=aspnetcore-10.0)
- Cookie voter và creator vẫn dành cho REST. Kết nối xem kết quả công khai không cần truyền token, cookie creator hoặc hash. Giữ nguyên kiểm tra origin trên POST và PUT.
- Nhóm mặc định nằm trong bộ nhớ tiến trình. Một API instance có thể phục vụ nhiều client, nhưng nhiều instance cần cơ chế chuyển tiếp sự kiện như Redis backplane hoặc Azure SignalR Service và có thể cần session affinity tùy cách client kết nối. Chia sẻ key ring Data Protection khi triển khai nhiều instance để bảo toàn cookie voter. [SignalR scale-out](https://learn.microsoft.com/en-us/aspnet/core/signalr/scale?view=aspnetcore-10.0)

## Kiểm thử

Chạy `dotnet build PollSurveyBuilder.slnx` và `dotnet test --solution PollSurveyBuilder.slnx --no-build`. Integration tests dùng `WebApplicationFactory` cùng SignalR client .NET và SQL Server LocalDB cô lập. Khi kiểm tra WebSocket thật, khởi động API bằng profile `https`, dùng client chỉ cho phép `WebSockets` và quan sát HTTP `101 Switching Protocols` khi upgrade. Dùng hai client cùng poll và client thứ ba ở poll khác, sau đó vote và close qua REST. Chỉ dùng REST hoặc SQL để đối chiếu payload sau khi đã nhận sự kiện. Kiểm tra poll khác và vote trùng trong một khoảng quan sát riêng.
