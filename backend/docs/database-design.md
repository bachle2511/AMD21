# Thiết kế cơ sở dữ liệu

```mermaid
erDiagram
    POLLS ||--o{ POLL_OPTIONS : defines
    POLL_OPTIONS ||--o{ VOTES : receives
    POLLS ||--o{ OPEN_TEXT_RESPONSES : receives
    POLLS {
        bigint Id PK
        varchar Code UK
        nvarchar Question
        tinyint QuestionType
        binary OwnerHash
        datetime2 CreatedAtUtc
        datetime2 ExpiresAtUtc
        datetime2 ClosedAtUtc
        bigint Revision
    }
    POLL_OPTIONS {
        bigint PollId PK, FK
        tinyint OptionNumber PK
        nvarchar Label
    }
    VOTES {
        bigint Id PK
        bigint PollId FK
        tinyint OptionNumber FK
        binary VoterHash
        datetime2 VotedAtUtc
    }
    OPEN_TEXT_RESPONSES {
        bigint Id PK
        bigint PollId FK
        binary VoterHash
        nvarchar Answer
        datetime2 SubmittedAtUtc
    }
```

| Bảng | Cột | Khóa và index |
|---|---|---|
| `Polls` | `Id bigint IDENTITY`, `Code varchar(8)`, `Question nvarchar(300)`, `QuestionType tinyint`, `OwnerHash binary(32)`, `CreatedAtUtc datetime2(3)`, `ExpiresAtUtc datetime2(3) NULL`, `ClosedAtUtc datetime2(3) NULL`, `Revision bigint DEFAULT 0` | PK `Id`. Unique index `UX_Polls_Code`. Filtered index `IX_Polls_PendingExpiry`. |
| `PollOptions` | `PollId bigint`, `OptionNumber tinyint`, `Label nvarchar(100)` | PK `(PollId, OptionNumber)`. FK `PollId` → `Polls.Id`. |
| `Votes` | `Id bigint IDENTITY`, `PollId bigint`, `OptionNumber tinyint`, `VoterHash binary(32)`, `VotedAtUtc datetime2(3)` | PK `Id`. FK `(PollId, OptionNumber)` → `PollOptions`. Unique index `(PollId, VoterHash)`. Index `(PollId, OptionNumber)` và `(PollId, VotedAtUtc)` có include `OptionNumber` cho index thời gian. |
| `OpenTextResponses` | `Id bigint IDENTITY`, `PollId bigint`, `VoterHash binary(32)`, `Answer nvarchar(1000)`, `SubmittedAtUtc datetime2(3)` | PK `Id`. FK `PollId` → `Polls.Id`. Unique index `(PollId, VoterHash)` và index phân trang `(PollId, Id)`. |

`PollOptions` cho phép FK ghép xác nhận một phiếu gắn đúng lựa chọn của đúng poll. Mọi FK dùng hành vi `NO ACTION`. CHECK constraints giới hạn mã Crockford Base32 dài 8 ký tự, kiểu câu hỏi `1–4`, thời điểm hết hạn sau thời điểm tạo, thời điểm đóng từ thời điểm tạo trở đi, revision không âm, vị trí lựa chọn `1–6` và các trường văn bản bắt buộc có nội dung. Tầng nghiệp vụ còn kiểm tra độ dài sau trim, số lượng `2–6` và nhãn trùng. Thời gian lưu theo UTC với độ chính xác mili giây. EF khôi phục `DateTimeKind.Utc` khi đọc `datetime2`.

## Cấu hình kết nối

Development dùng `(localdb)\MSSQLLocalDB` và database `PollSurveyDb` qua Windows Integrated Authentication. `TrustServerCertificate=True` thuộc cấu hình LocalDB. Với SQL Server thật, cung cấp chuỗi kết nối qua `ConnectionStrings__PollSurvey`, dùng TLS với chứng chỉ hợp lệ và giữ credential trong secret store của môi trường. Cấu hình mặc định ngoài Development không có chuỗi kết nối cho database. Ứng dụng chỉ dùng migration khi chạy lệnh riêng, để việc thay đổi schema diễn ra có chủ đích.

