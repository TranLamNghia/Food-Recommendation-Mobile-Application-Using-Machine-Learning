# Trợ lý giọng nói — danh sách function

Bản nháp để chốt phạm vi. Mỗi function là một việc model được phép gọi;
dưới mỗi việc ghi endpoint REST nó dựa vào.

Quy ước cột **Ghi**: `—` chỉ đọc · `✔` có ghi vào CSDL · `✔✔` ghi và
**bắt buộc xác nhận** trước khi ghi.

---

## A · Đang có trước lần này (3)

| Function | Tham số | Endpoint dựa vào | Ghi |
|---|---|---|---|
| `get_recent_meals` | `from_date` `to_date` `meal_type` | `GET /food-diary` | — |
| `get_recommendations` | `date` `meal_type` | `GET /meal-plans` | — |
| `rate_food` | `meal_refs`\* `food_name` `rating` | `POST /feedbacks` | ✔✔ |

---

## B · Thêm lần này (2) — ĐÃ LÀM

Xong ngày 01/01/2027. `meal_type` thành **`meal_types`** (mảng) vì một câu
đánh dấu được nhiều bữa. Hoàn tác tách thành function RIÊNG chứ không phải
một cờ: hai việc ghi vào hai chỗ khác nhau — đánh dấu đi qua
`SetPlanItemStatus`, còn hoàn tác **không thể**, vì
`MealItemStatus.ClientSettable` là `[kept, eaten, skipped]` và từ chối
`suggested`. Trả món về thực đơn là việc của `DeleteDiaryEntry`: xoá dòng
nhật ký rồi tự đặt lại trạng thái.

| Function | Tham số | Endpoint dựa vào | Ghi |
|---|---|---|---|
| `mark_meal_eaten` | `meal_types`\* `date` | `PATCH /meal-plan-items/{id}/status` | ✔✔ |
| `unmark_meal` | `meal_types`\* `date` | `DELETE /food-diary/{id}` | ✔✔ |

**Hướng rộng:** một câu đánh dấu **cả bữa**. `"đánh dấu sáng và trưa đã ăn"`
→ một lần hỏi, liệt kê đủ món, một lần xác nhận.

Chốt những điểm sau:

- Nhận **nhiều bữa** trong một câu, hay mỗi lần một bữa? -> Nhiều
- Chỉ đánh dấu món đang `suggested`; bỏ qua món đã `eaten` hoặc `skipped`. -> Đúng
- `date` vắng nghĩa là hôm nay. Có cho đánh dấu ngày quá khứ không? -> Không đánh dấu đã ăn cho các ngày KHÁC ngày hôm nay. Không đề cập ngày nào hiểu là ngày hôm nay
- Xác nhận phải **đọc tên từng món** sẽ ghi, không nói chung chung. -> 
- Bữa không có món nào để đánh dấu → trả lời gì? Cứ trả lời không có món ăn nào để đánh giá
- `PATCH … status=eaten` tự ghi `food_diary` trong cùng request (§7.6.6),
  nên không gọi `POST /food-diary` riêng.
- Hoàn tác: nói `"bỏ đánh dấu bữa sáng"` có nằm trong phạm vi lần này không? -> Có, chẳng phải ở trang nhật ký tôi có thể hoàn tác món ăn hay sao

---

## C · Có thể thêm sau — chưa làm

Liệt kê để bạn gạch bỏ hoặc kéo lên mục B.

