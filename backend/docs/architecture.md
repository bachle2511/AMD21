# Kiến trúc backend

Backend dùng project `PollSurvey.Api` với ASP.NET Core controller và SignalR trên `net10.0`. REST xử lý bốn loại câu hỏi, nhận phiếu hoặc câu trả lời mở và đóng poll. Creator đọc analytics theo khoảng UTC qua REST riêng. Background service ghi nhận poll đến hạn. SignalR cung cấp kết quả công khai trực tiếp theo từng poll.

## C4 mức 1 — Bối cảnh hệ thống

```mermaid
flowchart LR
    Creator["Creator · người tạo poll"] -->|"Tạo, chia sẻ, xem analytics, đóng"| System["Poll & Survey Builder"]
    Voter["Respondent · người trả lời"] -->|"Mở link, bỏ phiếu hoặc trả lời, xem kết quả"| System
    System -->|"Kết quả trực tiếp"| Creator
    System -->|"Kết quả trực tiếp"| Voter
```

## C4 mức 2 — Container

```mermaid
flowchart LR
    Browser["Trình duyệt creator hoặc voter"]
    subgraph PollBuilder["Poll & Survey Builder"]
        Edge["HTTPS public origin và reverse proxy · cần chọn cho production"]
        Spa["React hoặc Vue SPA · cần ghép"]
        Api["PollSurvey.Api · ASP.NET Core REST, SignalR, expiry worker"]
        Db[("SQL Server · LocalDB trong development")]
        Keys[("Key ring Data Protection · volume bền vững khi deploy")]
    end
    Browser -->|"HTTPS và WSS"| Edge
    Edge -->|"Tệp SPA"| Spa
    Edge -->|"/polls và /hubs/polls"| Api
    Api -->|"EF Core và SQLClient"| Db
    Api -->|"Bảo vệ cookie voter"| Keys
```

QA local gọi trực tiếp Kestrel qua HTTPS/WSS. Sơ đồ container chỉ ra nơi SPA và proxy sẽ ghép. Khi proxy kết thúc TLS trước Kestrel, chuỗi middleware có hỗ trợ một hop công khai từ IP đã cấu hình. Key ring có thể trỏ tới thư mục bền vững. Liveness kiểm tra host, readiness thử mở kết nối SQL Server. [Triển khai và giới hạn](production-readiness.md)

## C4 mức 3 — Thành phần backend

```mermaid
flowchart LR
    Client["HTTP client"] --> Controller["PollsController và DTO"]
    Controller --> Service["PollService và PollVotingService"]
    Controller --> Analytics["PollAnalyticsService"]
    Controller --> Security["Kiểm tra origin và cookie"]
    Worker["PollExpiryBackgroundService"] --> Service
    Service --> Data["PollSurveyDbContext và EF Core"]
    Analytics --> Data
    Data --> SQL[("SQL Server")]
    Service -->|Sau commit| Notifier["PollResultsNotifier"]
    Notifier --> Hub["Nhóm SignalR theo poll"]
    Hub -->|ResultsUpdated| Client
```

| Thư mục | Vai trò |
|---|---|
| `Controllers` | Nhận request, gọi service, chuyển kết quả thành HTTP status và DTO. |
| `Contracts/Polls` | DTO cho poll, phiếu, câu trả lời mở, analytics và kết quả công khai. |
| `Domain` | Entity, loại câu hỏi và quy tắc xác định trạng thái poll. |
| `Services` | Validation, tạo poll, tiếp nhận phiếu hoặc câu trả lời mở, truy vấn theo quyền và tổng hợp kết quả. |
| `Data/Configurations` | Ánh xạ EF Core, khóa, index và constraint. |
| `Data/Migrations` | Migration và model snapshot được theo dõi cùng source. |
| `Security` | Sinh mã poll, cấp cookie voter, xác thực creator và kiểm tra origin. |
| `Hubs` | Kiểm tra mã poll và quản lý kết nối tham gia hoặc rời nhóm kết quả. |

Luồng tạo poll chuẩn hóa input trước khi tạo entity. EF Core lưu poll và các lựa chọn như một graph trong một lần `SaveChangesAsync` để các thay đổi cùng thành công hoặc cùng rollback. Unique index bảo đảm mã ngắn duy nhất trong DB khi hai request chạy đồng thời. Service chỉ thử lại khi SQL Server xác nhận đụng unique index của mã poll.

Mã chia sẻ và credential creator được tạo độc lập bằng nguồn ngẫu nhiên mật mã. Mã chia sẻ là định danh công khai. Credential chỉ được chuyển qua cookie bảo mật sau khi lưu thành công, còn DB lưu SHA-256 của giá trị đó. API đọc theo mã công khai và trả DTO, giữ các trường nội bộ ngoài response.

## Bỏ phiếu và đóng poll

Khi mở poll hợp lệ qua HTTPS, server cấp cookie phiên voter nếu request chưa có cookie hợp lệ. ASP.NET Core Data Protection xác thực cookie khi client gửi lại. Creator giữ cookie riêng đã được cấp khi tạo poll. Service lấy hash SHA-256 từ credential creator và so sánh với `OwnerHash` bằng `FixedTimeEquals`.