Integration tests đọc cấu hình riêng từ biến `POLLSURVEY_TEST_CONNECTION_STRING`. Khi biến trống hoặc không có, fixture dùng Windows LocalDB. Có thể cấp chuỗi kết nối của SQL Server dành cho kiểm thử qua secret của runner. Tài khoản cần quyền tạo catalog mới và áp dụng migration trên instance đó. Fixture thay `Initial Catalog` hoặc `Database` bằng tên ngẫu nhiên có tiền tố `PollSurveyIntegration_` và từ chối `AttachDbFilename` để tránh mở file database có sẵn. Fixture xác nhận tên catalog qua `SELECT DB_NAME()`. Test tái khởi động worker dùng lại đúng catalog của fixture để mô phỏng restart. Các catalog kiểm thử được giữ lại sau khi chạy. [Cấu hình môi trường chạy](production-readiness.md)

## Lệnh migration

```powershell
dotnet tool restore
dotnet ef migrations list --project PollSurvey.Api -- --environment Development
dotnet ef database update --project PollSurvey.Api -- --environment Development
```

Migration ban đầu có ID `20261207000000_InitialCreate`. Trong lần thiết lập Phase 1, Windows Application Control chặn EF CLI nạp DLL của project. Phần T-SQL trong `InitialCreate.Up` đã được áp dụng qua `sqlcmd` trong một transaction và ghi vào `__EFMigrationsHistory` với EF Core `10.0.15`. Lệnh EF CLI ở trên là quy trình thông thường cho một môi trường được phép chạy project.

Migration `20261208053339_AddPollExpiryIndex` bổ sung filtered index `IX_Polls_PendingExpiry`. Khóa index là `(ExpiresAtUtc, Id)`, chỉ gồm các poll có `ExpiresAtUtc IS NOT NULL` và `ClosedAtUtc IS NULL`, với `ClosedAtUtc` là cột include để hỗ trợ điều kiện `IS NULL`. Worker có thể tìm các poll đến hạn theo thứ tự mà không phải duyệt lịch sử các poll đã đóng hoặc không có hạn. Lệnh `database update` ở trên áp dụng migration này vào database đã có. Để kiểm tra model, chạy `dotnet ef migrations has-pending-model-changes --project PollSurvey.Api -- --environment Development`.

Khi schema được thay đổi ở phase sau, tạo migration mới và xem SQL trước khi áp dụng.

```powershell
dotnet ef migrations add <MigrationName> --project PollSurvey.Api --output-dir Data/Migrations -- --environment Development
dotnet ef migrations script --idempotent --project PollSurvey.Api -- --environment Development
```

### Áp dụng migration khi phát hành

1. Tạo và kiểm tra script idempotent ứng với commit sẽ phát hành. Đọc thứ tự migration cùng thay đổi DDL. Kiểm chứng script trên một catalog thử nghiệm có cùng loại SQL Server và mức tương thích dự kiến.
2. Với database đang có dữ liệu, xác nhận đích, chuẩn bị backup hoặc điểm khôi phục và thống nhất cửa sổ thay đổi schema. Dùng tài khoản migration riêng có quyền DDL cần thiết. Tài khoản chạy API chỉ cần quyền đọc và ghi dữ liệu phù hợp.
3. Chạy migration từ một bước phát hành có kiểm soát trước khi đổi phiên bản API. Kiểm tra `__EFMigrationsHistory`, log migration và smoke test trên phiên bản mới. Nếu lỗi, giữ việc rollout ở trạng thái chờ để xem trạng thái schema và phương án khôi phục trước khi thử lại.

Chuỗi kết nối production được cấp qua cấu hình bí mật của môi trường thực thi. Các lệnh ví dụ Development ở trên chọn `PollSurveyDb` cục bộ và dành cho máy phát triển. Dùng cấu hình và credential riêng cho bước phát hành production.

## Giao dịch và tính toàn vẹn khi bỏ phiếu

Phase 5 dùng schema hiện tại. `Polls.QuestionType` lưu enum `tinyint` với giá trị 1, 2, 3, 4 tương ứng `singleChoice`, `yesNo`, `rating`, `openText`. Ba loại có lựa chọn dùng quan hệ `PollOptions` và FK ghép của `Votes`. Một poll open-text có danh sách lựa chọn rỗng và chỉ ghi `OpenTextResponses`.

