# Ma trận truy vết yêu cầu AMD201

Đối chiếu lại `Documents/*Assignment Brief.docx` ở các mục Topic 02, Shared Requirements, Deliverables và Assessment Criteria. Mỗi nhóm tối đa ba thành viên. Tiêu chí Pass tích lũy lên Merit rồi Distinction. Các hàng dưới đây ghi riêng phần backend đã kiểm chứng và phần tích hợp hoặc nộp bài còn cần minh chứng.

## Pass 5–6,5

| Yêu cầu từ Brief | Backend và source | Test hoặc bằng chứng thực tế | Phần còn lại |
|---|---|---|---|
| Tạo câu hỏi và tối đa 6 lựa chọn, nhận mã ngắn duy nhất và link chia sẻ | Đã làm. [PollsController](../PollSurvey.Api/Controllers/PollsController.cs), [PollValidator](../PollSurvey.Api/Services/PollValidator.cs), [PollService](../PollSurvey.Api/Services/PollService.cs), [PollCodeGenerator](../PollSurvey.Api/Security/PollCodeGenerator.cs). Single-choice yêu cầu 2–6 lựa chọn. | Unit `PollValidatorTests`, `PollCodeGeneratorTests`. Integration `PollWorkflowTests`. Kestrel POST trả `201` và lưu các lựa chọn. | SPA thêm form, thao tác copy link và trang theo đường dẫn `/poll/{code}`. DevOps đặt base URL public. |
| Mở poll qua link và chọn một phương án, gửi một phiếu theo cookie hoặc fingerprint, không đăng nhập | Đã làm theo cookie. [PollVoterCookie](../PollSurvey.Api/Security/PollVoterCookie.cs), [PollVotingService](../PollSurvey.Api/Services/PollVotingService.cs), [VoteConfiguration](../PollSurvey.Api/Data/Configurations/VoteConfiguration.cs). | `PollWorkflowTests` kiểm tra phiếu trùng và vote đồng thời. HTTPS hai phiên riêng gửi hai phiếu `200`, gửi lặp `409 duplicate_vote`. | SPA gọi GET trước vote, giữ cùng origin và hiển thị lỗi. Đơn vị nhận diện là phiên trình duyệt. |
| Chỉ creator được đóng poll | Đã làm. [PollCreatorCredential](../PollSurvey.Api/Security/PollCreatorCredential.cs), [PollVotingService](../PollSurvey.Api/Services/PollVotingService.cs). | Unit `PollCreatorCredentialTests`. Integration `PollWorkflowTests` kiểm tra quyền và race close/vote. HTTPS close `204`, vote sau đóng `409`. | SPA hiển thị thao tác đóng trong luồng creator và trạng thái kết thúc. |
| Bốn route REST được yêu cầu và status thích hợp | Đã làm `POST /polls`, `GET /polls/{code}`, `POST /polls/{code}/vote`, `GET /polls/{code}/results`. [Controller](../PollSurvey.Api/Controllers/PollsController.cs), [Hợp đồng](api-contract.md). | `PollWorkflowTests`. Smoke thực hiện các route qua HTTPS. OpenAPI export xác minh tám operation gồm các route mở rộng. | SPA xác minh luồng và thông báo từ browser thật. |
| Lưu poll và vote trong cơ sở dữ liệu quan hệ | Đã làm với SQL Server. [ERD và khóa](database-design.md), [Migrations](../PollSurvey.Api/Data/Migrations). | Integration dùng LocalDB cô lập. EF tạo schema mới bằng 2 migration. SQL kiểm tra 5 poll, 7 phiếu và 1 phản hồi trong smoke. | DevOps provision SQL Server được chọn, kiểm tra staging, áp dụng migration với quyền riêng. |
| Biểu đồ cột live cập nhật qua SignalR WebSocket | API trả số đếm và tỷ lệ, phát kết quả nhóm sau commit. [Hub](../PollSurvey.Api/Hubs/PollResultsHub.cs), [Notifier](../PollSurvey.Api/Services/PollResultsNotifier.cs). | `PollSignalRTests`. Ba kết nối WSS nhận `101`. Hai client cùng nhóm nhận revision 1 và 2; nhóm khác yên lặng trong thời gian quan sát. | SPA dựng trang results với biểu đồ cột động. DevOps xác nhận proxy truyền WSS và test trên URL public. |
| ASP.NET Core Web API, SPA Vue hoặc React, unit tests cho core | Web API controller `net10.0` và unit tests có. [Project API](../PollSurvey.Api/PollSurvey.Api.csproj), [Unit tests](../tests/PollSurvey.UnitTests), [Tài liệu bàn giao](frontend-handover.md). | Build sạch. 104 unit tests đạt. | Ghép SPA của thành viên frontend và kiểm thử end-to-end trên browser. |
| Dockerfile và GitHub Actions build mỗi push lên main, push image sau build thành công, tự deploy lên PaaS | Có cấu hình backend và hướng dẫn bàn giao. [Chuẩn bị triển khai](production-readiness.md). | Lượt QA chạy Kestrel local. Workspace chưa có Git repository, Dockerfile, workflow hoặc URL live được kiểm chứng. | Chọn PaaS và registry, tạo Dockerfile, workflow, secret và chạy pipeline thật. |