Vote và close cùng khóa hàng poll qua PK trong transaction SQL Server. Khi đã giữ khóa, service kiểm tra trạng thái, quyền và lựa chọn theo thao tác tương ứng. Nếu vote lấy khóa trước thì phiếu có thể được commit trước khi poll đóng. Nếu close lấy khóa trước thì vote đọc trạng thái đã đóng và bị từ chối. `GET /results` giữ khóa đọc trên cùng hàng đến khi SQL tổng hợp xong số phiếu, để revision và số liệu thuộc cùng trạng thái đã commit.

```mermaid
sequenceDiagram
    participant Voter
    participant API as PollsController
    participant Service as PollVotingService
    participant DB as SQL Server
    Voter->>API: GET chi tiết poll qua HTTPS
    API-->>Voter: 200 và cookie voter nếu cần
    Voter->>API: POST vote kèm optionNumber
    API->>Service: Kiểm tra origin rồi chuyển hash phiên
    Service->>DB: Transaction và XLOCK trên hàng poll
    alt Chấp nhận phiếu
        Service->>DB: Ghi vote, tăng revision, đọc snapshot, commit
        Service-->>API: Phiếu đã commit
        API-->>Voter: 200 và votedAtUtc
    else Poll đóng, trùng phiếu hoặc input sai
        Service-->>API: Kết quả nghiệp vụ, transaction kết thúc
        API-->>Voter: ProblemDetails theo status
    end
```

Khi tích hợp frontend, dùng cùng origin qua proxy phục vụ cả SPA và API. Kiểm tra `Origin` dựa trên scheme, host và port của API. Request có origin khác bị từ chối. Client CLI dùng HTTPS có thể gửi request không kèm `Origin` hoặc Fetch Metadata. Khi chạy sau reverse proxy, cấu hình forwarded headers từ proxy đã tin cậy để ứng dụng nhận biết đúng origin công khai.

## Analytics dành cho creator

`GET /polls/{code}/analytics` kiểm tra khoảng thời gian, tìm poll theo mã chuẩn hóa và đối chiếu cookie creator. Với poll đã xác thực và có lựa chọn, `PollAnalyticsService` dùng chung khóa đọc hàng poll với `GET /results`. Service giữ khóa trong lúc lấy trạng thái, revision và tập số phiếu đã nhóm trên SQL Server. Vote và close cùng poll có thể phải chờ truy vấn này. Sau khi giải phóng khóa, service tính tổng, phút cao điểm và xu hướng từ các nhóm đã đọc.

SQL lọc theo `PollId` và `VotedAtUtc`, nhóm theo phút UTC và lựa chọn. Điều kiện lọc khớp thứ tự cột của `IX_Votes_PollId_VotedAtUtc`. Giới hạn bảy ngày giúp giới hạn số phút trả về. Chi phí SQL vẫn phụ thuộc số phiếu trong khoảng đã chọn. Analytics có thể đọc sau khi poll đóng và phản ánh khoảng thời gian được yêu cầu. [Thiết kế Analytics Dashboard](analytics-dashboard.md)

```mermaid
sequenceDiagram
    participant Creator
    participant API as PollsController
    participant Analytics as PollAnalyticsService
    participant DB as SQL Server
    Creator->>API: GET analytics kèm cookie creator
    API->>Analytics: Khoảng lọc UTC và credential
    Analytics->>DB: Tra ID, loại câu hỏi và OwnerHash
    Analytics->>Analytics: So sánh hash và xác nhận loại có lựa chọn
    Analytics->>DB: Giữ HOLDLOCK trên poll, đọc revision và trạng thái
    Analytics->>DB: Lọc khoảng, nhóm phút và lựa chọn, lấy nhãn
    DB-->>Analytics: Các nhóm và số đếm
    Analytics->>DB: Commit
    Analytics-->>API: Tổng, peak và trend từ các nhóm
    API-->>Creator: 200 và Cache-Control no-store
```

## Từ transaction đến SignalR

Phiếu, câu trả lời mở, lần đóng thủ công đầu tiên và lần ghi nhận hết hạn tạo snapshot trong lúc vẫn giữ khóa của poll. Snapshot dùng cùng phép tổng hợp SQL và DTO với `GET /results`. Sau commit, `PollResultsNotifier` gửi đúng nhóm qua `IHubContext`. Các request bị từ chối, rollback và lần đóng lặp không phát sự kiện. Kết quả HTTP giữ nguyên nếu gửi thông báo lỗi hoặc quá thời gian chờ. Client dùng revision vì các thông báo đồng thời có thể tới khác thứ tự commit. [Trình tự và hợp đồng kết nối](signalr-integration.md)

