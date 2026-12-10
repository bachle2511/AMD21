# Rà soát và kiểm chứng backend Phase 7

Backend hoàn thành tám endpoint nghiệp vụ, bốn loại câu hỏi, SignalR, tự đóng poll và analytics dành cho creator. Mốc QA đánh giá backend với SQL Server LocalDB, TestServer và Kestrel thật. Tích hợp SPA, Docker, GitHub Actions và PaaS còn cần thực hiện trong repo của nhóm. [Ma trận truy vết](requirements-traceability.md) · [Bàn giao frontend](frontend-handover.md)

## Rà soát mã nguồn

| Phạm vi | Kết luận |
|---|---|
| Controller và DTO | Controller nhận input, chuyển kết quả nghiệp vụ sang HTTP status và ProblemDetails. DTO tách khỏi entity lưu DB và dùng nullable rõ ràng. Các DTO ghi từ chối field JSON ngoài hợp đồng. Nội dung response theo quyền. |
| Tạo poll và domain | `PollValidator` quản lý quy tắc field. `PollService` chuẩn hóa và lưu poll/options chung một lần, retry khi đúng unique index của code. `PollLifecycle` tập trung tính trạng thái theo UTC. |
| Vote, open-text, close, expiry và analytics | Service giữ quy tắc nghiệp vụ và truy vấn. Open-text nằm trong phần partial của service dùng chung khóa với vote và close. Phân trang kiểu cursor, giới hạn khoảng analytics và giới hạn batch expiry kiểm soát số kết quả trả về. |
| DI và middleware | DbContext và service có phạm vi request hoặc scope worker. Worker và notifier singleton chỉ dùng dependency phù hợp với vòng đời. Proxy tin cậy tùy chọn xử lý trước kiểm tra HTTPS/origin. OpenAPI động chỉ có trong Development. |
| EF Core và vòng đời tài nguyên | Entity có fluent configurations riêng. LINQ và `FromSql` nội suy tham số. DbContext, transaction và kết nối probe được dispose. Truy vấn và ghi truyền cancellation token. Thông báo hậu commit có timeout riêng để không phụ thuộc vào việc client HTTP còn kết nối. |
| Tên, mã trùng, analyzer và exception | Code theo tên tiếng Anh và nullable được bật ở cả ba project. `PollRowLock` tập trung hai dạng khóa SQL. Exception nghiệp vụ có mapping cụ thể, lỗi ngoài dự kiến qua handler chung. Review không tìm thấy abstraction hoặc mã trùng buộc phải tái cấu trúc ở phase này. |

| Mức | Phát hiện và ảnh hưởng | Xử lý |
|---|---|---|
| Critical | Chưa phát hiện lỗi mức này trong phạm vi và ca kiểm chứng. | Giữ kiểm tra hồi quy. |
| High khi phát hành | Proxy terminate TLS gọi HTTP làm mất scheme public nếu chưa cấu hình. Origin, cookie và WSS phụ thuộc đúng scheme và host. Key ring tạm có thể làm mất định danh voter sau restart container. | Đã thêm trusted last hop tùy chọn và đường dẫn key ring bền vững. Đã test với hai host và TestServer. Trước khi phát hành cần chọn proxy, bảo vệ volume và thử qua URL public. |
| Medium | Fixture trước đây chỉ chọn LocalDB. Runner ngoài Windows không có đường cấu hình SQL Server riêng. | Đã thêm `POLLSURVEY_TEST_CONNECTION_STRING`, bắt buộc catalog ngẫu nhiên. Chạy lại 19 test với override và xác nhận catalog template không tồn tại. Kết nối thử vẫn dùng LocalDB. |
| Medium | Vote, close, expiry và analytics khóa cùng hàng poll. Cửa sổ analytics rộng hoặc thêm tác nhân ghi theo thứ tự khóa khác có thể làm tăng chờ hoặc tạo deadlock. | Giữ transaction ngắn, index thời gian và giới hạn 7 ngày. Theo dõi chờ khóa, lỗi 1205 và plan của poll lớn khi có tải. Chưa áp retry tổng quát cho giao dịch ghi. |
| Medium | Rủi ro lộ binary hash trong thông báo lỗi duplicate SQL hiếm nếu công bố log backend thô. | Dùng private sink có phân quyền và che thông tin trước khi xuất. Các HTTP response lỗi và SignalR không chứa hash. Không thay đổi độ tin cậy của cảnh báo EF trong phase này. |
| Medium | Cookie voter chặn lặp theo phiên, còn tạo phiên, tạo poll và mở kết nối có thể nhận tải lớn. | Giữ unique index. Bổ sung quota theo endpoint/connection và kích thước request tại ingress sau khi đo. Cookie creator là bearer credential. Max-Age 30 ngày được trình duyệt thực thi. Backend hiện xác minh hash, chưa có cơ chế thu hồi hoặc hạn server-side độc lập. |
| Low | Controller ánh xạ nhiều outcome và `PollService.CreateAsync` dựa vào orchestration đã validate DTO. Có một số analyzer gợi ý collection expression, tuple deconstruction, caching và khai báo `Program`. | Giữ flow rõ ràng hiện tại. Nếu có caller thứ hai của create, đưa validation chung về ranh giới service. Chỉ áp gợi ý style khi sửa vùng đó. Giữ nguyên migration đã áp dụng. |
| Low | Worker xử lý từng poll trong batch 32. Sự kiện cuối có thể trễ khi backlog hoặc khi SQL bận. | Chặn nhận phiếu đúng hạn bằng `PollLifecycle`. Theo dõi độ trễ worker trước khi thay đổi mô hình chạy. |