| Function | Endpoint sẵn có | Ghi | Ghi chú |
|---|---|---|---|
| `detail_food` | `GET /foods/{id}` | — | chỉ trả response "Đây có phải là món ... bạn tìm + mở trang chi tiết món ăn đó |
| `skip_meal` | `PATCH /meal-plan-items/{id}/status` | ✔✔ | "bữa tối nay tôi ăn ngoài" |
| `log_food` | `POST /food-diary` | ✔✔ | ăn món ngoài thực đơn |
| `undo_last_meal` | `DELETE /food-diary/{id}` | ✔✔ | "bỏ cái vừa đánh dấu" |
| `replace_dish` | `PUT /meal-plan-items/{id}/replace` | ✔✔ | cần chọn trong danh sách |
| `regenerate_meal` | `POST /meal-plans` | ✔✔ | dựng lại một bữa |
| `log_weight` | `POST /body-logs` | ✔ | "hôm nay tôi 68 cân" |
| `get_day_summary` | `GET /food-diary/summary` | — | "hôm nay tôi ăn bao nhiêu calo" |
| `get_progress` | `GET /stats/progress` | — | "tháng này tôi thế nào" |
| `search_food` | `GET /foods` | — | "phở bò bao nhiêu calo" |
| `block_food` | `PUT /foods/{id}/mark` | ✔✔ | "đừng gợi ý món này nữa" |
| `save_food` | ` | ✔✔ | "lưu món ăn này, nó chính xác là PUT /foods/{id}/mark đã có đấy" |

---

## D · Không đưa vào trợ lý

| Việc | Lý do |
|---|---|
| Đổi mật khẩu, xoá tài khoản | giọng nói không xác thực được người nói |
| Khai bệnh lý, dị ứng | sai một từ là đổi bộ lọc an toàn |
| Sửa hồ sơ (cân nặng mục tiêu, mức vận động) | đổi Bước 1, nên để màn hình có xem lại |
| Mọi endpoint `/admin/*` | khác vai trò, khác thiết bị |

## E · Tương tác giao diện
1. Đổi nút bấm ghi âm thành bong bóng chat cho phép kéo thả, nằm ngay ngắn ở 2 bên trái phải màn hình, không được nằm trên - dưới hay giữa màn hình. Response trả lời như tin nhắn zalo hay message, nằm ở bên cạnh bong bóng chat.
2. Nếu có thể tôi muốn tính năng nâng cao cho phép chuyển sang giao diện tương ứng đã làm, chẳng hạn đánh giá sẽ qua đúng giao diện đánh giá đã thực hiện; đánh dấu đã ăn thì ở đúng mục thực đơn ngay món đã ăn; xem hạn mức ngày thì nhảy ngay tới thực đơn của họ; chi tiết món ăn thì mở ngay tới trang chi tiết

### E.1 — BỎ HẲN

Người dùng chốt bỏ ngày 01/01/2027. Nút ghi âm ở GIỮA THANH ĐIỀU HƯỚNG là
thiết kế cuối cùng, không còn là phương án tạm.

Lý do: cử chỉ kéo đụng độ với giữ-để-nói. Cùng một ngón tay đè xuống rồi di
chuyển đang mang nghĩa "kéo lên để hủy", nên bong bóng kéo thả được sẽ làm
một cử chỉ mang hai nghĩa — mà đoán sai nghĩa ở đây là mất câu vừa nói.

Không viết mã cho mục này. Nếu sau này làm lại thì phải tách hai cử chỉ ra
trước — kéo bằng một thanh cầm riêng, hoặc đổi giữ-để-nói sang chạm-để-bắt-đầu
— chứ không phải vẽ lại bong bóng.

### E.2 — đã làm

Nối theo hướng **người dùng tự bấm**, không tự nhảy: sheet hiện câu nghe
được, việc đã làm, rồi một nút dẫn đi. Lý do nằm ở đầu vào là giọng nói — một
câu bị nghe sai mà tự nhảy màn thì người dùng bị kéo tới nơi họ không định
tới, trước cả khi kịp đọc xem nó nghe thành gì.

Phần lớn đã có sẵn trong câu trả lời của §7.12: `intent`,
`rating.foodId`, `recommendations.date`. Thiếu đúng một thứ — **ngày của
bữa** — và phần dưới nói vì sao nó làm hỏng đúng đường hay đi nhất.

| Việc | Đích | Trạng thái |
|---|---|---|
| `rate_food` | tab Nhật ký, đúng ngày, **cuộn tới và làm nổi** đúng dòng món | ✔ |
| `get_recommendations` | tab Thực đơn, đúng ngày (thẻ hạn mức ngày nằm trên màn đó) | ✔ |
| `get_recent_meals` | — | cố ý không nối: nó trả về một **khoảng** ngày, mà nhật ký mở đúng một ngày; chọn bừa một ngày trong khoảng là đoán hộ người dùng |
| `mark_meal_eaten` | tab Thực đơn, đúng ngày; **cuộn tới và làm nổi** đúng món khi câu lệnh đổi đúng MỘT món | ✔ |
| `unmark_meal` | như trên | ✔ |
| `detail_food` | trang chi tiết món | chờ function (mục C) |

#### Ngày của bữa — chỗ từng hỏng

Nhật ký mở **đúng một ngày một lúc**, nên nút "Mở nhật ký" cần cả món lẫn
ngày. Ban đầu ngày chỉ tồn tại ở **bước xác nhận**: `rating` mang `foodId`
nhưng không mang ngày, chỉ `confirmation` mới mang cả hai. Thành ra:

- Món **mới được lên thực đơn** → phải xác nhận "đã ăn chưa" → có ngày →
  có nút.
- Món **đã nằm trong nhật ký** → chấm sao xong ngay, không xác nhận gì →
  không có ngày → **không có nút nào cả**.

Mà đường thứ hai là đường phổ biến hơn: người ta đánh giá món họ đã ăn.
Test widget cũ chỉ phủ đường có xác nhận nên không ai thấy.

Sửa bằng cách cho chính câu trả lời mang ngày: `rating.date` là **ngày của
bữa**, không phải ngày chấm sao (`rating.createdAt`) — "tối qua ăn phở ngon,
bốn sao" ghi hôm nay nhưng thuộc về hôm qua. Backend biết nó từ
`MealReference.Date`; đường xác nhận dẫn nó qua chính cái token đã ký, vì đó là
bữa người dùng đồng ý.

Một ngoại lệ còn lại, cố ý: câu trả lời **phát lại** không mang ngày. Nó được
trả lời từ dòng đánh giá đã lưu — biết món, không biết bữa — và trước cả lúc
đọc tuần nhật ký; thêm một truy vấn vào mọi lần thử lại chỉ để có nút tắt thì
không đáng. Sheet bù bằng ngày của bước xác nhận nó vẫn đang giữ, và đó chính
là lần thử lại thực sự xảy ra: ngay sau khi bấm xác nhận.

Mã: `data/models/assistant_destination.dart` (phép ánh xạ),
`core/widgets/focus_flash.dart` (làm nổi), cộng chỗ nhận ở `home_shell.dart`,
`diary_screen.dart`, `daily_plan_screen.dart`. Phía backend:
`AssistantRatingDto.Date` và `EatenRatingConfirmation.Date`.

Test: 15 test widget/đơn vị phía app, 6 test backend — trong đó ba test
khẳng định `intent` cho từng function, trước đây không test nào canh nó dù
app chỉ dựa vào mỗi nó để biết đi đâu.


---

## Ràng buộc chung

- Mỗi function phải **đọc được từ một câu tiếng Việt tự nhiên**, không bắt
  người dùng nhớ cú pháp.
- Mọi function có ghi đều đi qua cơ chế xác nhận hai bước đã có
  (`ConfirmationRequired` → `POST /ai/text-command` với `confirmationToken`).
- Model **không** nhận id; nó nói tên món hoặc tên bữa, backend tự tra.
- Giới hạn `AI_MAX_COMMANDS` (đang 30/giờ/người) tính theo **lệnh**, nên
  một câu đánh dấu cả bữa chỉ tốn một lượt.