```mermaid
sequenceDiagram
    participant Viewer
    participant Hub as PollResultsHub
    participant Service as PollVotingService
    participant DB as SQL Server
    participant Notifier as PollResultsNotifier
    Viewer->>Hub: WSS rồi JoinPoll với code
    Hub->>DB: Xác nhận poll tồn tại
    Hub-->>Viewer: Đã tham gia nhóm
    Service->>DB: Ghi và commit snapshot
    Service->>Notifier: Gửi snapshot công khai
    Notifier->>Hub: Clients.Group poll với ResultsUpdated
    Hub-->>Viewer: Snapshot có revision
    Note over Viewer,Hub: Sau reconnect, JoinPoll rồi đọc REST
```

`PollQuestionTypes` ánh xạ tên API sang enum lưu trong SQL Server và cung cấp lựa chọn cố định. `PollVotingService` dùng chung khóa theo poll cho vote và ghi văn bản. Truy vấn công khai của open-text chỉ đếm bản ghi. Truy vấn danh sách nội dung xác thực hash creator trước khi chọn `id`, `answer` và `submittedAtUtc`. [Các loại câu hỏi và quyền truy cập](question-types.md)

Worker chạy một lượt khi khởi động, sau đó kiểm tra theo chu kỳ `PollExpiry:IntervalSeconds`. Nó đọc một batch mã nội bộ từ filtered index rồi mở scope riêng cho từng poll. Mỗi lần ghi nhận hết hạn đọc lại dưới cùng khóa với vote và đóng thủ công. API từ chối phiếu tại mốc hết hạn, kể cả khi worker chưa chạy. [Vòng đời hết hạn](poll-expiry.md)

## Tự đóng poll

```mermaid
sequenceDiagram
    participant Worker as PollExpiryBackgroundService
    participant Service as PollVotingService
    participant DB as SQL Server
    participant Hub as Notifier và nhóm SignalR
    Worker->>DB: Quét batch poll đến hạn qua filtered index
    DB-->>Worker: ID ứng viên
    Worker->>Service: Mở scope và xử lý từng ID
    Service->>DB: XLOCK hàng poll và kiểm tra lại
    alt Đến hạn và chưa đóng
        Service->>DB: Lưu ClosedAtUtc bằng ExpiresAtUtc, tăng revision, commit
        Service->>Hub: Public ResultsUpdated closed và expired
    else Poll đã được xử lý hoặc chưa đến hạn
        Service->>DB: Kết thúc transaction
    end
```

## Đánh đổi kiến trúc

| Quyết định | Lợi ích và chi phí |
|---|---|
| Một Web API deployable | REST, SignalR và worker dùng chung model, DI, DB và transaction. Dễ debug và demo. Mở rộng từng phần độc lập sẽ cần tách tải và hạ tầng bổ sung. |
| SQL Server và `PollOptions` chuẩn hóa | FK ghép bảo đảm option thuộc đúng poll, unique index chặn trùng và query đọc được theo poll/time. Đổi lại cần quan hệ và join khi đọc nhãn. [ERD](database-design.md) |
| Khóa hàng và unique index | Các thao tác ghi có thứ tự trên cùng poll. DB giữ lớp bảo vệ cuối cho mỗi session. Poll nhận nhiều lượt đồng thời phải tuần tự hóa một phần. |
| Phiếu không đăng nhập | Cookie hỗ trợ luồng mở link nhanh. Định danh theo phiên nên khả năng chống lạm dụng phụ thuộc hạn tốc độ và các kiểm soát ở biên. |
| SignalR | Push sau commit giảm polling và phản ánh kết quả nhanh. WebSocket cần cấu hình proxy, reconnect và hạ tầng scale-out nếu nhiều replica. REST là điểm đồng bộ lại. |
| BackgroundService | Dùng chung quy tắc khóa và không thêm scheduler cho demo. Chu kỳ và tải có thể làm chậm sự kiện hết hạn. Quy tắc chặn vote vẫn dùng giờ UTC tại request. Khi mở rộng có thể đo nhu cầu scheduler riêng. |
| SQL aggregation | Ít dữ liệu truyền về ứng dụng và cho phép index seek theo khoảng. Các phiếu trong khoảng vẫn cần đếm. Cửa sổ rộng có thể kéo dài khóa đọc cùng poll. |

## Code walkthrough cho phần trình bày

1. Mở `PollsController.Create`, `PollValidator` và `PollService.CreateAsync`. Chỉ vị trí validate, sinh mã và credential độc lập, lưu graph và trả `201`.
2. Mở `PollVotingService.VoteAsync`, `PollRowLock` và `VoteConfiguration`. Theo dõi từ khóa hàng đến ghi phiếu, revision và commit. Minh họa hai phiên độc lập cùng với một request lặp.
3. Mở `PollResultsNotifier` và `PollResultsHub.JoinPoll`. Hiển thị `ResultsUpdated` ở hai client cùng nhóm, rồi mô tả cách đọc lại REST bằng revision sau reconnect.
4. Mở `PollExpiryBackgroundService` và `PollLifecycle`. So sánh thời điểm API từ chối vote với thời điểm worker gửi WSS.
5. Mở `PollAnalyticsService.ReadBucketsAsync` và `Summarize`. Chỉ biên `[from,to)`, SQL count, cách chọn peak/top và dữ liệu phân quyền creator. [Ma trận yêu cầu và bằng chứng](requirements-traceability.md)
