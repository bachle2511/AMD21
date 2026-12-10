# Bàn giao backend vào Git của nhóm

Backend và tài liệu được chuyển có chọn lọc vào repo chung của nhóm. Dùng mục này để đối chiếu nội dung bàn giao, giữ các thay đổi của thành viên khác và chuẩn bị review trước khi đưa backend vào nhánh tích hợp.

## Tệp chuyển giao

| Nội dung | Vị trí và lưu ý |
|---|---|
| Solution và công cụ | `PollSurveyBuilder.slnx`, `global.json`, `.config/dotnet-tools.json`. Nếu repo đã có solution hoặc file cấu hình công cụ, ghép project/references và cấu hình SDK, test runner, EF tool theo thỏa thuận của nhóm. |
| Backend | `PollSurvey.Api/` gồm project, mã nguồn, launch profile, `.http` và cấu hình mặc định đã rà. Giữ cả hai migration, file designer và model snapshot trong `Data/Migrations/`. |
| Kiểm thử | `tests/PollSurvey.UnitTests/` và `tests/PollSurvey.IntegrationTests/`. Giữ project references đúng khi đặt backend trong thư mục con. |
| Tài liệu | `API_CONTRACT.md` ở root cho frontend PollBuilder dùng token. `docs/` gồm `openapi.json`, hợp đồng cookie, kiến trúc, kiểm chứng, hướng dẫn frontend và vận hành. Cập nhật liên kết tương đối khi repo nhóm có layout khác. |
| Tệp dùng chung | `.gitignore`, `README.md` và `AGENTS.md`. Đối chiếu với file cùng tên ở repo nhóm và ghép từng phần. Dùng quy tắc ignore phù hợp với đường dẫn thực tế, đặc biệt rule `/Documents/` đang neo ở thư mục gốc. |

Bản backup Phase 8 dùng danh sách cho phép ở trên. Kiểm tra SHA-256 của ZIP theo tệp `SHA256SUMS.txt` đi kèm rồi giải nén vào thư mục trống ngoài clone của nhóm. Dùng `backend-files.csv` để đối chiếu đường dẫn và hash từng tệp trước khi ghép. Cấu hình development dùng Windows Integrated Authentication với LocalDB. Tệp `.http` tham chiếu biến môi trường hoặc giá trị minh họa. Giữ ngoài gói source các dữ liệu sau.

- `.git/`, `.vs/`, `bin/`, `obj/`, `TestResults/`, `artifacts/`, `.verification/`, file `*.user`, log và báo cáo tạm.
- `.env`, cấu hình local, connection string có thông tin xác thực, cookie/token, chứng chỉ hoặc private key và key ring Data Protection.
- Database/migration test artifacts, như `.mdf`, `.ndf`, `.ldf`, `.bak`, `.trn`, `.bacpac` và file dump. Mã migration và model snapshot thuộc bộ source. Database backup, nếu được yêu cầu, nằm ngoài repo và được chuyển riêng theo quyền truy cập dữ liệu.
- `Documents/` chứa tài liệu môn học. Giữ các file archive tạm ngoài gói source. Tài liệu do nhóm tự viết nằm trong `docs/`.

## Tích hợp vào repo hiện có

Các lệnh ghi dưới đây dành cho thành viên phụ trách tích hợp sau khi được phê duyệt. Mở clone của repo nhóm tại thư mục riêng. Nếu cần clone mới, dùng URL repo nhóm đã xác nhận và cơ chế xác thực của nhóm sau khi được duyệt. Kiểm tra thư mục, nhánh và trạng thái trước khi chép file.

```powershell
git rev-parse --show-toplevel
git --no-optional-locks status --short --branch
git branch --show-current
git remote
```

`git remote` liệt kê tên remote. Đối chiếu repo đích với nhóm bằng giao diện hoặc cấu hình riêng. Nếu các file đang có thay đổi dở, lưu phần việc đó theo cách làm đã thống nhất rồi dùng checkout sạch để tích hợp.

| Nhánh đề xuất | Phạm vi |
|---|---|
| `handover/backend-phase-8` | Source backend, tests, hai migration, tài liệu và cấu hình công cụ đã đối chiếu. |
| `feature/frontend-poll-ui` | SPA React hoặc Vue do thành viên frontend phụ trách, gọi hợp đồng backend và kiểm thử trên browser. |
| `ci/backend-container` | Docker multi-stage, runner SQL Server, GitHub Actions, registry và cấu hình vận hành được duyệt. |

Chốt nhánh cơ sở với nhóm. Ví dụ dưới đây áp dụng khi nhóm chọn `origin/main` làm nhánh cơ sở và đã phê duyệt thao tác Git.

```powershell
git fetch origin
git switch -c handover/backend-phase-8 origin/main
```