## Kiểm tra bảo mật

- Creator và voter dùng các giá trị ngẫu nhiên 32 byte độc lập. Creator lưu SHA-256 và so sánh hash qua `FixedTimeEquals`. Voter dùng ASP.NET Core Data Protection trước khi gửi cookie, SQL lưu SHA-256 của giá trị đã giải bảo vệ. Public poll code dùng nguồn ngẫu nhiên mật mã và unique index.
- Cookie đều `Secure`, `HttpOnly`, `SameSite=Lax` và host-only. Cookie voter có tiền tố `__Host-`, path `/` và thời hạn phiên. Cookie creator giới hạn path đến từng poll, Max-Age 30 ngày. Giữ HTTPS kể cả trong dev. Credential bị sao chép có thể được phát lại khi phía server vẫn còn hash tương ứng. Dùng profile đã tạo poll và bảo vệ cookie.
- Guard trên thao tác ghi và transport hub so sánh scheme, host, port với `Origin`. Nếu browser bỏ `Origin`, kiểm tra Fetch Metadata. Nhánh không có cả hai nhóm header phục vụ CLI qua HTTPS. Đây là kiểm tra CSRF từ browser. Client bên ngoài browser vẫn phải có credential đúng quyền cho thao tác cần quyền.
- Request DTO, mã poll, dữ liệu số, mốc giờ và page size kiểm tra tại API/service. SQL nội suy tham số. Kết quả public trả count/percentage hoặc `responseCount`. Analytics và câu trả lời mở yêu cầu cookie creator, có `Cache-Control: no-store`. Open-text là nội dung không tin cậy. SPA render thành text qua React/Vue, tránh HTML thô, telemetry và cache chia sẻ.
- Production dùng exception handler, OpenAPI động tắt và schema REST không chứa trường hash/credential. Log ứng dụng trong source chỉ ghi loại lỗi, mã poll công khai, ID hoặc revision khi cần. Không cấu hình log body/header hay EF `EnableSensitiveDataLogging` trong source. Soát tên file nhạy cảm và mẫu private key, PAT, mật khẩu, JWT trong source/config/tài liệu không phát hiện giá trị thật. Kết quả rà mẫu tĩnh chỉ áp dụng workspace đã rà.
- SQL Server có thể chứa giá trị trùng trong một số provider exceptions. Log backend và sink của nền tảng cần hạn quyền và che dữ liệu trước khi xuất cho bên ngoài. Không gửi cookie, hash, answer hoặc chuỗi kết nối vào log public. [Runbook cấu hình](production-readiness.md)
- NuGet Audit trên trực tiếp và transitive trả 3 project, không báo package dễ bị tổn thương từ nguồn advisory đã cấu hình trong lần chạy. Kết quả phụ thuộc dữ liệu advisory hiện hành. [NuGet Audit](https://learn.microsoft.com/en-us/nuget/concepts/auditing-packages)

## Kiểm tra database và đồng thời

Truy vấn chỉ đọc xác nhận 4 PK, 3 FK trusted với `NO ACTION`, 9 CHECK trusted, 3 unique index nghiệp vụ, index expiry có bộ lọc và index thời gian cho analytics. FK ghép `(PollId, OptionNumber)` giữ cả hai cột. Phiếu và câu trả lời mở có unique index theo `(PollId, VoterHash)`. Mốc lưu là UTC `datetime2(3)`.

Vote, phản hồi, close và ghi nhận hết hạn dùng `XLOCK, HOLDLOCK` trên PK hàng poll. Kết quả và analytics dùng khóa đọc `HOLDLOCK` trên cùng khóa đến khi đọc trạng thái, revision và aggregate xong. Integration tests bao phủ vote đồng thời, vote so với close/expiry, phản hồi đồng thời và snapshot kết quả. Vote, phản hồi và revision viết trong cùng transaction. .NET và SQL Server giải phóng khóa khi commit, rollback hoặc lỗi.

EF xác nhận model hiện tại khớp hai migration. Cả hai đã tạo đủ schema trên catalog mới. Lệnh sinh script idempotent chạy thành công trong thư mục tạm. Script chứa hai migration và điều kiện theo lịch sử migration. `PollSurveyDb` giữ ID 5, ngày tạo cũ, 3 poll, 4 vote, 0 phản hồi mở và hai dòng migration. Tất cả tệp migration và snapshot giữ nguyên. [Khóa, ERD và truy vấn](database-design.md)

## Fix đã áp dụng

- Cho phép cấu hình chính xác peer tin cậy để xử lý một hop của `X-Forwarded-Proto` và `X-Forwarded-For`. Từ chối tin dữ liệu forwarded từ peer ngoài cấu hình. Giữ public Host do proxy kiểm tra và chuyển nguyên.
- Cho phép cấu hình đường dẫn tuyệt đối cho key ring Data Protection. Thêm probe liveness và SQL readiness. Giữ route OpenAPI chỉ ở Development.
- Fixture chọn SQL Server test qua biến môi trường, thay catalog bằng tên ngẫu nhiên và chặn attachment database file. Thêm năm test hosting. Giữ tám route nghiệp vụ, contract, package versions và EF migrations.
- Mở rộng ignore cho log, SARIF, chứng chỉ PEM, thư mục key ring và verification artifacts. Export OpenAPI từ Kestrel, chuẩn hóa duy nhất địa chỉ server tạm về URL profile dev mặc định.

## Build, regression và phân tích tĩnh

Các lệnh được chạy từ root trên Windows với SDK `11.0.100`, runtime .NET và ASP.NET Core `10.0.15`, EF CLI `10.0.15`. SDK analyzers mặc định, nullable bật, xUnit chạy với Microsoft Testing Platform. Workspace không có cấu hình analyzer riêng.

| Kiểm tra | Lệnh và kết quả |
|---|---|
| Build | `dotnet build PollSurveyBuilder.slnx --nologo`. Trước và sau thay đổi đều 0 lỗi, 0 cảnh báo. |
| Toàn bộ suite | `dotnet test --solution PollSurveyBuilder.slnx --no-build`. Trước sửa 104 unit + 111 integration. Sau sửa 104 unit + 116 integration = 220 đạt, 0 thất bại, 0 bỏ qua. Các log âm tính từ ca hub sai và rollback được chủ động tạo bởi test. |
| Fixture override | `dotnet test --project tests/PollSurvey.IntegrationTests --no-build --filter-class '*PollWorkflowTests'` với `POLLSURVEY_TEST_CONNECTION_STRING` trỏ LocalDB và catalog mẫu. 19 đạt, 0 thất bại, 0 bỏ qua. Catalog mẫu không bị tạo. |
| EF model và history | `dotnet ef migrations has-pending-model-changes --project PollSurvey.Api --no-build -- --environment Development` và `dotnet ef migrations list --project PollSurvey.Api --no-build -- --environment Development`. Cả hai exit 0, model khớp. |
| Format/analysis mức warning | `dotnet format PollSurveyBuilder.slnx --verify-no-changes --no-restore --severity warn --verbosity minimal`. Exit 0. Có thể dùng check này làm bước lint CI sau restore với SDK đã chốt. |
| Phân tích gồm info | Cùng lệnh với `--severity info`. Exit 2, 52 lượt gợi ý mức info. Chủ yếu `IDE0300`, `IDE0305`, `IDE0042`, `CA1861`, cộng `CA1870` và `ASP0027`. Giữ các gợi ý này hiển thị. Chưa áp format diện rộng hoặc làm gate mức info. |
| NuGet | `dotnet package list --project PollSurveyBuilder.slnx --vulnerable --include-transitive --format json`. Exit 0, không có advisory nào được liệt kê cho 3 project ở lần chạy. |

Ứng dụng dùng `PersistKeysToFileSystem` với thư mục test tạm, nên test ghi nhận cảnh báo thiếu XML encryptor. Key ring dùng thử được giữ trong phạm vi test. Đây là quyết định cần xử lý cho volume production. [CLI dotnet format](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-format) · [Production readiness](production-readiness.md)

## Smoke test HTTPS và WSS

Kestrel chạy loopback HTTPS với catalog `PollSurveyFinalSmoke_00a40134cd79f595813df5dfa6747b10` và worker quét mỗi giây. Harness xác minh chứng chỉ thử bằng dấu vân tay, giữ cookie trong các session riêng và buộc transport WebSockets. Không có phiếu dựng bằng SQL trong lượt này.

| Luồng | Kết quả quan sát |
|---|---|
| Health và contract | Cả hai probe `200 Healthy`. Request Development OpenAPI `200`, xác nhận đúng tám operation. |
| Tạo poll và vote | `201` tạo single-choice mặc định. Hai phiên mở poll `200`, bỏ phiếu `200` mỗi phiên. Phiếu trùng `409 duplicate_vote`. |
| SignalR | Ba socket nhận HTTP `101`. Hai kết nối cùng poll nhận revision 1 và 2 với số phiếu 1 và 2. Nhóm khác yên lặng trong thời gian quan sát. Request trùng không phát event trong cửa sổ kiểm tra. |
| Analytics và close | Creator đọc `200`, tổng 2, top Alpha 1 theo tie-break. Hai nhánh quyền trả `401` và `403`. Close `204` phát WSS revision 3. Vote tiếp `409 poll_closed`, lịch sử vẫn có hai phiếu. |
| Auto-expiry | Hai client nhận `closed/expired`, revision 2. Không có event lặp trong cửa sổ theo dõi một chu kỳ worker. Vote muộn `409`. SQL xác nhận thời điểm đóng bằng thời điểm hết hạn. |
| Yes/no và rating | Yes/no nhận một phiếu cho No. Rating 1, 3, 5 tạo phân bố `[1,0,1,0,1]` và trung bình 3. |
| Open-text | Gửi `204`, gửi lặp `409`, đọc không có creator `401`, creator đọc `200`. REST và WSS công khai chỉ chứa count. |
| Persistence | SQL xác nhận 5 poll, 7 phiếu gửi qua HTTP, 1 phản hồi mở, revisions và độ dài hash 32 byte. API ngừng sau smoke. |

## Bàn giao vào Git của nhóm

`git status --short` tại workspace báo chưa có repository. Nhóm cần dùng clone riêng của repo đã thống nhất. Khi được phê duyệt, cập nhật từ nhánh cơ sở, tạo nhánh bàn giao, đối chiếu từng file trước khi ghép với SPA và code đồng đội. Kiểm tra staged diff và `git check-ignore -v` từ clone đó đối với `.vs/`, `bin/`, `obj/`, `TestResults/`, `*.user`, `.env`, `.verification/`, tệp chứng chỉ/keys và `Documents/`. Tài liệu xuất OpenAPI được đưa cùng mã nguồn. Chỉ chia sẻ course material theo quyền phân phối của trường.

Chạy build, test và lint ở clone ghép cuối trước khi tạo PR. Đội DevOps chọn registry, môi trường CI/CD, platform, SQL Server, secrets, proxy, key ring và migration job. Sau khi đã có duyệt, nối Docker multi-stage và workflow, xác minh HTTPS/WSS qua URL live rồi ghi URL vào README. [Bàn giao frontend](frontend-handover.md) · [Production readiness](production-readiness.md)
