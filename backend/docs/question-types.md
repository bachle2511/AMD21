# Các loại câu hỏi Phase 5

## Chọn loại câu hỏi và gửi dữ liệu

| `questionType` | Form tạo | Cách trả lời | Kết quả công khai |
|---|---|---|---|
| `singleChoice` | Hiện 2–6 ô nhập lựa chọn. Đây là mặc định khi bỏ trường `questionType`. | Gửi một `optionNumber` tới `/vote`. | Hiện số phiếu và tỷ lệ theo đúng thứ tự các lựa chọn. |
| `yesNo` | Ẩn ô lựa chọn. Server tạo `Yes` số 1 và `No` số 2. | Dùng hai nút, gửi `1` hoặc `2` tới `/vote`. | Hiện số phiếu và tỷ lệ của Yes và No. |
| `rating` | Ẩn ô lựa chọn. Server tạo đúng năm mức từ 1 đến 5. | Hiện năm sao, gửi số sao tới `/vote`. | Hiện phân bố cả năm mức và `averageRating`. Dùng trạng thái chưa có điểm khi giá trị là `null`. |
| `openText` | Ẩn ô lựa chọn. `options` trong kết quả là mảng rỗng. | Hiện textarea và bộ đếm 1000 ký tự. Gửi `answer` tới `/responses`. | Hiện `responseCount`. `totalVotes` bằng 0. |

Luôn mở poll bằng `GET /polls/{code}` để lấy kiểu câu hỏi và cookie voter. API chấp nhận tên kiểu đúng chữ hoa thường như bảng. Với `yesNo`, `rating` và `openText`, gửi `options: null` hoặc bỏ trường. Một mảng tự gửi, kể cả `[]`, bị từ chối. `expiresAtUtc` tùy chọn dùng được cho mọi loại. [Hợp đồng API](api-contract.md)

## Ví dụ JSON

Các kết quả dưới đây trích những trường riêng theo loại. Kết quả đầy đủ còn có `code`, revision và các trường vòng đời mô tả trong hợp đồng API.

### singleChoice

Tạo với `POST /polls`, rồi vote bằng `POST /polls/{code}/vote`.

```json
{"question":"Which day?","options":["Friday","Saturday"]}
```

```json
{"optionNumber":1}
```

```json
{"questionType":"singleChoice","totalVotes":1,"options":[{"optionNumber":1,"label":"Friday","votes":1,"percentage":100},{"optionNumber":2,"label":"Saturday","votes":0,"percentage":0}],"averageRating":null}
```

### yesNo

```json
{"question":"Ship this feature?","questionType":"yesNo"}
```

```json
{"optionNumber":2}
```

```json
{"questionType":"yesNo","totalVotes":1,"options":[{"optionNumber":1,"label":"Yes","votes":0,"percentage":0},{"optionNumber":2,"label":"No","votes":1,"percentage":100}],"averageRating":null}
```

### rating

```json
{"question":"Rate the demo","questionType":"rating"}
```

```json
{"optionNumber":3}
```

Nếu ba phiên độc lập chọn 1, 3, 5 thì trung bình có trọng số bằng 3. API làm tròn trung bình và tỷ lệ đến hai chữ số thập phân. Tổng các tỷ lệ đã làm tròn có thể khác 100 một chút.

```json
{
  "questionType":"rating","totalVotes":3,"averageRating":3,
  "options":[
    {"optionNumber":1,"label":"1","votes":1,"percentage":33.33},
    {"optionNumber":2,"label":"2","votes":0,"percentage":0},
    {"optionNumber":3,"label":"3","votes":1,"percentage":33.33},
    {"optionNumber":4,"label":"4","votes":0,"percentage":0},
    {"optionNumber":5,"label":"5","votes":1,"percentage":33.33}
  ]
}
```

### openText

Tạo bằng `POST /polls`. Gửi phản hồi qua `POST /polls/{code}/responses` và nhận `204` nếu thành công.

```json
{"question":"What could we improve?","questionType":"openText"}
```

```json
{"answer":"Add a dark mode."}
```

Kết quả công khai sau một phản hồi, qua REST hoặc `ResultsUpdated`.