- `Votes.VoterHash` lưu 32 byte SHA-256 của token voter. `UX_Votes_PollId_VoterHash` bảo đảm mỗi token chỉ có một phiếu trong mỗi poll. Service chỉ ánh xạ lỗi unique của index này thành `409 duplicate_vote`. FK `(PollId, OptionNumber)` bảo vệ liên kết đến lựa chọn của đúng poll.
- Vote và close lấy khóa ghi trên khóa chính của cùng bản ghi `Polls` trong transaction. Vote ghi `VotedAtUtc` và tăng `Revision` trong cùng transaction. Đóng lần đầu ghi `ClosedAtUtc` và tăng revision. Đóng lại bởi creator trả `204` với timestamp, revision và lịch sử phiếu đã lưu.
- Kết quả đọc trạng thái và aggregate SQL dưới khóa đọc trên cùng hàng poll. Index `(PollId, OptionNumber)` hỗ trợ đếm theo lựa chọn. API chỉ đưa số liệu tổng hợp ra khỏi DB.
- Khi đến hạn, REST coi poll đã đóng ngay. Worker ghi `ClosedAtUtc = ExpiresAtUtc` và tăng revision một lần dưới khóa ghi chung. `ClosedAtUtc` bằng `ExpiresAtUtc` biểu thị đóng do hết hạn, còn thời điểm đóng thủ công được ghi trước hạn. Phiếu hiện có giữ nguyên. [Vòng đời hết hạn](poll-expiry.md)
- `OpenTextResponses` lưu `Answer` dưới dạng `nvarchar(1000)`. `SubmittedAtUtc` dùng UTC và `datetime2(3)`. Unique index `UX_OpenTextResponses_PollId_VoterHash` chặn phản hồi thứ hai từ cùng phiên. Service ghi câu trả lời và revision trong cùng transaction. Index `(PollId, Id)` hỗ trợ đọc trang theo `Id > after` với thứ tự tăng dần.
- Kết quả rating lấy trung bình có trọng số từ các bucket phiếu, giữ mọi lựa chọn từ 1 đến 5. Kết quả open-text đếm hàng theo `PollId`. Chỉ truy vấn creator mới đọc nội dung câu trả lời.

Các giao dịch theo thứ tự khóa hàng poll trước, sau đó đọc hoặc ghi option, vote và phản hồi. Reader cần snapshot lấy khóa đọc trên cùng hàng. Writer lấy `XLOCK, HOLDLOCK`. SQL dùng tham số cho mã, ID và mốc thời gian. Cách này giữ revision và dữ liệu nhất quán cho các luồng API cùng poll. SQL Server vẫn có thể chờ khóa, nâng cấp mức khóa hoặc chọn deadlock victim khi tải tăng hoặc có tác vụ bên ngoài dùng thứ tự khác. Các transaction ghi rollback nếu lỗi. Lỗi deadlock hiện đi qua xử lý lỗi chung của API. Worker bắt lỗi rồi thử lại ở vòng kế tiếp.

Mỗi lượt quét expiry lấy tối đa 32 ID theo thời điểm hết hạn. Đọc phản hồi creator giới hạn 100 mục mỗi trang. Kết quả và analytics chỉ trả nhóm đã đếm, với analytics giới hạn 7 ngày. Công việc SQL vẫn tăng theo số phiếu cần đếm, vì vậy cần theo dõi thời gian khóa và truy vấn khi có poll đông người tham gia.

## Truy vấn analytics và chỉ mục

SQL Server thực hiện toàn bộ bước gom phiếu trước khi EF Core đọc các nhóm. Điều kiện `PollId = @pollId AND VotedAtUtc >= @fromUtc AND VotedAtUtc < @toUtc` dùng trực tiếp cột thời gian, giúp optimizer tìm khoảng thời gian trên `IX_Votes_PollId_VotedAtUtc`. Hai cột khóa của index là `PollId` và `VotedAtUtc`. Cột include `OptionNumber` đủ cho phép gom nhóm từ index. Khóa chính ghép của `PollOptions` phục vụ tra nhãn. `IX_Votes_PollId_OptionNumber` phục vụ truy vấn kết quả công khai theo lựa chọn.

Dạng rút gọn của SQL do EF Core sinh. `@anchorUtc` là đầu phút của `fromUtc`. Hai tham số lọc được làm tròn lên tới mili giây để giữ đúng phép so sánh với dữ liệu `datetime2(3)`.

