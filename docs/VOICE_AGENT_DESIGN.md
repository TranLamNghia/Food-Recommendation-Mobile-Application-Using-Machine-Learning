# Trợ lý câu lệnh: thiết kế và kết quả PoC

Cập nhật 23/12/2026. Hợp đồng API nằm ở mục 7.12 của
`docs/API_SPECIFICATION.md`; tài liệu này ghi lý do và số đo.

**Phạm vi:** ba hàm `get_recent_meals`, `rate_food`, `get_recommendations`.

- **Giai đoạn 1:** `POST /api/v1/ai/text-command`.
- **Giai đoạn 2:** `POST /api/v1/ai/voice-command` và nút giữ để nói trong app.

## 1. Luồng xử lý

1. Máy chủ đọc nhật ký 7 ngày và thực đơn hôm nay, hôm qua, rồi đánh số
   `m1`, `m2`… cho từng món. Gemini chỉ thấy các số này, không thấy id thật.
2. Gemini được gọi **một lần** và trả về tên hàm cùng tham số. Với giọng nói,
   có thêm một lần gọi trước đó để đổi audio thành text; từ đây trở đi hai
   đường dùng chung mã.
3. Máy chủ kiểm tra tham số rồi gọi use case sẵn có.
4. Câu trả lời do máy chủ viết từ kết quả thật. Lời của Gemini không bao giờ
   hiện ra.

Không gửi cho Gemini: hồ sơ sức khỏe, bệnh lý, email, id trong CSDL.

## 2. Đánh giá món chưa có trong nhật ký

| Tình huống | Kết quả |
|---|---|
| Món có trong nhật ký | Ghi đánh giá ngay |
| Món chỉ có trong thực đơn | `confirmation_required`, **chưa ghi gì** |
| Khớp nhiều món | `clarification_required` kèm danh sách |
| Không khớp món nào | `clarification_required` |
| Thiếu số sao, hoặc ngoài 1–5 | `clarification_required` |

`SetPlanItemStatus` chỉ chạy khi người dùng gửi lại mã xác nhận, tức là sau
khi họ bấm nút. Bước xác nhận không gọi Gemini.

**Tên món quyết định, không phải lựa chọn của model.** Trong PoC, với câu
"Đánh giá phở bốn sao" khi có cả Phở bò và Phở gà, `gemini-3.5-flash-lite` tự
chọn Phở bò. Đánh giá không rút lại được, nên máy chủ so lại tên: khớp nhiều
món thì hỏi, không khớp món nào thì từ chối.

**Câu không gọi tên món thì tính cả bữa.** Với "Trưa nay ăn ngon, cho bốn
sao" khi bữa trưa có hai món, model từng tự chọn một món. Vì vậy chỉ những chữ
có trong câu người dùng nói mới được tính là tên món; không có chữ nào thì mọi
món của bữa đó đều được đưa ra để hỏi lại.

## 3. Chống gửi trùng

- App tạo một `requestId` (UUID) cho **mỗi câu nói**, và gửi lại đúng mã đó
  khi retry.
- Khóa chính của đánh giá được tính từ `user + requestId`. Dòng thứ hai bị
  chính MySQL từ chối, nên đúng cả khi có nhiều instance. Không cần bảng mới.

| Trường hợp | `requestId` | Kết quả |
|---|---|---|
| Mạng lỗi, app gửi lại | Giữ nguyên | Trả kết quả cũ, `replayed: true` |
| Người dùng đổi ý | Mới | Thêm một dòng, đúng quy tắc 7.8.1 |

Khi đã có kết quả, máy chủ trả luôn mà không hỏi lại Gemini, vì Gemini có thể
đọc cùng một câu theo cách khác.

## 4. Mã xác nhận

- **Nội dung được ký:** hành động, user, `requestId`, dòng thực đơn, món, số
  sao, hạn dùng. Sửa bất kỳ phần nào thì chữ ký sai.
- **Thuật toán:** HMAC-SHA256. Khóa dẫn xuất (HKDF) từ khóa JWT, nên không
  thêm bí mật mới, và mã này không dùng thay `accessToken` được.
- **Hạn dùng:** 5 phút.
- **Đối chiếu khi dùng:** đúng người đang đăng nhập, dòng thực đơn còn đó,
  chưa bị thay và vẫn là món đó.
- **Chống replay:** không thu hồi mã, mà bảo đảm dùng lại là vô hại. Lần sau
  trả kết quả của lần đầu, kể cả khi mã đã hết hạn.
- **Bấm hai lần cùng lúc:** `food_diary` không có khóa duy nhất, nên bước này
  dùng khóa có tên của MySQL (`GET_LOCK`) để không ghi hai dòng nhật ký.

## 5. PoC audio

Script: `tools/smoke/poc_gemini_audio.py`. 32 câu, giọng tổng hợp vi-VN, bản
sạch và bản thêm nhiễu 10 dB. "Một lần" là audio → transcript và function call
trong cùng request. "Hai bước" là audio → text, rồi text → function call.

| Model | Audio | Số clip | Cách | WER | Đúng hàm | Đúng tham số |
|---|---|---|---|---|---|---|
| `gemini-3.5-flash-lite` | sạch | 29 | Một lần | 3,1% | 96,6% | **69,0%** |
| | | | Hai bước | 3,6% | 100% | **96,6%** |
| | nhiễu | 28 | Một lần | 3,2% | 89,3% | **75,0%** |
| | | | Hai bước | 4,2% | 100% | **92,9%** |
| `gemini-3.8-flash` | sạch | 31 | Một lần | 0% | 100% | 100% |
| | | | Hai bước | 0% | 100% | 100% |
| | nhiễu | 31 | Một lần | 1,2% | 100% | 100% |
| | | | Hai bước | 1,2% | 100% | 100% |