```json
{"questionType":"openText","totalVotes":0,"options":[],"averageRating":null,"responseCount":1}
```

Ví dụ trang riêng từ `GET /polls/{code}/responses?limit=20` với cookie creator.

```json
{"items":[{"id":25,"answer":"Add a dark mode.","submittedAtUtc":"2030-06-01T08:15:00Z"}],"nextCursor":null}
```

## Phân trang, vòng đời và trạng thái trực tiếp

- Trên trang riêng của creator, dùng đúng mã poll chuẩn hóa và gửi cookie cùng HTTPS origin. Dùng `limit` từ 1 đến 100. Nối thêm `items` khi tải trang mới. Gửi `nextCursor` làm `after` cho lần sau và ẩn nút tải thêm khi giá trị là `null`. Dùng nội suy văn bản mặc định của React hoặc Vue để hiển thị câu trả lời.
- Với textarea, kiểm tra `answer.trim().length` trong phạm vi 1–1000 trước khi gửi. Server tự kiểm tra lại giới hạn và một phản hồi mỗi cookie phiên. Cookie bị xóa hoặc thiết bị khác sẽ có phiên mới. Nếu nhận `409 duplicate_response`, báo người dùng rằng phiên hiện tại đã trả lời.
- Dùng `questionType`, `revision` và trường kết quả tương ứng trong `ResultsUpdated`. Với open-text, chỉ cập nhật bộ đếm từ event. Creator tải nội dung theo nhu cầu bằng REST riêng. Cookie, hash và nội dung phản hồi nằm ngoài payload công khai.
- Khi countdown về 0 hoặc nhận `409 poll_closed`, đọc lại results. Khi nhận `status: "closed"`, khóa input, hiện banner cuối với lý do `manual` hoặc `expired`, rồi hiển thị kết quả theo loại. Sau reconnect, join lại nhóm rồi đọc snapshot REST. [Countdown và expiry](poll-expiry.md) · [Kết nối SignalR](signalr-integration.md)

`Polls.QuestionType` lưu enum hiện có. Các poll có lựa chọn dùng `PollOptions` và `Votes`. Open-text dùng `OpenTextResponses` và unique index theo poll cùng hash phiên. Cả hai đường ghi dùng chung khóa hàng poll, tăng revision trong transaction và phát snapshot sau commit. [Schema và khóa SQL Server](database-design.md)

## Analytics theo loại câu hỏi

Trang quản lý của creator dùng `GET /polls/{code}/analytics` cho `singleChoice`, `yesNo` và `rating`. Với rating, nhãn của lựa chọn dẫn đầu là mức sao từ 1 đến 5 được chọn nhiều nhất trong khoảng lọc. Trung bình rating tiếp tục đọc từ kết quả công khai. Với `openText`, hiển thị bộ đếm phản hồi và danh sách riêng của creator. API analytics trả `409 question_type_mismatch` cho loại này. [Tích hợp và công thức dashboard](analytics-dashboard.md)

## Kiểm thử trong Visual Studio

1. Chạy LocalDB, mở solution, chọn `PollSurvey.Api` và khởi động profile **https**. Dùng [PollSurvey.Api.http](../PollSurvey.Api/PollSurvey.Api.http) để tạo và mở từng loại poll.
2. Thử yes/no với hai phiên voter. Thử rating với ba phiên gửi 1, 3 và 5, kiểm tra phân bố và `averageRating: 3`. Mỗi lần dùng phiên mới, mở poll để nhận cookie trước.
3. Với open-text, dùng hai client SignalR theo dõi cùng poll. Gửi văn bản bằng cookie voter, kiểm tra `204` và `responseCount: 1` trên cả hai client. Gửi lại để thấy `409`. Kiểm tra `GET /responses` với cookie creator và với một phiên không có cookie creator để thấy `200` và `401`.
4. Đóng poll hoặc đặt hạn ngắn, xác nhận câu trả lời sau đó bị từ chối và nội dung đã lưu vẫn đọc được với quyền creator. Chạy `dotnet test --solution PollSurveyBuilder.slnx` để chạy unit và integration tests. Kiểm thử tích hợp dùng database SQL Server LocalDB riêng.