1. So sánh từng đường dẫn trong bộ bàn giao với clone nhóm. Nếu đường dẫn đang chứa code, tài liệu hoặc cấu hình của thành viên khác, ghép phần cần thiết vào file hiện có và review với người phụ trách phần đó. Giữ frontend và cấu hình DevOps đang có. Nếu nhóm đặt backend dưới thư mục con, đối chiếu lại path trong `.slnx`, test project references, tool manifest, docs và ignore.
2. Đối chiếu danh sách file chọn chuyển và rà các mẫu cấu hình. Kiểm tra ignore ở repo đích trước khi stage. Ví dụ `--no-index` cho thấy quy tắc áp dụng kể cả khi đường dẫn đã được track. Nếu một file nhạy cảm đã được track từ trước, báo người phụ trách repo để xử lý riêng.

   ```powershell
   git check-ignore -v --no-index -- .vs/probe PollSurvey.Api/bin/probe PollSurvey.Api/obj/probe TestResults/probe.trx PollSurvey.Api/PollSurvey.Api.csproj.user .env .data-protection/probe DataProtection-Keys/probe.xml .verification/probe.log Documents/probe.pdf probe.bacpac
   ```

3. Stage từng đường dẫn đã được duyệt. Ví dụ sau chỉ dành cho hai file đã đối chiếu ở đúng vị trí. Sau đó kiểm tra diff và xác nhận staged changes nằm trong phạm vi bàn giao. Xem diff nội bộ và giữ giá trị bí mật ngoài ảnh chụp, log dùng chung và PR.

   ```powershell
   git add -- PollSurvey.Api/PollSurvey.Api.csproj docs/openapi.json
   git diff --cached --name-status
   git diff --cached --stat
   git diff --cached --check
   git diff --cached -- PollSurvey.Api/PollSurvey.Api.csproj docs/openapi.json
   ```

4. Tại clone đã ghép, chạy các lệnh kiểm tra bên dưới với đường dẫn solution cuối cùng và database test cô lập. Đối chiếu riêng `/openapi/v1.json` trong Development nếu nhóm đổi hợp đồng. [Chi tiết QA backend](final-backend-review.md)

   ```powershell
   dotnet tool restore
   dotnet restore PollSurveyBuilder.slnx
   dotnet build PollSurveyBuilder.slnx --no-restore
   dotnet test --solution PollSurveyBuilder.slnx --no-build
   dotnet ef migrations has-pending-model-changes --project PollSurvey.Api -- --environment Development
   dotnet format PollSurveyBuilder.slnx --verify-no-changes --no-restore --severity warn
   ```

5. Sau khi review staged diff và kiểm chứng đạt, dùng lệnh sau khi được duyệt commit.

   ```powershell
   git commit -m "Hand over PollSurvey backend, tests, and documentation"
   ```

   Nếu nhóm chọn tách commit, đặt tiêu đề theo phạm vi thực tế của diff. Ví dụ `Import PollSurvey API and EF Core migrations`, `Add regression tests for the PollSurvey backend` và `Document PollSurvey API integration and deployment`. Giữ project và test chạy được ở các commit mà nhóm dùng để review.

   Khi đã được duyệt push vào remote và nhánh đích, chạy lệnh sau. Đưa bằng chứng build, test và hợp đồng vào PR, rồi để nhóm review trước khi merge.

   ```powershell
   git push -u origin handover/backend-phase-8
   ```

## Ranh giới với frontend và DevOps

- Frontend giữ quyền sở hữu SPA, ví dụ trong thư mục `frontend/` nếu nhóm chọn bố cục chung. Dùng route tương đối `/polls` và `/hubs/polls` qua cùng HTTPS origin. Các thay đổi chạm `PollSurvey.Api/`, migration hoặc hợp đồng API cần được review với người phụ trách backend. Kiểm chứng trên browser theo các luồng vote, kết quả trực tiếp, expiry, bốn loại câu hỏi và dashboard creator. [Bàn giao frontend](frontend-handover.md) · [Hợp đồng API](api-contract.md)
- Nhánh DevOps bổ sung Dockerfile multi-stage và `.dockerignore`, rồi đưa build, kiểm tra format/analyzer, unit tests và integration tests SQL Server vào GitHub Actions. Chọn registry, PaaS, SQL Server, secrets, key ring, HTTPS/WSS và cách chạy migration trước rollout. [Chuẩn bị triển khai](production-readiness.md)
- Sau khi có duyệt cho từng bước triển khai, xác minh image được build và đẩy, migration và health probes, HTTPS/WSS trên nền tảng đích và luồng SPA hoàn chỉnh. Khi URL live đã được kiểm chứng, cập nhật README và ma trận yêu cầu của repo nhóm. [Ma trận truy vết](requirements-traceability.md)

Có thể dùng pull request và check bắt buộc cho nhánh tích hợp theo quy ước của repo nhóm. Bối cảnh build Docker cần `.dockerignore` riêng để loại đầu ra, dữ liệu cục bộ và secret khi gửi source vào builder. [Review pull request trên GitHub](https://docs.github.com/en/pull-requests/reference/managing-and-standardizing-pull-requests) · [Docker build context](https://docs.docker.com/build/concepts/context/)
