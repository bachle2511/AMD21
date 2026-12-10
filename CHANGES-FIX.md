# Bản sửa sau kiểm tra thực tế (PollPulse Phase 9)

Bản gốc được sao lưu trước khi sửa: `PollPulse-Phase9-Local.ORIGINAL.zip`. Diff đầy đủ: `changes.diff`.

## File đã sửa

| File | Thay đổi |
|---|---|
| `backend/PollSurvey.Api/Contracts/Polls/FrontendPollDtos.cs` | `FrontendPollDetail.Options` là mảng chuỗi `["Alpha","Beta"]`, thêm `TotalVotes`; `FrontendAnalytics` thêm `TopOptionTimeline` (chuỗi phiếu/phút của lựa chọn dẫn đầu). Bỏ record `FrontendPollOption` không còn dùng. |
| `backend/PollSurvey.Api/Controllers/FrontendPollsController.cs` | `GET /api/polls/{code}` trả options dạng chuỗi theo thứ tự index và `totalVotes`. |
| `backend/tests/PollSurvey.IntegrationTests/FrontendCompatibilityTests.cs` | +5 test: kiểu và nội dung `options` cho 4 loại poll, index ↔ phiếu, `totalVotes`, `topOptionTimeline`. |
| `backend/API_CONTRACT.md` | Viết lại theo hợp đồng `/api/polls` mà PollPulse đang dùng. |
| `frontend/eslint.config.js`, `frontend/package.json` | Thêm `eslint-plugin-react` (`jsx-uses-vars`, `jsx-uses-react`) → hết 42 lỗi lint báo nhầm. Thêm `package-lock.json`. |
| `frontend/src/pages/ResultsPage.jsx` | SignalR tự kết nối lại (0s, 2s, 5s, 10s, 30s), badge Live / Reconnecting / Offline, sau khi kết nối lại thì `JoinPoll` và tải lại snapshot. Thêm biểu đồ **Top Option Trend**, tiêu đề **Votes Over Time**, hiển thị giờ địa phương trên trục. |
| `frontend/src/pages/CreatePollPage.jsx` | Tùy chọn Q&A hiển thị nhưng bị vô hiệu kèm "(coming soon)" vì backend chưa lưu Q&A. |
| `frontend/src/App.jsx` | Sửa chữ ở footer: ASP.NET Core 10 + SQL Server (trước ghi nhầm .NET 8 + PostgreSQL). |
| `.github/workflows/ci-cd.yml` | Thêm job `deploy` gọi Render Deploy Hook sau khi đẩy image lên GHCR. |

Giao diện, màu, font và bố cục giữ nguyên; không xóa chức năng nào đang chạy.

## Cấu hình deploy (một lần)

1. Đặt 2 package GHCR `pollpulse-api`, `pollpulse-frontend` ở chế độ Public (hoặc thêm registry credential trên Render).
2. Trên Render tạo 2 Web Service loại *Existing Image* trỏ tới hai image đó (API cần biến môi trường kết nối SQL Server).
3. Lấy Deploy Hook URL của từng service, thêm vào GitHub → Settings → Secrets → Actions:
   `RENDER_API_DEPLOY_HOOK`, `RENDER_FRONTEND_DEPLOY_HOOK`.
