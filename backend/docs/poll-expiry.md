# Tự đóng poll khi hết hạn

## Đặt hạn và vòng đời

`POST /polls` nhận `expiresAtUtc` tùy chọn dưới dạng ISO 8601 có múi giờ, chẳng hạn `2030-06-01T16:30:00+07:00`. Server trả `2030-06-01T09:30:00Z` trong JSON. API cắt phần nhỏ hơn mili giây để khớp với `datetime2(3)` và kiểm tra giá trị chuẩn hóa lớn hơn giờ UTC hiện tại. Bỏ trường hoặc gửi `null` để dùng poll không có hạn. [Ví dụ REST](api-contract.md#tạo-poll)

| Trạng thái | Trả về và lưu trữ |
|---|---|
| Chưa đóng, chưa tới hạn | `status: "open"`. Poll có thể nhận phiếu. |
| Creator đã đóng trước hạn | `status: "closed"`, `closeReason: "manual"`. `closedAtUtc` là timestamp quyết định đóng được lưu trong DB, giữ nguyên khi thời hạn đi qua. |
| Đến hạn, worker chưa ghi DB | `status: "closed"`, `closeReason: "expired"`, `closedAtUtc` bằng `expiresAtUtc` khi đọc qua REST. `POST /vote` trả `409 poll_closed` ngay. Revision vẫn là revision đã commit gần nhất. |
| Worker đã ghi nhận hết hạn | Lưu `ClosedAtUtc = ExpiresAtUtc`, tăng revision đúng một lần rồi phát snapshot. Phiếu và câu trả lời đã chấp nhận được giữ nguyên. |

Creator hợp lệ gọi `PUT /closure` sau hạn vẫn nhận `204`. API giữ lý do hết hạn để worker ghi nhận. Mọi đường đọc, vote, đóng và quét đến hạn dùng `TimeProvider`. Vote và đóng quyết định theo giờ UTC lấy trong transaction sau khi lấy khóa poll. Kiểm thử có thể điều khiển đồng hồ để kiểm tra đúng thời điểm trước, bằng và sau hạn.

## Background service và cấu hình

| Cấu hình | Mặc định | Ý nghĩa |
|---|---:|---|
| `PollExpiry:Enabled` | `true` | Bật lượt quét nền. Có thể tắt trong fixture kiểm thử để chủ động điều khiển lượt quét. REST vẫn kiểm tra hạn. |
| `PollExpiry:IntervalSeconds` | `5` | Thời gian chờ giữa các lượt. Cấu hình qua biến môi trường `PollExpiry__IntervalSeconds`. |

`PollExpiryBackgroundService` dùng DI, chạy ngay một lượt khi khởi động và dùng `CancellationToken` trong truy vấn, xử lý và thời gian chờ. Mỗi lượt lấy tối đa 32 poll theo thứ tự hạn rồi ID. Worker dùng một scope để đọc danh sách ID và scope riêng để xử lý từng poll, nên lỗi một poll không làm hỏng context của poll khác. Log lỗi ghi loại lỗi và ID nội bộ nếu có. [Hosted services trong ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/host/hosted-services?view=aspnetcore-10.0)

Filtered index `IX_Polls_PendingExpiry` tạo đường truy vấn theo `ExpiresAtUtc, Id` cho các poll có hạn đang chờ xử lý. SQL Server chỉ giữ trong index các dòng có hạn và chưa có timestamp đóng. Chi phí là duy trì index khi tạo hoặc đóng poll có thời hạn. [Thiết kế DB](database-design.md) · [Filtered indexes trong SQL Server](https://learn.microsoft.com/en-us/sql/relational-databases/indexes/create-filtered-indexes?view=sql-server-ver17)

## Transaction và SignalR

```mermaid
sequenceDiagram
    participant Worker as PollExpiryBackgroundService
    participant Service as PollVotingService
    participant DB as SQL Server
    participant Hub as PollResultsNotifier
    participant Watchers as Client trong nhóm poll
    Worker->>DB: Tìm ID có hạn đã đến và chưa ghi nhận đóng
    Worker->>Service: FinalizeExpiryAsync(ID)
    Service->>DB: Mở transaction và khóa ghi theo PK poll
    alt Poll vẫn chưa chốt và đã tới hạn
        Service->>DB: Lưu ClosedAtUtc bằng ExpiresAtUtc và tăng Revision
        Service->>DB: Đọc số phiếu và tạo snapshot
        Service->>DB: Commit và giải phóng khóa
        Service->>Hub: PublishAsync(snapshot)
        Hub-->>Watchers: ResultsUpdated với closed và expired
    else Poll đã đóng hoặc chưa đến hạn
        Service->>DB: Kết thúc transaction, không cập nhật
    end
```

Vote, trả lời mở, đóng thủ công và ghi nhận hết hạn dùng cùng khóa hàng poll rồi kiểm tra lại trạng thái. Nếu creator đóng trước hạn, worker bỏ qua poll đã đóng. Khi hết hạn, `/vote` và `/responses` cùng trả `409 poll_closed`. Sau commit, SignalR gửi snapshot cuối tới đúng nhóm. Lỗi gửi không hoàn tác DB và lần quét lại không tăng revision. Creator vẫn có thể đọc các câu trả lời đã lưu.

## Tích hợp frontend

1. Cho phép creator bỏ trống hạn. Nếu dùng ô nhập ngày giờ địa phương, chuyển giá trị sang một instant rồi gửi `date.toISOString()`. Hiển thị thời hạn đã được server chuẩn hóa từ response.
2. Tính chênh đồng hồ từ header HTTP `Date` trên HTTPS REST cùng origin. Dùng điểm giữa thời gian gửi và nhận đo ở client để ước lượng, rồi tính `remainingMs = Date.parse(expiresAtUtc) - (Date.now() + offsetMs)`. Header có độ phân giải giây và độ trễ mạng thay đổi, nên bộ đếm chỉ là ước lượng. Đồng bộ lại sau reconnect, khi tab hoạt động lại hoặc khi người dùng đổi thời gian hệ thống.
3. Khi bộ đếm tới 0, tạm khóa nút vote rồi gọi `GET /polls/{code}/results`. Nếu server vẫn trả `open`, cập nhật ước lượng đồng hồ và kiểm tra lại có giãn cách. `409 poll_closed` cũng là tín hiệu tải lại kết quả. Server quyết định phiếu có hợp lệ.
4. Khi REST hoặc SignalR trả `closed`, khóa form và hiển thị banner **Kết quả cuối cùng**. Dùng tổng phiếu, tỷ lệ và điểm trung bình cho poll có lựa chọn, hoặc `responseCount` cho open-text. Dùng `closeReason` để ghi lý do. Bỏ sự kiện `open` cùng revision tới muộn sau khi đã xác nhận đóng. Sau reconnect, join lại rồi đọc REST. [Hợp đồng SignalR và ví dụ JavaScript](signalr-integration.md)

Thời điểm ngừng nhận phiếu là deadline chính xác theo server. Thời điểm ghi và gửi sự kiện phụ thuộc chu kỳ, số poll đang chờ và thời gian SQL. Khi có nhiều poll đến hạn, cần nhiều lượt quét. Sau khi API khởi động lại, lượt đầu xử lý phần quá hạn còn chờ. Nếu client bỏ lỡ sự kiện sau commit, REST vẫn trả trạng thái và kết quả hiện tại.

## Kiểm thử thủ công trong Visual Studio

1. Chạy LocalDB, áp dụng migration bằng `dotnet ef database update --project PollSurvey.Api -- --environment Development` rồi chạy profile **https**.
2. Trong [PollSurvey.Api.http](../PollSurvey.Api/PollSurvey.Api.http), gửi `createExpiringPoll` rồi `openExpiringPoll`. Hạn mẫu được tính sau một phút. Gửi vote hợp lệ với cookie voter của lượt mở poll.
3. Dùng hai SignalR client kết nối `/hubs/polls` và gọi `JoinPoll` với mã trả về. Theo dõi `ResultsUpdated` ở cả hai client. Khi hết hạn, kỳ vọng `closed`, `expired`, revision tăng một và số phiếu giữ nguyên.
4. Gọi results để đối chiếu. Gửi vote sau hạn và xác nhận `409`. Xem `ClosedAtUtc`, `ExpiresAtUtc` và `Revision` trong SQL Server nếu cần kiểm tra trạng thái đã ghi.
5. Chạy `dotnet test --solution PollSurveyBuilder.slnx` để chạy cả unit và integration tests. Các bài tích hợp dùng database LocalDB riêng cùng đồng hồ có thể điều khiển. Smoke test Kestrel qua WSS là lượt kiểm tra transport riêng với TestServer.