```sql
WITH VoteBuckets AS (
    SELECT DATEDIFF(minute, @anchorUtc, v.VotedAtUtc) AS MinuteOffset,
           v.OptionNumber, COUNT_BIG(*) AS Votes
    FROM dbo.Votes AS v
    WHERE v.PollId = @pollId
      AND v.VotedAtUtc >= @fromUtc AND v.VotedAtUtc < @toUtc
    GROUP BY DATEDIFF(minute, @anchorUtc, v.VotedAtUtc), v.OptionNumber
)
SELECT b.MinuteOffset, b.OptionNumber, o.Label, b.Votes
FROM VoteBuckets AS b
JOIN dbo.PollOptions AS o
  ON o.PollId = @pollId AND o.OptionNumber = b.OptionNumber;
```

Log EF Core trong lượt HTTPS ghi nhận `DATEDIFF`, `COUNT_BIG`, `GROUP BY` và `JOIN` cho truy vấn này. Test hiệu năng chạy lại SQL phát sinh với tham số kiểu tương ứng trên LocalDB `17.0.4025.3`. Poll đo có 24.000 phiếu tổng hợp cho 3 lựa chọn, một phiếu mỗi 20 giây. Số đo lấy từ `SET STATISTICS IO/TIME` phía SQL Server, theo từng lượt chạy cục bộ.

| Cửa sổ UTC | Phiếu khớp | Đọc logic `Votes` | Đọc logic `PollOptions` | Thời gian thực thi SQL |
|---|---:|---:|---:|---:|
| 03/12/2026 08:00–09:00, bật `STATISTICS PROFILE` | 180 | 3 | 2 | 1 ms |
| 01–08/12/2026, SQL trực tiếp | 24.000 | 133 | 2 | 31 ms |

Kế hoạch thực tế của cửa sổ một giờ có `Index Seek` trên `IX_Votes_PollId_VotedAtUtc`, với cả điều kiện `PollId` lẫn hai mốc thời gian trong seek. Kế hoạch dùng `Clustered Index Seek` trên `PK_PollOptions` và `Stream Aggregate`. Thời gian trong bảng là dòng thực thi câu truy vấn bên trong `sp_executesql`, không gồm thời gian biên dịch và thời gian đầu cuối HTTP. Đây là số đo đơn trên LocalDB. Độ chọn lọc, cache, tải cùng lúc và dữ liệu thực tế sẽ ảnh hưởng kế hoạch và độ trễ.

Analytics giữ `HOLDLOCK` trên khóa chính của hàng poll trong lúc đọc trạng thái, revision và nhóm phiếu. Vote, close và worker hết hạn dùng `XLOCK, HOLDLOCK` trên cùng khóa chính. API commit ngay sau khi đọc và tổng hợp biểu đồ bằng các nhóm đã lấy. Một truy vấn rộng có thể kéo dài thời gian chờ ghi của cùng poll. Giới hạn bảy ngày kiểm soát số phút và kích thước chuỗi trả về. Lượng phiếu cần đọc vẫn tăng theo lưu lượng trong cửa sổ. [Ánh xạ hàm SQL Server của EF Core](https://learn.microsoft.com/en-us/ef/core/providers/sql-server/functions) · [Hành vi của table hints trong SQL Server](https://learn.microsoft.com/en-us/sql/t-sql/queries/hints-transact-sql-table?view=sql-server-ver17)

Phase 6 dùng hai migration hiện có. EF xác nhận model khớp migration cuối và áp dụng thành công cả hai lên catalog HTTPS cô lập.

## Kiểm tra poll đã lưu

Thay mã minh họa bằng `code` từ POST. Truy vấn chỉ đọc và chỉ cho biết độ dài hash.

```sql
SELECT p.Code, p.Question, p.CreatedAtUtc,
       DATALENGTH(p.OwnerHash) AS OwnerHashBytes, o.OptionNumber, o.Label
FROM dbo.Polls AS p
JOIN dbo.PollOptions AS o ON o.PollId = p.Id
WHERE p.Code = '7K3M9Q2B'
ORDER BY o.OptionNumber;
```

Truy vấn số phiếu sau khi đóng poll, giữ cả lựa chọn có 0 phiếu.

```sql
SELECT p.Code, p.ClosedAtUtc, p.Revision, o.OptionNumber, o.Label,
       COUNT_BIG(v.Id) AS Votes
FROM dbo.Polls AS p
JOIN dbo.PollOptions AS o ON o.PollId = p.Id
LEFT JOIN dbo.Votes AS v ON v.PollId = o.PollId AND v.OptionNumber = o.OptionNumber
WHERE p.Code = '7K3M9Q2B'
GROUP BY p.Code, p.ClosedAtUtc, p.Revision, o.OptionNumber, o.Label
ORDER BY o.OptionNumber;
```