## Merit 7–8,5

| Yêu cầu từ Brief | Backend và source | Test hoặc bằng chứng thực tế | Phần còn lại |
|---|---|---|---|
| Creator đặt thời hạn, tự ngừng nhận phiếu và banner tổng kết | API nhận `expiresAtUtc`, từ chối ngay tại hạn và worker commit trạng thái, timestamp, revision. [PollLifecycle](../PollSurvey.Api/Domain/PollLifecycle.cs), [Worker](../PollSurvey.Api/Services/PollExpiryBackgroundService.cs), [Hợp đồng expiry](poll-expiry.md). | Unit và integration `PollExpiryTests`. Kestrel phát WSS `closed/expired` revision 2, vote muộn `409`, SQL xác minh `ClosedAtUtc = ExpiresAtUtc`. | SPA hiển thị countdown và banner theo trạng thái server. DevOps chạy worker và theo dõi trễ thông báo. |
| Yes/no, rating 1–5 sao và câu trả lời mở lưu riêng | Đã làm. [PollQuestionTypes](../PollSurvey.Api/Domain/PollQuestionTypes.cs), [Open-text service](../PollSurvey.Api/Services/PollVotingService.OpenText.cs), [Loại câu hỏi](question-types.md). | `PollQuestionTypesTests`, `PollQuestionTypeTests`. HTTPS rating 1, 3, 5 cho trung bình 3. REST/WSS công khai chỉ có số lượng phản hồi, creator đọc được nội dung. | SPA thêm form phù hợp từng loại, render câu trả lời như text, UI creator cho danh sách phân trang. |
| Integration tests và lint hoặc static analysis trong CI/CD | 116 integration tests chạy được. Có lệnh format verify và cấu hình kết nối SQL test. [Tests](../tests/PollSurvey.IntegrationTests), [Lệnh QA](final-backend-review.md). | Toàn bộ suite đạt. Format verify mức `warn` exit 0 trên máy QA. | Đưa lint vào workflow thật, chạy test với SQL Server test của runner và lưu kết quả GitHub Actions. |
| Docker multi-stage, giải thích quyết định và đánh đổi trong bài trình bày | Đã có kiến trúc, lý do, giới hạn và code walkthrough. [Kiến trúc](architecture.md), [Chuẩn bị triển khai](production-readiness.md). | Tài liệu dựa trên code, test và số liệu đã quan sát. | Tạo và build multi-stage image, đưa nội dung vào slide và diễn tập demo. |

## Distinction 9–10

| Yêu cầu từ Brief | Backend và source | Test hoặc bằng chứng thực tế | Phần còn lại |
|---|---|---|---|
| Làm tối thiểu một tính năng Distinction, nhóm chọn dashboard creator | API riêng trả votes theo phút, phút cao điểm và xu hướng lựa chọn dẫn đầu. [PollAnalyticsService](../PollSurvey.Api/Services/PollAnalyticsService.cs), [Analytics Dashboard](analytics-dashboard.md). | Unit và integration `PollAnalyticsTests`. HTTPS Phase 7 tổng 2 phiếu với tie-break đúng. Phase 6 đã đối chiếu SQL nhóm nhiều phút và xem actual plan. | SPA dựng dashboard creator với hai biểu đồ đường, thẻ phút cao điểm, top option và bộ lọc. Kiểm chứng cùng API trên browser và cloud. |
| Hiểu sâu quyết định, code rõ ràng, README đủ chạy và hiểu hệ thống | [Code walkthrough và sơ đồ](architecture.md), [README](../README.md), [Review](final-backend-review.md) và [hợp đồng frontend](frontend-handover.md). | Mốc QA cuối gồm build, test, lint, kiểm tra migration và smoke thật. | Trình bày lý do thiết kế trong demo. Sau khi deploy, README bổ sung URL live đã kiểm chứng. |

Anonymous Q&A là lựa chọn Distinction thứ hai trong Brief. Phạm vi đã chọn là Analytics Dashboard.

## Deliverables và điều kiện nộp

| Deliverable | Yêu cầu trong Brief | Trạng thái |
|---|---|---|
| Repo source | Source đầy đủ, Dockerfile, workflow GitHub Actions, README mô tả, setup, kiến trúc, URL live | Source backend và tài liệu có sẵn để ghép. Dockerfile, workflow, SPA tích hợp và URL live chưa có minh chứng trong workspace. |
| Trình bày nhóm 70% | Slide, demo bản đã deploy, kiến trúc, live push kích hoạt deploy, code walkthrough, thử thách và cách xử lý. Mọi thành viên đều trình bày. | Có tài liệu kỹ thuật và code walkthrough. Nhóm cần chuẩn bị slide, demo thực tế và phân công trình bày. |
| Báo cáo cá nhân 30% | Tối thiểu 500 từ, đóng góp của chính mình, thử thách và cách giải quyết, bài học, đánh giá trung thực từng thành viên | Mỗi thành viên tự viết theo trải nghiệm và bằng chứng của mình. |

Theo Brief, ứng dụng không chạy hoặc chưa deploy có điểm tối đa 4. Kết quả QA backend là bằng chứng sẵn sàng bàn giao, còn đánh giá end-to-end cần SPA kết nối, pipeline chạy thật và ứng dụng public hoạt động.