Nhận diện ý định, đo bằng một lời gọi riêng, đúng 100% ở cả hai model.
9 trên 128 lượt không có kết quả (7 lượt 429, 2 lượt quá 60 giây) và không
được tính vào bảng.

**Độ trễ**, đo riêng ở tải thấp với 12 clip mỗi model:

| Model | Một lần, trung vị | Một lần, lớn nhất | Hai bước, trung vị |
|---|---|---|---|
| `gemini-3.5-flash-lite` | 1,9 giây | 2,4 giây | 2,9–3,0 giây |
| `gemini-3.8-flash` | 3,8–4,2 giây | 16,3 giây | 7,2–8,0 giây |

**Câu lệnh dạng text**, đúng cách endpoint này hỏi model:

| Model | Đúng hàm | Đúng tham số | Trung vị | Lớn nhất |
|---|---|---|---|---|
| `gemini-3.5-flash-lite` | 96/96 | 92/96 | 1,4 giây | 25,7 giây |
| `gemini-3.8-flash` | 32/32 | 32/32 | 4,1 giây | 6,4 giây |

Bốn lần lệch của `flash-lite` đều là `meal_refs` rỗng nhưng `food_name` đúng,
trường hợp mà bước so tên ở mục 2 khớp lại được.

**Kết luận:** audio cộng Function Calling trong một request **chạy được**,
nhưng với `flash-lite` thì điền tham số kém. Đề xuất cho giai đoạn 2: hai
bước với `gemini-3.5-flash-lite`.

**Giới hạn của số đo:**

- Giọng tổng hợp, không có giọng vùng miền thật, không qua micro điện thoại.
  Trước khi chốt, cần chạy lại với bản ghi thật bằng `--audio-dir`.
- Bảng này chỉ thử WAV; `m4a` được thử ở mục 6.
- Mô tả của `food_name` đã được sửa một lần sau khi xem lỗi trên chính bộ câu
  này, nên điểm text có thể hơi lạc quan.

## 6. Giọng nói

**Đo qua backend thật** với `gemini-3.5-flash-lite`, 32 câu giọng tổng hợp
(`smoke_assistant.py --audio-dir`):

| Đầu vào | Đúng | Trung vị | Lớn nhất |
|---|---|---|---|
| WAV | 30/32 | 2,2 giây | 5,8 giây |
| M4A, ba lượt | 31/32, 31/32, 32/32 | 2,1–2,2 giây | 4,5–5,7 giây |

Một trong hai lỗi của WAV là lỗi chọn bừa món ở mục 2, đo trước khi sửa. Lỗi
còn lại, và cả hai lỗi của M4A, đều ở câu "Bữa phụ hôm nay có món nào": hoặc
nghe "phụ" thành "trưa", hoặc hiểu là hỏi nhật ký. Các lỗi này không ghi dữ
liệu.

- **App gửi WAV 16 kHz, giữ trong bộ nhớ.** Không có tệp tạm nên không để lại
  bản ghi trên máy; 30 giây chưa tới 1 MB.
- **Máy chủ không lưu audio** và không ghi câu nói vào log. Loại tệp được đọc
  từ các byte đầu, không tin phần khai báo của client.
- **Không nghe ra lời thì hỏi lại**, không gọi tới bước chọn hàm.
- **App hiện câu đã nghe được**, để người dùng nhận ra khi máy nghe nhầm.
- **Đang giữ nút thì kéo lên để hủy**, và tự gửi sau 30 giây.
- **Vertex trả `429`** khi thiếu năng lực chung, kể cả khi chỉ có một lệnh.
  Máy chủ thử lại một lần sau 1 giây, trong cùng hạn 8 giây.

## 7. Cấu hình

| Biến môi trường | Mặc định | Ghi chú |
|---|---|---|
| `AI_MODEL` | `Assistant:Model` trong `backend/Api/appsettings.json` | Đổi model không cần build lại |
| `AI_TRANSCRIPTION_MODEL` | giống `AI_MODEL` | Model đổi audio thành text |
| `AI_PROJECT` | không có | Thiếu thì endpoint trả `503 AI_UNAVAILABLE` |
| `AI_LOCATION` | `global` | |
| `AI_TIMEOUT_MS` | `8000` | Cho mỗi lần gọi Gemini. App chờ 20 giây với giọng nói |
| `AI_MAX_COMMANDS` | `0` | Số lệnh mỗi người trong một cửa sổ. **0 là không giới hạn** |
| `AI_WINDOW_MINUTES` | `60` | Độ dài cửa sổ |

Xác thực bằng Application Default Credentials, không có tệp khóa. Trên máy cá
nhân: `gcloud auth application-default login` bằng tài khoản có quyền trên
project.

## 8. Việc còn mở

- **PHẢI LÀM TRƯỚC KHI DEPLOY: đặt giới hạn lượt dùng.** Khung đã có, trả
  `429 RATE_LIMITED` khi hết lượt, nhưng đang để `0` (không giới hạn) cho giai
  đoạn phát triển. Chỉ lượt gọi Gemini bị đếm; xác nhận và gửi lại yêu cầu đã
  hoàn tất thì không. Bộ đếm nằm trong bộ nhớ: mỗi instance đếm riêng và khởi
  động lại là về 0. Cần giới hạn chặt thì thay lớp `AssistantQuota`.
- **Giọng thật:** mới thử giọng tổng hợp.
- **Độ trễ đuôi:** thỉnh thoảng Gemini trả lời lâu hơn 8 giây, khi đó người
  dùng nhận 503 và có thể gửi lại an toàn.
