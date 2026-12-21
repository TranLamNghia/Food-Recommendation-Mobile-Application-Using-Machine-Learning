# Chỗ mã nguồn khác `docs/` — danh sách để sửa tài liệu một lượt

Viết ngày 2026-11-22, sau ba nhánh `feature/survey-and-plan-api`,
`feature/meal-regen-and-filter` và `feature/diary-and-feedback`
(commit `c657133`..`47c0df5`). Cập nhật 2026-11-28 cho nhánh
`feature/app-catalogue-and-survey` (..`c04f364`) — mục 2, mục 5 và
§7.7.5 có thêm dòng.
Cập nhật 2026-12-06 cho nhánh `feat/admin-endpoints` (`5ddc1b7`..`1293b10`) —
mục 1, mục 2, mục 3 và mục 10.
Cập nhật 2026-12-07 cho nhánh `fix/feature-scale-and-app-metrics` —
§7.6 đã đóng, §7 có thêm mục 10, mục 10 đổi số đo.
Cập nhật 2026-12-07 cho nhánh `test/app-server-plan-and-diary` —
§7 có thêm mục 12 → 14, mục 10 thêm ba dòng, §8 thêm một dòng.
Cập nhật 2026-12-07 (tiếp) — §7 có thêm mục 15, 16 và 17.
Cập nhật 2026-12-08 cho nhánh `feat/admin-screens` — mục 5 thêm `role`,
mục 7 thêm mục 18.

`docs/` là tài liệu báo cáo và **không bị mã nguồn sửa**. File này gom lại mọi
chỗ mã đã đi khác đặc tả, kèm lý do, để sửa tài liệu một lần thay vì sửa rải
rác. Viết bằng tiếng Việt vì phần cần sửa là văn bản tiếng Việt.

Mỗi dòng đều đã kiểm chứng trên mã đang chạy, không phải dự định.

---

## 1. Số endpoint — sửa mục §6

| | Tài liệu | Thực tế |
|---|---|---|
| Công khai | 43 | **50 đã xây**, trong đó **7 không có trong bảng §6** → 43/43 của bảng đã xong |
| Nội bộ (ML) | 4 | **10** |

**Bảng §6 không còn thiếu endpoint nào.** Quên / đặt lại / đổi mật khẩu
(§7.1.5 – §7.1.7) xong ở `feature/password-flows`; thống kê (§7.9.1) và ghi
cân nặng (§7.10.1) xong ở `feature/statistics-and-weight`; thêm món riêng
(§7.5.3) xong ở `feature/custom-dish`; bốn màn quản trị (8 endpoint, §7.11)
xong ở `feat/admin-endpoints`.

---

## 2. Endpoint thêm mới, chưa có trong §6

| Endpoint | Thuộc mục | Vì sao có |
|---|---|---|
| `POST /onboarding/candidates/count` | §7.4 | Màn **lọc dần** — đếm số món còn lại sau mỗi câu trả lời, để chắc chắn 30 thẻ vuốt đều thỏa mọi điều kiện. Chỉ lọc theo **ràng buộc cứng** (dị ứng · chế độ ăn · bệnh lý); mục tiêu tăng/giảm cân **không** lọc món. |
| `POST /meal-plans/{id}/meals/{mealType}` | §7.6 | Sinh lại **một bữa** bên trong thực đơn đã có. Đây là thứ `mealTypes` của §7.6.2 muốn, nhưng phải là endpoint riêng — xem mục 4 dưới. |
| `PUT /auth/me` | §7.1 | Đổi tên hiển thị. Đặc tả không có endpoint nào sửa thông tin tài khoản, mà app có một màn làm việc đó. Trường `phone` đã **bỏ** — hai app mẫu không hỏi số điện thoại. |
| `PUT /foods/{id}/mark` | §7.5 | Dấu trang món, và "không gợi ý món này nữa". §7.8.1 **cố ý** từ chối đánh giá món chưa từng có trong thực đơn **và** chưa từng ăn, nên không bảng nào trong đặc tả nhận được **ý kiến về món chưa ăn**. Đổi `kind` sang `null` là cách tắt cả hai. |
| `POST /admin/foods` | §7.11 | Thêm món vào **danh mục chung**. §7.5.3 chỉ có món riêng của người dùng, còn §7.11 chỉ cho **sửa** món đã có — nên không có đường nào để quản trị viên thêm món mới. `imageUrl` buộc phải `https://` (`Http/HttpsUrlAttribute.cs`): bản phát hành Android chặn cleartext, nên một URL `http://` sẽ **im lặng không hiện ảnh** chứ không báo lỗi. |
| `POST /admin/models/dataset` | §7.11 | Dựng tập huấn luyện mới. Có để lịch huấn luyện lại gọi được bằng **token quản trị**, thay vì phải phát khóa service account — nhờ vậy dịch vụ ML vẫn đóng hẳn với Internet. |
| `POST /admin/models/train` | §7.11 | Huấn luyện trên một tập đã dựng. Dùng **chung khóa** `TrainingRegistry` với `/dataset`, nên hai lệnh không thể chạy chồng nhau. Mô hình sinh ra để `is_active = 0`; kích hoạt là thao tác tay riêng. |

Sáu endpoint nội bộ thêm so với I1–I4 của §6:

| Endpoint | Việc |
|---|---|
| `POST /plan` | Toàn bộ Bước 1→4, sinh thực đơn một ngày |
| `POST /survey-deck` | Chọn bộ 30 thẻ cho khảo sát khẩu vị |
| `POST /candidates/count` | Đếm món còn lại cho màn lọc dần |
| `POST /foods/safety` | Kết luận an toàn + lý do loại, cho §7.5.1 và §7.5.2 |
| `POST /condition-rules/preview` | Thử một quy tắc bệnh lý **chưa lưu**: áp nó vào danh mục trong một transaction rồi `ROLLBACK`, trả về số món còn lại theo từng vai trò và những vai trò bắt buộc đã cạn. Có vì `PUT /admin/condition-rules/{id}` (§7.11.8) phải đo trước khi lưu, và phép đo đó là ba câu SQL đọc `condition_rules` — đúng bộ lọc F1. Viết lại bằng C# sẽ là bản thứ hai của bộ lọc an toàn, bản không có gì đối chiếu, nên phép thử chạy bằng chính bộ lọc thật |
| `POST /daily-limits` | Ngưỡng **theo ngày** của một người trong một ngày, kèm đã dùng bao nhiêu. Có để backend **không** thành nơi thứ tư đọc `condition_rules`: `severity_min`, ranh giới cứng/mềm và luật thiếu số liệu đều đã cài trong `ml/steps/daily_limits.py`, bản thứ hai bằng C# sẽ là bản không có gì đối chiếu. Nó **không lọc và không từ chối gì** — ngưỡng theo ngày không loại được món nào, một món mặn vẫn được nếu cả ngày vẫn dưới vạch |

---

## 3. Mã lỗi — sửa danh mục §4

| Mã | Tình trạng | Dùng ở đâu |
|---|---|---|
| `ML_UNAVAILABLE` | **Đã thêm vào §4** (`503`) | `503` ở §7.5.1 · §7.5.2 khi ML service không trả lời. §7.6.2 thì vẫn suy giảm mềm sang `rule_based` như tài liệu nói, không đổi. |
| `VALIDATION_FAILED` ở mã `409` | §4 không có mã riêng cho bốn tình huống này | §7.6.2b bữa đã có món ăn rồi · §7.7.2 trùng `(ngày, bữa, món)` · §7.7.3 và §7.7.4 dòng đã bị khóa. Đều là **request đúng cú pháp, bị trạng thái tài nguyên từ chối**, nên `409` chứ không phải `400`, và có `details` nêu tên trường. |
| `SELF_LOCK_FORBIDDEN` | **Đã thêm vào §4** (`409`) | `409` ở `PATCH /admin/users/{id}` khi quản trị viên tự khóa tài khoản đang dùng. §7.11.4 đòi `409` nhưng không đặt tên mã, và không mã nào sẵn có vừa: đây không phải trùng lặp, không phải thiếu điều kiện tiên quyết, không phải dòng đã khóa. Cần mã riêng vì cách trang quản trị xử lý là riêng — giữ nguyên công tắc và nói ai khác làm được việc đó. |
| `BLOCK_WOULD_EMPTY_MEAL` | **Chưa có trong §4** — tính năng cũng chưa có | `409` ở `PUT /foods/{id}/mark` khi món bị chặn là món **cuối cùng** của một vai trò mà bữa nào đó bắt buộc phải có. Mã riêng chứ không dùng `RULE_TOO_RESTRICTIVE`: cùng một ngõ cụt nhưng cách gỡ khác nhau — cái này chọn món khác để chặn, cái kia khai báo lại bệnh lý. |

`NO_FEASIBLE_PLAN`, `FEEDBACK_NOT_ALLOWED`, `MEAL_PLAN_EXISTS`,
`RULE_TOO_RESTRICTIVE`, `ONBOARDING_INSUFFICIENT` đều đúng như §4 — không cần
sửa.

Còn lại trong mục này: `VALIDATION_FAILED` ở mã `409` (bốn tình huống trạng
thái tài nguyên) và `BLOCK_WOULD_EMPTY_MEAL` (tính năng chưa có, nên chưa
thêm vào §4).

---

## 4. Hành vi khác đặc tả

### §7.1.5 – §7.1.7 — mật khẩu

- **§7.1.5 không trả `429` khi một tài khoản xin quá 3 mã trong 15 phút.** Vẫn
  `202`, chỉ là không sinh mã và không gửi thư. Lý do: email lạ không sinh
  dòng nào để đếm, nên `429` theo tài khoản chỉ có thể xảy ra với email **đã
  đăng ký** — gửi bốn lần là biết địa chỉ nào có tài khoản, đúng thứ `202` sinh
  ra để giấu. `429 RATE_LIMITED` vẫn có, nhưng đến từ giới hạn **theo IP**
  (mặc định 30 lần / 15 phút cho mỗi endpoint, đổi qua
  `Auth:ForgotPerIpPerWindow` · `Auth:ResetPerIpPerWindow`), giống nhau với mọi
  địa chỉ — chính tầng mà ghi chú của §7.1.5 nói phải có.
- **Thư chứa mã, không chứa liên kết.** App chưa đăng ký deep link nên liên
  kết chỉ mở trình duyệt vào chỗ trống. Người dùng dán mã (43 ký tự base64url,
  32 byte ngẫu nhiên) vào màn "Đặt mật khẩu mới". Ví dụ `token` của §7.1.6 vẽ
  hình một UUID — cũng sai theo chính ghi chú §7.1.5.
- **Thư gửi từ hàng đợi nền**, không gửi trong request: gửi ngay thì email đã
  đăng ký trả lời chậm hơn một vòng SMTP, và đo thời gian là dò được địa chỉ.
- **Không có SMTP thì thư được ghi ra thư mục** `MAIL_OUTBOX_DIR` (mặc định
  `.mail-outbox/` ở gốc repo, đã gitignore). `tools/smoke/smoke_backend.py` đọc mã ở
  đó. Biến môi trường: `SMTP_HOST` · `SMTP_PORT` · `SMTP_USER` ·
  `SMTP_PASSWORD` · `SMTP_SSL` · `MAIL_FROM`.
- **Đặt lại hoặc đổi mật khẩu xong thì mọi mã còn sống của tài khoản cũng
  chết** (ghi `used_at`), không chỉ refresh token như tài liệu nói. Người bấm
  "gửi lại" rồi dùng mã thứ hai vẫn còn mã thứ nhất trong hộp thư thêm tối đa
  15 phút.
- **Tài khoản bị khóa không nhận mã**, và mã của nó nộp lên cũng trả
  `RESET_TOKEN_INVALID`: đặt lại mật khẩu không giúp đăng nhập được, nên thư
  nói khác là nói sai.
- **§7.1.7** trả `400 VALIDATION_FAILED` kèm `details[].field = "newPassword"`
  khi mật khẩu mới trùng mật khẩu cũ — đúng như bảng mã lỗi, ghi lại để rõ
  trường nào.

### §7.5.3 — thêm món riêng

- **Thêm trường `tagIds` (tùy chọn)** — chỉ nhận nhãn `allergen` / `diet`.
  Không có nó, món "canh tôm" do người dị ứng hải sản tự nhập không mang nhãn
  hải sản nào, và Bước 2 xếp nó vào thực đơn của chính họ. Nhãn `nutrition`
  hoặc id không có thật trả `400` nêu trường `tagIds`.
- **`proteinG` · `carbsG` · `fatG` bỏ trống thì lưu `0`**, vì ba cột đó
  `NOT NULL DEFAULT 0` trong lược đồ. Các chất còn lại bỏ trống lưu `NULL`
  đúng như ghi chú của §7.5.3.
- **Ràng buộc trên** (tài liệu chỉ ghi `> 0`): suất 1–5000 g, năng lượng
  tối đa 5000 kcal, các chất trong độ rộng cột `DECIMAL` — để số quá cỡ ra
  `400` nêu trường thay vì `500` từ MySQL.
- **Trùng tên so theo collation của cột** (`uq_owner_name`), tức không phân
  biệt hoa thường: "Bánh canh" và "BÁNH CANH" là một món.
- **Response `201` không chờ ML.** Món đã ghi xong khi hỏi F1; ML không trả lời
  thì vẫn `201` với `isSafeForUser: false` và không cảnh báo (cách đọc thận
  trọng), thay vì `503` — `503` sẽ khiến app gửi lại và nhận `409` cho chính
  món vừa tạo. Màn chi tiết hỏi lại khi mở.
- **`ownerId` có ở cả §7.5.2**, không chỉ ở response của §7.5.3: `null` với
  món danh mục chung.
- **Món riêng không tham gia dựng không gian đặc trưng.** `ml/core/features.py`
  tính min–max, danh sách nhóm món (one-hot) và trung vị điền số liệu thiếu
  **chỉ từ danh mục chung**. Trước đây `load_foods` nạp cả món riêng của mọi
  người vào cùng phép tính: một món 4000 kcal của một người sẽ kéo chiều năng
  lượng của mọi món, cho mọi người dùng; và một nhóm món chỉ món riêng dùng sẽ
  thêm một chiều vector, làm mô hình đang chạy lệch tên đặc trưng và mọi người
  rơi về chấm điểm nội dung mà không báo gì. Món riêng vẫn được mã hóa trong
  không gian đó (giá trị ngoài thang bị kẹp về [0, 1]). Kiểm ở
  `tools/check/check_ml.py` mục 16.

### §7.9.1 — thống kê tiến trình

- **Trung bình chỉ tính trên ngày có ghi nhật ký.** Ngày có thực đơn mà không
  ghi gì vẫn có mặt trong `series` (`loggedMeals: 0`, `caloriesConsumed: 0`)
  nhưng không kéo `avgCaloriesConsumed` xuống: đó là ngày quên ghi, không phải
  ngày nhịn ăn. Tài liệu không nói rõ.
- **`series` chỉ liệt kê ngày có thực đơn hoặc có nhật ký, và không bao giờ
  có ngày sau hôm nay** — kể cả khi `to` ở tương lai. Thực đơn đã sinh sẵn cho
  ngày mai nếu được tính sẽ là một ngày tuân thủ 0 %. `daysInRange` vẫn là
  `to − from + 1` như ví dụ.
- **`caloriesTarget` của một ngày** là ảnh chụp trong thực đơn ngày đó; không
  có thực đơn thì lấy hạn mức đang lưu trong hồ sơ — cùng quy tắc với §7.7.5,
  để hai màn nói một con số cho cùng một ngày. Không có cả hai thì `null`.
- **`compliancePct` gộp theo suất** (số suất được ăn / số suất gợi ý, đúng truy
  vấn Mục 8.4), không phải trung bình phần trăm của từng ngày. `null` khi ngày
  đó không có thực đơn.
- **`avgCalorieDeviationPct`** = `100 × (TB đã ăn − TB hạn mức) / TB hạn mức`
  trên các ngày có ghi và có hạn mức — khớp số trong ví dụ (2312,5 / 2573 →
  −10,1).
- **`groupBy=week`** theo tuần ISO (thứ Hai). `date` của tuần là ngày đầu của
  tuần **nằm trong khoảng**, không phải một thứ Hai ở ngoài `from`. Trong một
  tuần: kcal là trung bình các ngày có ghi, tuân thủ gộp theo suất,
  `loggedMeals` là tổng. `summary` giống hệt khi `groupBy=day`.
- `totalFeedbacks` đếm đánh giá có `created_at` rơi vào khoảng.
- `400 VALIDATION_FAILED` nêu tên trường cho: thiếu `from`/`to`, `to < from`,
  quá 365 ngày, `groupBy` khác `day`/`week`.

### §7.10.1 — ghi cân nặng

- **Hồ sơ chỉ theo khi đó là lần cân mới nhất.** Ghi bù một ngày cũ hơn lần
  cân gần nhất chỉ thêm điểm vào đường xu hướng; `health_profiles.weight_kg`
  giữ nguyên. Đọc đúng chữ thì ghi bù tuần trước sẽ đặt cân nặng **hiện tại**
  về số của tuần trước và kéo hạn mức ngày mai đi lùi. Response thêm trường
  **`profileUpdated`** để app biết.
- Khi hồ sơ theo, Bước 1 được tính lại và ba cột `bmr_kcal`, `tdee_kcal`,
  `daily_calories_target` được ghi lại — như `PUT /profile`.
- **`409 PROFILE_REQUIRED` khi chưa có hồ sơ** — chưa có trong bảng mã của
  §7.10.1. BMI trong response cần chiều cao, và chỉ hồ sơ có chiều cao.
- **`PUT /profile` (§7.2.2) cũng ghi một dòng `body_logs` cho hôm nay** bằng
  cân nặng trong form (giữ nguyên ghi chú nếu hôm nay đã có). Không có thì
  đường xu hướng của người mới bắt đầu trống trơn và cân nặng lúc đăng ký không
  nằm trên biểu đồ nào.
- `note` được cắt khoảng trắng; chuỗi rỗng lưu là `NULL`.

### §7.6.2 — `mealTypes`

Tài liệu: *"Chỉ sinh một số bữa. Mặc định cả bốn."*
Mã: nhận `mealTypes` **chỉ khi nêu đủ bốn bữa**; nêu một tập con thì `400` kèm
thông báo trỏ sang `POST /meal-plans/{id}/meals/{mealType}`.

Vì sao: `meal_plans` là **một dòng cho một ngày** (`uq_user_date`), và
`calorie_deviation_pct` là độ lệch so với hạn mức **cả ngày**. Một thực đơn
chứa đúng một bữa phụ 150 kcal sẽ ghi vào cột đó khoảng **−92 %** — đúng cột
Chương 3 đọc. Sinh lại một bữa phải xảy ra *bên trong* thực đơn của ngày để
ngày vẫn là đơn vị đo.

### §7.7.2 — thêm món vào nhật ký

- Thêm mã `409` khi đã có dòng cho cùng `(ngày, bữa, món)`. Truy vấn tỷ lệ tuân
  thủ ở §8.4 ghép đúng bốn cột đó, nên dòng thứ hai làm `compliancePct` đếm một
  bữa hai lần. **Ăn hai tô là khẩu phần, không phải hai dòng.**
- Món không có số liệu dinh dưỡng trả `404` kèm thông báo riêng (không quy đổi
  được khẩu phần ra gam).

### §7.7.3 — sửa dòng nhật ký

- Tài liệu ghi *"Body: giống 7.8.2"* — **lỗi đánh máy**, 7.8.2 là một `GET`.
  Ý là giống §7.7.2.
- Thân request hẹp lại: chỉ `mealType` và `servingSizeG` đổi được. `foodId` và
  `ateOn` **nhận nhưng phải khớp** với dòng đang sửa, để client gửi lại cả
  object vẫn chạy. Đổi món là mang đánh giá sang một món khác; đổi ngày là
  chuyển lần ăn sang ngày có thực đơn và hạn mức khác.
- Thêm mã `409` khi dòng đã bị khóa (mục dưới).

### §7.7.4 — xóa dòng nhật ký

Tài liệu: `DELETE` → `204`, xóa dòng.
Mã: **hai hành vi**, vẫn cùng trả `204`, phân biệt bằng `fromMealPlan`.

| Dòng | Việc xảy ra |
|---|---|
| Thuộc thực đơn (`fromMealPlan: true`) | **Hoàn tác**: xóa dòng nhật ký **và** đưa `meal_plan_items.status` từ `eaten` về `suggested`, món hiện lại trên màn thực đơn |
| Không thuộc thực đơn | Xóa dòng, vì không có gì để trả về |

Nguyên tắc: **chỉ xóa được cái chưa từng xảy ra** — bấm nhầm "đã ăn", hoặc
thêm nhầm món. Một bữa đã ăn thật không có đường xóa, chỉ có §7.7.3 sửa khẩu
phần.

Thêm mã `409`. Không thêm cột nào vào CSDL: `fromMealPlan` tính bằng ghép khóa
tự nhiên `(user_id, ate_on, meal_type, food_id)` qua `idx_compliance`, đúng
như §6.2 của `DATABASE_DESIGN.md` đã chọn.

### §7.7.3 · §7.7.4 — khóa khi đã đánh giá

Cả `PUT` và `DELETE` trả `409` khi dòng đã bị khóa. Luật chính xác:

> Một dòng bị khóa khi tồn tại một đánh giá cho món đó, tạo **lúc bằng hoặc
> sau** thời điểm dòng được ghi.

Không phải "đã chấm sao thì khóa". Cách thô có lỗ: chấm 5 sao món phở tuần
trước, tuần này ăn lại và bấm nhầm "đã ăn" → sẽ bị khóa luôn dòng hôm nay.
Luật theo mốc thời gian giữ dòng cũ (bằng chứng của đánh giá) mà vẫn cho hoàn
tác dòng mới.

Nó cũng giữ vế ② của §7.8.1 đúng vĩnh viễn: đánh giá chỉ ghi được khi đã có
dòng nhật ký, mà mọi dòng cũ hơn đánh giá đều bị nó khóa — nên không có chuỗi
thao tác nào để lại một đánh giá trọng số 1.0 mà không còn dòng nhật ký đỡ
phía sau.

Khóa cả `PUT` chứ không chỉ `DELETE`, vì nếu chỉ chặn xóa thì còn lối sau: chấm
5 sao món A rồi `PUT` dòng đó sang món B.

### §7.7.5 — tổng kết dinh dưỡng ngày

- `targets` **đọc** chứ không tính lại: lấy snapshot bốn cột `target_*` của
  `meal_plans` ngày đó; ngày không có thực đơn thì lấy `health_profiles`
  (`daily_calories_target` + ba cột `target_*_pct`, quy ra gam bằng hệ số
  Atwater đã có trong `NutritionTargets`). Tính lại Bước 1 sẽ là **bản thứ tư**
  của công thức, và sẽ trả lời một ngày quá khứ bằng cơ thể hôm nay.
- `409 PROFILE_REQUIRED` cũng dùng cho trường hợp có hồ sơ nhưng chưa có hạn
  mức năng lượng.
- `micronutrients` lấy danh sách **từ bảng `rda_reference`**, không hardcode —
  nạp thêm dòng là màn hình rộng ra, không sửa mã. Sắt và kẽm có nhiều dòng
  theo `qualifier` (sắt theo giá trị sinh học 10 / 15 %, kẽm theo mức hấp thu
  kém / vừa / tốt); màn hình đọc **mức giữa** của mỗi trục — `bioavail_10pct`
  và `absorb_medium` — vì app không biết khẩu phần thật của người dùng. Không
  quy đổi gì: mỗi con số hiện ra là con số sách in. Bốn
  chất đại lượng đã nằm ở `targets`/`consumed` nên không lặp lại ở đây.
- `remaining` **được phép âm**. Kẹp về 0 là che đúng thứ màn hình này tồn tại
  để cho thấy.
- `planCompliance.compliancePct` trả `null` khi ngày đó không có thực đơn; `0`
  sẽ có nghĩa là một thực đơn bị bỏ hoàn toàn. `suggestedItems` đếm **mọi** món
  của thực đơn, kể cả món đã bị thay — đúng như `COUNT(*)` của §8.4.
- Thêm `conditionLimits[]` — ngưỡng theo ngày của bệnh lý người này khai
  (natri ≤ 2 000 mg, purin ≤ 400 mg), và còn lại bao nhiêu. Đặt ở đây vì
  màn nói "hôm nay còn bao nhiêu natri" chính là màn nói "còn bao nhiêu
  năng lượng"; tách hai cái sang hai endpoint làm bức tranh an toàn của
  một ngày thành hai lượt gọi. Đọc từ ML service, không tính lại — xem
  `POST /daily-limits` ở mục 2.
- **`conditionLimits` = `null` khác `[]`.** Rỗng nghĩa là người này không có
  bệnh lý nào đặt ngưỡng theo ngày — phần lốn người dùng là vậy. `null`
  nghĩa là **không hỏi được** ML service, nên không ai biết. Vẽ `null`
  thành "không có gì phải lo" là nói với người tăng huyết áp rằng hôm nay
  họ không cần để ý. Và một dịch vụ chết **không** làm đổ cả ngày: phần
  còn lại của §7.7.5 là số học của chính backend trên `food_diary` và đúng
  dù ngưỡng có tới hay không; trả `503` cho cả ngày vì thiếu một con số
  sẽ lấy đi những con số không thiếu.
- `conditionLimits[].missingServings` đi kèm `remaining`, và nó biến
  `remaining` từ một **sự thật** thành một **chặn trên**: một ngày không biết
  purin của 20 món không phải một ngày dưới ngưỡng. Cũng vì vậy
  `comparator` phải đi theo: sàn (`gte`, chất xơ ≥ 25 g) và trần (`lte`)
  đều có trong `condition_rules`, coi tất cả là trần sẽ báo cái thứ nhất
  ngược.

---

## 5. Trường trong response — thêm, đổi tên

| Mục | Tài liệu | Thực tế | Vì sao |
|---|---|---|---|
| §7.5.2 `warnings[]` | `conditionCode` | **`conditionId`** | Bảng `conditions` **không có cột `code`** |
| §7.5.2 `warnings[]` | — | thêm **`missingData`** | Phân biệt "vượt ngưỡng" với "chưa đo được". F1 loại món vì *không* đo được purin; viết "Purin 0 mg vượt ngưỡng 150 mg" là sai hai lần |
| §7.5.2 `warnings[].message` | `"Natri 650 mg vượt ngưỡng 600 mg mỗi khẩu phần"` | thêm `" (Tăng huyết áp)"` ở cuối | Một món có thể vi phạm nhiều bệnh lý; câu phải tự nói nó thuộc bệnh nào |
| §7.5.2 `myFeedback` | `{rating, comment, createdAt}` | thêm **`id`** | Để app mở được đúng đánh giá đó |
| §7.7.1 `entries[]` | — | thêm **`editable`** | `false` khi dòng đã bị khóa. Chính §7.8.1 khuyên frontend **ẩn sẵn** nút thay vì để người dùng bấm rồi đọc lỗi; không có trường này thì app phải tự suy ra luật từ mốc thời gian mà nó không được cho |
| §7.7.1 `days[]` | — | chỉ chứa ngày **có dữ liệu** | Khoảng 90 ngày trống là 90 object rỗng; app vẫn dựng được tiêu đề ngày từ `date` |
| §7.7.1 `entries[].food` | `{id, name, imageUrl, categoryName, caloriesKcal}` | thêm **`dishRole`** | Dùng lại đúng `FoodBriefDto` của §7.6.1, hai màn hiện cùng một thẻ món |
| §7.5.1 `items[]` · §7.5.2 | — | thêm **`mark`** (`loved` · `blocked` · `null`) | Dấu trang món, và "không gợi ý món này nữa". Một trường **một giá trị** chứ không phải hai cờ, vì `user_food_marks` chỉ có một dòng cho mỗi (người, món): "để dành thử" và "đừng gợi ý nữa" loại trừ nhau |
| §7.5.1 `excludeUnsafe` · §7.5.2 `isSafeForUser` | "món F1 cho phép" | **"món ăn được"** — món bị người dùng chặn vẫn `true` và vẫn tìm thấy được | Bộ lọc F1 giờ trừ cả món bị chặn, nên nếu hai trường này đi theo F1 thì chặn một món sẽ làm nó **mất khỏi ô tìm kiếm** — mà màn duy nhất bỏ chặn được lại phải tìm ra nó mới vào được. Chặn là chuyện *được gợi ý*, không phải chuyện *an toàn* |
| §7.5.2 `warnings[]` | — | **không** chứa lý do `user_blocked` | `warnings` là cảnh báo y khoa, `isHard = true`. Trộn một lựa chọn sở thích vào đó khiến màn chi tiết nói ra một lý do sức khỏe mà hệ thống không có |
| §7.1.4 | `{id, email, displayName, avatarUrl, onboardingCompletedAt, hasHealthProfile, preferenceStage, createdAt}` | thêm **`role`** (`user` · `admin`) | Vai trò nằm trong claim của access token, mà client **không giải mã JWT**. Không có trường này thì một quản trị viên đã đăng nhập không phân biệt được với người dùng thường, và bốn màn §7.11 không có chỗ nào hiện ra. Nó **không cấp quyền gì**: mọi endpoint §7.11 đọc claim trong chính token qua `AdminOnlyAttribute`, nên app tự nhận là admin sẽ bị `403` ở request đầu. Mặc định `user` để máy chủ cũ không gửi trường này thì app chỉ đơn giản là không hiện màn quản trị |
| §7.7.5 | — | thêm **`conditionLimits[]`** | Ngưỡng theo ngày của bệnh lý đã khai, kèm còn lại bao nhiêu. Thẻ hạn mức ở màn thực đơn trước đó **không có đối tác server nào** — nó tự cộng từ dinh dưỡng từng món, mà một suất từ §7.6 chỉ mang năng lượng, nên online nó cộng ra gần như không gì. `null` ≠ `[]` — xem §7.7.5 ở mục 4 |

---

## 6. Tài liệu tự mâu thuẫn — kiểu của `id`

Các bảng mô tả thân request ghi `int`, nhưng **ví dụ JSON ngay bên dưới lại là
UUID**, và schema mới là bên đúng. Cần sửa cho khớp:

| Chỗ | Ghi | Cột thật |
|---|---|---|
| §7.5.1 `categoryId` | `int` | `food_categories.id` **CHAR(36)** |
| §7.6.5 `{"newFoodId": 6}` | số | `foods.id` **CHAR(36)** |
| §7.6.6 `{"diaryEntryId": 88}` | số | `food_diary.id` **CHAR(36)** |
| §7.7.2 `foodId` | `int` | `foods.id` **CHAR(36)** |
| §7.8.1 `foodId` | `int` | `foods.id` **CHAR(36)** |

Ngược lại `conditionId` và `tagId` **đúng là `int`** — `conditions.id` và
`tags.id` là `INT UNSIGNED AUTO_INCREMENT`. Nên không phải đổi tất cả thành
UUID; chỉ những cột `CHAR(36)` ở trên.

---

## 7. Không phải sửa docs, nhưng ảnh hưởng con số trong báo cáo

Ba khoảng hở **dữ liệu**, không phải mã:

1. **`rda_reference` — đã đóng ở `fix/catalogue-data`.** Trước: 12 dòng,
   mốc người lớn dừng ở 30 tuổi, người 31 tuổi trở lên chỉ thấy chất xơ, và
   **8 dòng NIN mẫu sai**: vitamin C ghi 85 / 75 là cột EAR (RDA là 100 cho
   cả hai giới), nhóm tuổi 19-30 không có trong sách. Nay 204 dòng: 200 dòng
   chép từ sáu bảng NIN 2016 (protein · canxi · sắt · kẽm · vitamin A ·
   vitamin C, từ 1 tuổi đến ≥ 70, cả hai giới; `source` ghi số bảng và
   trang) + 4 dòng chất xơ WHO. Mọi người lớn thấy đủ 6 vi chất. Bỏ: các
   nhóm tháng tuổi (cột tuổi tính bằng năm) và các dòng sắt "có kinh nguyệt"
   của nữ (cột tuổi không mang được trạng thái đó).
2. **Nhãn dị nguyên — đã đóng ở `fix/catalogue-data`, và chẩn đoán cũ sai
   một nửa.** Rà lại theo công thức (mã nguyên liệu của Bảng thành phần
   2007) thay vì theo tên món:

   - **Lactose gắn 0 món là đúng.** Không công thức nào có nguyên liệu nhóm
     sữa (mã 10xxx); hai món sinh tố dùng sữa đậu nành. Luật không loại gì
     vì không có gì để loại.
   - **Đậu phộng 2 món là đúng theo công thức.** Quyết định: nhãn đi theo
     công thức và chỉ theo công thức — món "thường chấm tương đậu phộng" mà
     công thức không có đậu phộng thì không mang nhãn.
   - **Khoảng hở thật nằm ở gia vị.** Nước mắm và mắm ruốc (làm từ cá, tôm)
     không mang nhãn hải sản, nên *Bún bò Huế* — có mắm ruốc — không bị loại
     cho người dị ứng hải sản. Nước tương (ủ cùng lúa mì) không mang nhãn
     gluten. Nay: mắm → `Có hải sản`, nước tương → `Có đậu nành` + `Có
     gluten`, giá đậu nành → `Có đậu nành`.
   - **Một lỗi công thức:** *Bánh cuốn nóng* ghi "bột gạo" nhưng dùng mã 1018
     (bột mì) — dinh dưỡng tính theo bột mì và món mang nhầm nhãn gluten.
     Đổi sang 1017; món không còn số purin (bột gạo không có trong bảng).

   | Số món | Nhãn | trước |
   |---:|---|---:|
   | 198 | Có hải sản | 90 |
   | 24 | Có đậu nành | 20 |
   | 16 | Có gluten | 8 |
   | 15 | Có trứng | 15 |
   | 2 | Có đậu phộng | 2 |
   | 0 | Có sữa / chế phẩm sữa | 0 |

   Người dị ứng hải sản còn **123/339 món**, vẫn đủ mọi vai trò; ăn chay +
   không dung nạp gluten còn 109. `tools/compose_dishes.py` nay báo cả hai
   chiều (thiếu nhãn, và nhãn không nguyên liệu nào giải thích).
3. **46 món tráng miệng / đồ uống — đã đóng.** Thêm làm suất **tùy chọn**:
   `drink` ở bữa sáng, `dessert` ở bữa trưa và bữa tối; không bao giờ bắt
   buộc. Sửa cả ba bản: `ml/steps/menu_builder.py`, `menu_builder.dart`,
   `MealStructure.cs`. Hệ quả lên §7.5.1: `mealType=lunch|dinner` nay trả cả
   món tráng miệng, `mealType=breakfast` cả đồ uống. Đo trên 18 mức năng
   lượng 1300–3000 kcal: đồ uống vào 9/18 bữa sáng, tráng miệng vào 9/18 bữa
   trưa và 5/18 bữa tối; độ lệch năng lượng trung bình 5,69 % → 5,41 %.
   Con số Chương 3 tính từ mô phỏng cần chạy lại.
4. **Bản sao bộ lọc F1 trong app — đã đóng, và khoảng hở thật lớn hơn
   dự đoán.**

   Khi khảo sát để thêm ba luật `exclude_tag` còn thiếu, phát hiện ra thứ
   khác: **bệnh lý không hề lọc thực đơn ngoại tuyến**. `session._builder()`
   chỉ trừ món bị chặn, còn chính tài liệu của `MenuBuilder` đòi ngược lại:
   *"the F1 filter has to run **first** and pass in an already-safe dish
   set"*. Không ai làm việc đó. Hệ quả: hai màn trong cùng một phiên trả lời
   trái nhau — thực đơn có món hải sản, thẻ ngay dưới liệt đúng món đó là đã
   bị loại. Thêm nữa, `session.nutrientTargets` không được gán ở đâu ngoài
   một test, nên ngưỡng natri 2 000 mg của tăng huyết áp cũng không tới được
   pha 5 của Bước 4.

   Đã sửa cả bốn phần: nối bộ lọc vào bộ dựng, thêm ba luật `exclude_tag`
   (đậu nành · gluten · sữa), thêm **cơ chế `require_tag`** chưa từng có (ăn
   chay · ăn thuần chay), và cho `nutrientTargets` suy ra từ khai báo thay vì
   là một trường không ai gán. Từ vựng nhãn của bản giả đã đổi theo
   `tags.name_vi` của server (`Chay` → `Món chay`, `Có sữa` →
   `Có sữa / chế phẩm sữa`).

   **Dữ liệu giả phải sửa theo:** không món nào trong 30 món là **món chính
   chay**, nên luật `require_tag` vừa bật lên là người ăn chay mất sạch món
   chính và `MEAL_STRUCTURE` không dựng được bữa nào. Bộ thẻ lên **32 món**
   (thêm `Cơm chay rau củ`, `Bún xào chay`) thay vì gắn nhãn chay cho một món
   phở bò — một lời nói dối mà bộ lọc sau đó sẽ hành động theo.

   **Một số đo đáng ghi:** lần đầu hai món mới được cho 380 và 410 kcal, và
   điều đó **làm vỡ cam kết ±10 %**: cả phân bố độ lệch tụt từ −3,2 % xuống
   −6 %, hạt giống 4 rơi xuống −10,70 %, 2/40 hạt giống vi phạm. Lý do: đó là
   hai món chính **nhẹ nhất** bộ. Đặt lại theo thực tế (520 và 500 kcal —
   một đĩa cơm chay có cơm, đậu hũ và dầu không hề nhẹ) thì 0/40 vi phạm và
   độ lệch còn **−0,87 %**, tức tốt hơn cả trước khi thêm món.
5. **Cam kết ±10 % — đo 2026-11-30 trên 339 món, ĐO LẠI 2026-12-01 trên 771
   món, và lần này nó VỠ.** Trước đây ba cổng (`check_step4`,
   `smoke_backend`, `smoke_ml_api`) chỉ kiểm điều này trên vài thực đơn chúng
   tự dựng; con số trong báo cáo không có phép đo nào đứng sau.
   `tools/check/check_energy_cohort.py` đo qua `POST /plan` — tức đi qua bộ lọc F1,
   blend `α·ML + (1−α)·cos` và pha 5 — trên **50 người × 10 lượt rút = 500
   thực đơn**. Hai lần đo, cùng lệnh, cùng số lượt:

   | | 339 món · `gb-v2-1` | 771 món · `gb-v3-1` |
   |---|---|---|
   | vượt 10 % | **0 / 500** | **17 / 500** |
   | lệch tuyệt đối lớn nhất | 9,62 % | **17,22 %** |
   | trung bình · trung vị | 2,85 % · 2,21 % | 3,45 % · 2,18 % |
   | thiếu hụt / vượt / đúng khít | 200 / 266 / 34 | **60 / 420 / 20** |
   | ngưỡng vi chất pha 5 không vá được | 0 / 500 | 0 / 500 |

   **Mốc 10 % không chặn cứng ở đâu cả — đó là lý do nó vỡ được.** Rà hết
   `menu_builder.py`, mốc này chỉ xuất hiện ở ba chỗ: `within_tolerance`
   (dòng 390, chỉ **báo cáo**), `max_energy_deviation` (chỉ trong pha 5, dưới
   dạng `deviation_cap = max(deviation_now, 0.10)` — nghĩa là một lần đổi món
   vá vi chất không được làm năng lượng tệ **hơn mức đang có**, chứ không kéo
   thực đơn về dưới 10 %), và `energy_penalty = 1.2` (dòng 1061, một số hạng
   **phạt mềm** trong hàm mục tiêu). **Không chỗ nào chặn cứng độ lệch cuối
   cùng**, nên hệ thống vẫn trả về thực đơn lệch 17,22 %, chỉ kèm
   `withinTolerance = false`.

   Lần đo trước đã ghi đúng rủi ro này — nguyên văn: *"phải chạy lại cổng này
   mỗi lần danh mục đổi, vì một đợt sửa kcal có thể đẩy phần đuôi qua ngưỡng
   mà không gì cản."* Đúng như vậy. Nên 0/500 chưa bao giờ là một bảo đảm, chỉ
   là một phép đo trên một danh mục cụ thể; báo cáo không được viết "đảm bảo
   trong ±10 %" ở bất kỳ phiên bản nào.

   **Nguyên nhân là món được chia ĐÚNG suất, không phải chia sai.** Chẩn đoán
   đầu tiên của tôi ở đây sai và đã bị chính phép đo bác: tôi dùng
   `calories_kcal / serving_size_g` và kết luận 76 món bị cộng nguyên liệu
   khô. Nhưng `serving_size_g` **theo quy ước vốn đã là khối lượng thô** —
   `Cơm trắng` ghi 80 g gạo khô, `scrape_recipes.py:579-582` nói rõ — nên
   `kcal/g` tính trên nó là chỉ dấu nhiễu. Đo bằng `plate_weight()` của chính
   bộ scraper thì `Xôi lạc` có đĩa 299,9 g trên mục tiêu 300,2 g, **tỷ lệ
   1,00**: suất đúng cỡ, và 747 kcal là con số thật cho 300 g xôi. 731/771
   món nằm trong dải `YIELD_OK` 0,7–1,4.

   Vậy mức năng lượng tăng là **thật**: trung vị món chính 328 → 495 kcal, vì
   danh mục mới có cao lầu, bún đậu mắm tôm, xôi — những món đặc năng lượng
   thật. Và danh mục cũ nhẹ một phần vì **chính nó chia thiếu suất**:
   `Cơm trắng` 0,67, `Xôi trắng` 0,60, `Trứng luộc` 0,66 lần mục tiêu đĩa.
   Nói cách khác, mốc 0/500 cũ được đo trên một danh mục nhẹ hơn thực tế.

   Hệ quả: **cổng này đỏ là việc của `MenuBuilder`, không phải của dữ liệu.**
   Với 8 suất mỗi ngày toàn món chia đúng cỡ, ngày vượt mục tiêu, và không có
   chỗ nào chặn cứng. Hai lựa chọn, đều là quyết định của chủ dự án: thêm một
   chốt cứng ở pha 5 (dựng lại ngày khi `deviation_pct` vượt 10 %), hoặc giữ
   nguyên và báo cáo trung thực 17/500. Không có lựa chọn thứ ba kiểu "sửa dữ
   liệu rồi nó tự xanh".

   Khoảng hở dữ liệu thật thì nhỏ hơn nhiều và **không** liên quan tới cổng
   này: **36 món có đĩa dưới 0,7 lần mục tiêu** (16 đồ uống, 10 tráng miệng),
   vì nước lã là alias bị bỏ qua nên `scrape_recipes.py` tính nó vào `plate`
   rồi ném đi, không ghi vào `ingredients`. Nước không có dinh dưỡng, nên sửa
   nó **không đổi kcal** — chỉ sửa `serving_size_g`, và qua đó sửa
   `sugar_density` cùng `max_sugar` của không gian đặc trưng. Đã bàn giao ở
   `HANDOFF_SERVINGS.md`.

   Một điều cổng này phơi ra: **90/500 thực đơn chạy ở `content_based`**, tức
   `modelVersion = None` — những người còn quá ít tín hiệu nên α = 0. Với số
   đó thì cam kết ±10 % **không** được kiểm qua đường có ML. Đúng thiết kế
   (giai đoạn nguội), nhưng nếu báo cáo nói "±10 % với mô hình" thì con số
   phải là 410, không phải 500.
6. **Thang chuẩn hóa đặc trưng đã lệch âm thầm khi danh mục lên 771 món —
   ĐÃ ĐÓNG ở `fix/feature-scale-and-app-metrics` (2026-12-07).** Phần
   chẩn đoán dưới đây giữ nguyên vì nó là lý do BẮT BUỘC phải huấn luyện
   lại hồi 2026-12-01; cách sửa ghi ở cuối mục.
   `FeatureSpace` có tám tham số min-max; chúng là **trạng thái của không
   gian**, không phải của một món. So mốc cũ với mốc mới:

   | tham số | 339 món | 771 món | |
   |---|---|---|---|
   | `min_kcal` · `max_kcal` | 28 · 649 | 21 · **815** | +26 % |
   | `max_sugar` (g/g) | 0,165909 | **0,469492** | **×2,8** |
   | `max_sodium` (mg) | 1603,3 | **4578,1** | **×2,9** |
   | `max_fiber` | 13,2 | 13,2 | không đổi |
   | số nhóm món | 12 | 12 | không đổi |

   Chỗ nguy hiểm nằm ở hai dòng cuối. Vì danh sách nhóm món không đổi, vector
   vẫn dài 20 chiều, nên chốt chặn ở `serve.load_active_model` (dòng 137–145)
   **không bật**: nó chỉ đối chiếu *tên* đặc trưng. Mô hình `gb-v2-1` vẫn nạp
   bình thường, không lỗi, không cảnh báo — trong khi được nạp vector mà
   chiều "vị mặn" và "vị ngọt" đã bị nén còn khoảng một phần ba so với lúc nó
   học. Thông điệp của chốt chặn đó (*"the food catalogue changed, it must be
   retrained"*) là đúng ý nhưng **sai điều kiện**: nó canh số nhóm món, chứ
   không canh min-max.

   `ml_models.scaler_params` **có** lưu min-max (khóa `feature_space`), và
   bản của `gb-v2-1` ghi đúng mốc cũ `28 · 649`. Nhưng không đường chạy nào
   nạp lại nó: `serve.py:275`, `api.py:693` và `dataset.py:375` đều dựng
   `FeatureSpace.from_foods(load_foods(cn))` từ danh mục **sống**;
   `FeatureSpace.from_params` chỉ được gọi trong `tools/check/check_ml.py`. Tức
   docstring của `features.py` ("must be stored alongside the model **and
   reloaded at inference**") mô tả một ý định mà mã **chưa** thực hiện. Đây là
   khoảng hở còn mở, không phải việc đã xong.

   Hệ quả thực tế của việc lưu mà không nạp: cả hai đỉnh thang hiện do một
   món duy nhất định nghĩa. `max_sugar` bởi `Chè hạt sen`, và món này **đúng
   là bản ghi lỗi** — ghi suất 59 g nhưng chứa 27,7 g đường, vì nước của bát
   chè không được ghi vào `ingredients` (tỷ lệ đĩa 0,33). Còn `max_sodium`
   bởi `Cơm rang dưa bò` (4578 mg) thì **không** phải lỗi khối lượng suất: đĩa
   của nó đúng cỡ (tỷ lệ 1,00), nên 4578 mg là con số thật cho một suất cơm
   rang có nước mắm và dưa muối — cao gấp đôi mức WHO khuyến nghị cho cả
   ngày, nhưng đó là tính chất của món, không phải sai số. Điều cần nhớ là
   một món đơn lẻ vẫn đang đặt thang đo cho cả 771 món, dù món đó đúng hay
   sai.

   **Đã sửa thế nào.** `ServingModel` nay mang theo `space` — không gian nó
   được huấn luyện trong, nạp lại từ khối `feature_space` của chính tệp
   artifact. `recommend` mã hóa mỗi món **hai lần**, có chủ ý:

   | điểm | không gian | vì sao |
   |---|---|---|
   | hàng đầu vào của mô hình | đã lưu cùng mô hình | mô hình là hàm của những con số nó được khớp; đưa nó vector chuẩn hóa theo `max_sodium` khác là đổi nghĩa chiều "vị mặn" mà không báo lỗi ở đâu |
   | cosine nội dung · điểm quy tắc | danh mục sống | `user_preference_profiles` là vector dựng từ danh mục sống, nên hai vế của cosine phải cùng không gian |

   Khi hai thang lệch nhau, `recommend` **nói ra** trong `warnings`: tên
   tham số, hai giá trị, hướng dịch và câu "Retrain". Món vượt khỏi thang đã
   lưu bị kẹp về [0, 1] — đúng hành vi mà `from_foods` đã mô tả cho món
   riêng của người dùng. `FeatureSpace.scale_drift` là phép so, 8 chốt mới
   trong `check_ml.py` và 8 chốt mới trong `check_ml_e2e.py` (mục 2b và mục
   5) canh nó.

   **Một việc phát sinh, phải nói rõ: mô hình `gb-v6-1` sinh ra từ mã chưa
   commit.** Nó được huấn luyện 2026-12-04 12:25, mười một phút **trước**
   commit `62b17f2` tách hai hằng số phiên bản, bằng một cây làm việc đang
   đặt `FEATURE_VERSION = "v3"` — bản bump đó không bao giờ được commit. Nên
   không gian lưu trong artifact của nó mang thẻ `v3`, thứ không một revision
   nào trong git sinh ra được, và chốt mới từ chối nạp nó. Cách xử lý là
   **huấn luyện lại tập `v6` bằng mã đã commit**: `gb-v6-2` (2026-12-06),
   cùng dữ liệu cùng seed nên mọi số đo trùng khít bản cũ — mae 0,282 ·
   nDCG@10 0,823 · `popularity` 0,688 · `rule_based` 0,666. Ba dòng `-v6-1`
   vẫn còn trong `ml_models` ở trạng thái không kích hoạt, làm sử liệu.

   Còn **một phần chưa đóng**: khối trọng số hồ sơ bên trong hàng đầu vào
   của mô hình đọc từ `user_preference_profiles`, tức ở không gian sống, và
   không quy đổi được sang không gian đã lưu. Đây là khoảng hở nhỏ hơn hẳn
   (một khối trong hàng, không phải cả vector món), nhưng vẫn là một khoảng
   hở.

7. **Món mới không ở trạng thái "chưa biết" mà bị học thành "bị chối" —
   khởi động lạnh đang phản tác dụng.** Đếm trên tập `v3`:

   | | số dòng | mẫu dương | nhãn trung bình |
   |---|---|---|---|
   | 339 món cũ | 2142 | **1299** | 0,454 |
   | 432 món mới | 500 | **0** | 0,100 |

   Toàn bộ 500 dòng huấn luyện có liên quan tới món mới đều là mẫu âm
   `random_neg`. Không một mẫu dương nào, vì 1762 lượt vuốt chỉ phủ **45
   món** trên 771 (5,8 % danh mục). Đo ở đầu ra, xếp hạng top-20 cho cả 50
   người, tách từng thành phần:

   | xếp theo | tỷ lệ món mới trong top-20 |
   |---|---|
   | quy tắc macro | 91,5 % |
   | **mức trung tính (432/771)** | **56,0 %** |
   | cosine nội dung | 42,7 % |
   | điểm trộn (thực tế trả về) | 26,1 % |
   | **chỉ ML** | **14,1 %** |

   Quy tắc macro ưu ái món mới, cosine lệch nhẹ, còn **mô hình dìm chúng
   xuống 4 lần dưới mức trung tính**. 6 trong 50 người không có món mới nào
   trong top-20. Đây không phải lỗi cài đặt: `build_dataset.py:62` đặt
   `random_neg` ở nhãn 0,100 trọng số 0,200 và tự nhận là "một phỏng đoán",
   còn trọng số thấp chính là cách giảm nhẹ đã định. Cái đổi là **quy mô**:
   khi 56 % danh mục chưa có tín hiệu nào, 500 trong 880 mẫu âm rơi vào món
   mới, và phỏng đoán "chắc không thích" trở thành phát biểu về hơn nửa danh
   mục. Đây là một quyết định thiết kế, không phải lỗi để tự sửa — xem khuyến
   nghị ở cuối mục này.

   Một con số liên quan, và **chẩn đoán đầu của tôi về nó sai**:
   `foods.popularity_score` bằng **0 cho cả 771 món** (cũ và mới như nhau).
   Tôi đã ghi rằng vì vậy biến thể `popularity` — mốc mà §10.1 đặt ra là
   **phải** vượt qua — đang xếp hạng trên toàn số 0, nên nDCG@5 0,694 của nó
   là so với nhiễu. **Không phải.** `ml/training/evaluate.py:358` không bao giờ đọc
   `foods.popularity_score`; nó dựng lại popularity từ **chỉ các fold huấn
   luyện** bằng `popularity.from_samples`, đúng như docstring của hàm đó nói
   ("carry no information from the test fold — which is the whole point").
   Đo lại trên tập `v4`: popularity trong phép đánh giá có **45 món, 40 giá
   trị phân biệt**, cao nhất 0,7642. Nó xếp hạng thật.

   Vậy câu hỏi nghiên cứu cốt lõi **có một mốc so sánh hợp lệ**, và kết quả
   `content_based 0,863` so với `popularity 0,694` là một phép so thật.

   Cột `foods.popularity_score` bằng 0 vẫn là một lỗ, nhưng nó ở **đường
   phục vụ**, không ở phép đánh giá: giai đoạn 0 (`cold`, người chưa có tín
   hiệu nào) chấm điểm bằng `w·popularity + (1−w)·macro_fit`, nên với cột
   toàn 0 thì phần popularity không phân biệt được món nào và thứ tự do
   macro_fit quyết định một mình. `tools/data/update_popularity.py` chạy được:
   nó tính ra 45 món có tín hiệu, cao nhất `Bắp cải tím luộc` 0,5215 trên
   33/50 lượt thích.
8. **Bốn con số trích dẫn CỐ TÌNH chưa cập nhật, vì chúng phụ thuộc khối
   lượng suất.** Đợt này đã sửa các con số *không* phụ thuộc năng lượng: độ
   phủ purin (`262/339` → **`611/771`**, và `77/339` → **`160/771`**) ở
   `ml/api.py`, `ml/steps/daily_limits.py` (4 chỗ), `ml/steps/f1_filter.py`,
   `ml/steps/menu_builder.py`, `tools/check/check_ml.py`, `tools/check/check_step4.py`,
   `tools/check/check_ml_e2e.py` và bốn tệp Dart; số món không cay (`307/339` →
   **`584/771`**) ở `ml/steps/survey.py`, `tools/data/make_survey_deck.py`,
   `SurveyController.cs`; số món tráng miệng/đồ uống (`46/339` →
   **`133/771`**) ở `food.dart`; cỡ danh mục trong `dish_look.dart`,
   `food_api.dart`, `food_brief.dart`, `session.dart`,
   `session_online_test.dart`, `update_popularity.py`, `import_swipes.py`.

   Bốn chỗ còn lại vẫn ghi `339` **có chủ ý**:

   | chỗ | vì sao hoãn |
   |---|---|
   | `ml/core/features.py:115` | Là phép đo **trên danh mục cũ** để biện minh một thay đổi trong quá khứ (công thức v1 `sugar/carbs` làm 28 món kẹp ở 1,000). Đổi thành 771 sẽ là viết lại lịch sử |
   | `ml/core/features.py:126` | Mô tả trạng thái hiện tại, nhưng các ví dụ (`trứng luộc 0,048`, `nước ép lựu 1,000`) đo theo `sugar_density`, mà đỉnh thang đang do `Chè hạt sen` sai khối lượng suất định nghĩa. Đo lại bây giờ sẽ phải đo lại lần nữa |
   | `mobile/.../food.dart:155,163` | Bản sao Dart của hai dòng trên; phải đổi cùng lúc nếu không thì lệch nhau |
   | `mobile/test/nutrient_target_test.dart:51` | "200 g là khẩu phần phổ biến nhất (48/339)" — hiện là 57/771, nhưng đây đúng là con số một đợt sửa khối lượng suất sẽ làm đổi |

   Cấu trúc của hai phát biểu ở `features.py` vẫn đúng sau khi đo lại: vẫn
   **đúng 1 món** ở đỉnh thang (giờ là `Chè hạt sen` thay vì `Nước ép lựu`),
   nên kết luận "chuyển mẫu số sang `serving_size_g` khiến chiều vị ngọt học
   được" không bị lung lay. Chỉ các giá trị ví dụ là sẽ đổi.

10. **Hai con số app tự tính theo định nghĩa khác máy chủ — đã đóng ở
    `fix/feature-scale-and-app-metrics` (2026-12-07).**

    `adherenceRate` chia số suất đã ăn **hôm nay** cho số suất gợi ý hôm
    nay, còn §7.9.1 trả `avgCompliancePct` = `100 × Σ hit / Σ suggested`
    gộp **cả khoảng**. Màn Tiến trình hiện cả hai dưới cùng một cái tên.
    Nay thẻ đọc thẳng số của báo cáo (online lấy từ máy chủ, offline lấy từ
    `_progressOffline`, bản sao duy nhất của công thức ở phía Dart), và nhãn
    ghi rõ khoảng: *"Tuân thủ thực đơn · 7 ngày"*. `adherenceRate` đã **xóa
    khỏi** `session.dart` thay vì sửa, để không còn định nghĩa thứ ba. Khi
    báo cáo chưa về thì hiện `—`, không hiện `0 %` — `0 %` đọc ra thành
    "không ăn gì".

    `mlBlendFactor` cài lại công thức α với ngưỡng 30/100 ghim cứng, kèm chú
    thích "bản mô phỏng chưa có mô hình" — câu đó sai từ khi dịch vụ ML lên.
    Nay: **giai đoạn hiển thị lấy từ `meal_plans.generation_source`** mà
    §7.6 vẫn trả về và app trước đây không đọc; α cục bộ còn lại chỉ là
    *ước lượng* và được dán nhãn đúng như vậy trên màn hình, vì API không
    mang α. Hai ngưỡng thành `AppSession.alphaSignalsMin/Max` để đọc đối
    chiếu với `ml/core/rocchio.py`.

    **Không nâng α thật lên API.** Thêm `alpha` vào response của §7.6 là
    đổi đặc tả; nếu muốn app hiện đúng α của máy chủ thì đó là việc cần
    quyết riêng.

11. **`check_docs_sync` không chạy được trên bản clone mới — đã đóng ở
    `fix/feature-scale-and-app-metrics` (2026-12-07).** Hai trong năm nguồn
    (`docs/database_erd.html`, `docs/ERD_REVIEW.md`) nằm trong
    `.gitignore` — là tài liệu nội bộ, cố ý không công bố. Cổng kiểm đọc
    chúng vô điều kiện nên trên máy khác nó chết ở `read_text` đầu tiên.
    Nay thiếu tệp là **`[skip]` có tên**, dòng kết luận nói đã so bao nhiêu
    nguồn (*"3 sources describe one schema. 2 were not in this checkout."*),
    và mã thoát vẫn chỉ phản ánh lệch thật. **Không** gỡ hai tệp khỏi
    `.gitignore`: đó là quyết định công bố tài liệu, thuộc về tác giả.

12. **Suất bị thay thế vẫn được tính năng lượng trong app — tìm thấy
    2026-12-07 bằng phép chạy thật, đã sửa.**

    §7.6.5 **cố ý** giữ lại dòng của suất vừa bị đổi (`status = 'replaced'`)
    chứ không xóa: chính dòng đó là tín hiệu huấn luyện `plan_replaced`,
    trọng số 0,150. Nên câu trả lời của nó mang **cả hai** món — món đi và
    món đến.

    Phía app, `MealSlot.actualKcal` cộng **mọi** suất trong bữa, và
    `onPlateKcal` chỉ loại `skipped`. Hệ quả: mỗi lần người dùng đổi một
    món, ngày đó bị tính thừa đúng một suất, và `withinTolerance` — **con số
    cam kết ±10 % dựa vào** — báo sai. Đo được: một lần đổi món làm ngày
    lệch **14,37 %** trong khi thực tế vẫn trong dải.

    Không bản kiểm nào bắt được vì `session_online_test.dart` dùng
    `MockClient` với JSON do chính repo này viết, mà JSON viết ở đây thì
    không thể lệch khỏi parser viết ở đây. Chỉ một máy chủ thật trả về dòng
    `replaced` mới phơi ra.

    Đã sửa ở `_slotFromJson`: **bỏ hẳn suất `replaced` khi đọc** thay vì lọc
    ở từng chỗ dùng, vì phía app không có việc gì cần nó — tín hiệu ghi ở
    máy chủ, và bản dựng offline (`session._replaceItemOffline`) vốn đã gỡ
    suất cũ ra khỏi bữa ngay khi đánh dấu, kèm chú thích "no longer
    displayed". Sửa như vậy là cho đường online khớp với đường offline.
    Chốt lại bằng hai chỗ: một phép kiểm `MockClient` trong
    `session_online_test.dart` và một phép kiểm thật trong
    `live_plan_test.dart`.

13. **`mobile/tool/smoke_api.dart` không thể phủ hết tầng API, vì một
    trường trang trí.** Bộ đó chạy bằng `dart run`, tức **Dart thuần** —
    đó là chủ ý, và nó dừng ở §7.5.2 không phải vì thiếu thời gian.
    `data/api/meal_plan_api.dart` → `data/models/meal_plan.dart` →
    `data/models/food.dart`, và tệp cuối `import 'package:flutter/material.dart'`
    cho **đúng một trường**: `Food.gradient`, kiểu `List<Color>`. Một
    trường trang trí đẩy toàn bộ parser thực đơn ra khỏi phần Dart thuần,
    nên `dart run` không biên dịch nổi.

    Vì vậy phần §7.6 nằm ở `mobile/test/live_plan_test.dart`, chạy bằng
    `flutter test` (socket của nó là socket thật — `HttpOverrides` giả mà
    `flutter_test` cài chỉ ảnh hưởng `testWidgets`).

    `core/dish_look.dart` **đã** suy ra gradient từ `dish_role`, nên
    `Food.gradient` là bản trùng của thứ tính ở nơi khác. Bỏ nó đi thì cả
    tầng dữ liệu thành Dart thuần và hai bộ kiểm thật gộp lại thành một.
    Chưa làm vì nó sửa mọi chỗ khởi tạo `Food`, kể cả `MockFoods` và các
    fixture.

14. **Hai chỗ app đọc sai tên trường của máy chủ — tìm thấy 2026-12-07
    bằng phép chạy thật, đã sửa.** Cùng một loại lỗi với mục 12, và cùng
    một lý do không ai bắt được: `session_online_test.dart` dựng JSON giả
    **theo parser**, nên hai bên khớp với nhau mà không khớp với máy chủ.

    **a. `planCompliance` — lệch im lặng.** §7.7.5 gửi `suggestedItems` và
    `eatenItems`; `PlanCompliance.fromJson` đọc `plannedDishes` và
    `eatenFromPlan`. Cả hai rơi vào `?? 0`. Đo trên máy chủ thật: nó đang
    gửi `suggestedItems: 8, eatenItems: 1, compliancePct: 12.5`, app đọc ra
    `0, 0, 12.5`.

    Chỉ `compliancePct` trùng tên, mà đó đúng là trường duy nhất hiện có
    màn hình dùng — nên **chưa màn nào hiện sai**. Màn tiếp theo dùng tới
    hai con số kia sẽ vẽ "0 / 0" mà không có lỗi nào để nhận ra. Đây là
    kiểu lỗi `?? 0` che đi: không có ngoại lệ, không có log, chỉ có số 0
    trông như một câu trả lời.

    **b. `GET /feedbacks` — lệch ồn ào.** §7.8.1 trả phẳng (`foodId`,
    `foodName`), còn §7.8.2 trả `food` là một **brief** — đúng brief mà
    §7.6.1 và §7.7.1 vẫn gửi. `FeedbackResult.fromJson` chỉ đọc cặp phẳng,
    nên `json['foodId'] as String` ném lỗi trên **mọi** câu trả lời thật và
    `FeedbackApi.mine()` trả về `UNEXPECTED_RESPONSE`.

    Chưa màn nào gọi `mine()`, nên cũng chưa ai thấy — nó **hỏng sẵn** cho
    màn đầu tiên với tới §7.8.2. Đã sửa: một parser đọc cả hai dạng, vì với
    app thì một đánh giá là một thứ, bất kể lệnh gọi nào sinh ra nó.

    Cả hai đều chốt lại ở hai nơi: một phép kiểm `MockClient` dùng **tên
    thật của máy chủ**, và một phép kiểm thật trong `live_diary_test.dart`.

    **Một việc nhỏ đi kèm:** lần gọi đầu sau một khoảng nghỉ đôi khi trượt
    vào socket keep-alive mà Kestrel đã đóng, và `package:http` báo lỗi chứ
    không gọi lại — `smoke_backend.py` cũng gặp. Bộ kiểm thật gọi lại một
    lần cho các phép **đọc**, đúng như mọi màn hình đang làm qua
    `ApiFailure.isRetryable`; không gọi lại cho `POST`, vì ghi hai lần.


15. **App dựng cả tuần một lượt, không phải từng ngày khi bấm — đổi
    2026-12-07 theo quyết định của tác giả.**

    Trước: màn thực đơn gọi `GET /meal-plans?date=…` với `autoGenerate`
    bật, cho **ngày nào đang xem**. Nên bấm qua thanh tuần là **cam kết
    một thực đơn mỗi lần bấm** — đo trên máy thật: 7 dòng `meal_plans`,
    sáu dòng cách nhau đúng một giây, đúng nhịp ngón tay.

    Đáng nói là chính `meal_plan_api.dart` đã viết sẵn lối thoát:
    *"`false` trả `404` — đó là thứ một màn hình nhìn tới trước cần: hỏi
    về thứ Sáu tuần sau không nên cam kết một thực đơn cho nó."* Màn hình
    để nguyên mặc định `true` và không dùng công tắc đó.

    Nay `AppSession.loadWeek()` dựng 7 ngày trong một lượt: hôm nay trước
    để màn hình vẽ được ngay, sáu ngày sau chạy nền; tuần tự chứ không
    song song (bảy lượt Bước 4 cùng lúc trên một ML service, và
    `uq_user_date` khiến hai request tranh một ngày thì một cái thua); có
    khóa chống gọi chồng.

    **Hai hệ quả vẫn còn, và là lựa chọn có ý thức:**

    - Cả bảy ngày **đóng băng theo hôm nay** — cùng một mục tiêu năng
      lượng, cùng một vector khẩu vị. Thực đơn cho sáu ngày sau được dựng
      trước cả tuần tín hiệu mà hệ thống sắp học.
    - Cả bảy sẽ vào **mẫu số của tỷ lệ tuân thủ** khi chúng thành quá khứ.
      Chương 3 phải nói rõ con số tuân thủ tính trên thực đơn **sinh sẵn
      cả tuần**, không phải thực đơn người dùng xin từng ngày.

    Còn một việc chưa làm: online, các ngày trong tuần **có thể trùng món
    nhau**. Bản offline tránh được vì truyền "món hôm qua" vào bộ dựng;
    `GET /meal-plans` không có tham số đó, mở ra là đổi đặc tả.

16. **CORS — thêm mới, và CHỈ cho môi trường Development.**

    App điện thoại không cần CORS: nó không phải một web origin, không
    trình duyệt nào soát request của nó. Bản **web** của Flutter thì cần
    — nó chạy từ `http://localhost:<cổng>` còn API trả lời ở cổng khác,
    nên mọi lệnh gọi là cross-origin và trình duyệt chặn trước khi máy chủ
    kịp thấy.

    Chính sách nêu **tên từng origin** chứ không `AllowAnyOrigin()`, và
    chỉ được gắn vào trong nhánh `app.Environment.IsDevelopment()` — một
    API đã triển khai **không mang CORS nào** cho tới khi có người quyết
    định nó được cho phép những đâu. Đặt **trước** `UseAuthentication`:
    một preflight `OPTIONS` không mang token, trả `401` cho nó là bảo
    trình duyệt hủy luôn request thật.

    Đã kiểm trên máy chạy thật: origin `http://localhost:8088` nhận đủ ba
    dòng `Access-Control-*`; origin lạ nhận `204` **không kèm dòng nào**,
    tức bị từ chối.


17. **Màn chờ của thực đơn nay nói ra nó đang làm gì — đổi 2026-12-07.**

    Trước: một `CircularProgressIndicator` trần giữa màn hình. Phía sau nó
    chạy trọn Bước 4 — bộ lọc F1, chấm điểm cả danh mục, rồi ghép bốn bữa
    dưới dải năng lượng và ngưỡng bệnh lý — và từ khi dựng **cả tuần một
    lượt** thì đó là một tới hai giây, không còn là cái chớp mắt.

    Một vòng tròn trơ trong ngần ấy thời gian đọc ra "đang treo" cũng dễ
    như "đang chạy"; và nếu lệnh gọi hỏng thì người dùng rơi thẳng vào màn
    lỗi mà chưa từng được cho biết hệ thống đang thử làm gì.

    Nay có một câu nêu việc đang làm. **Không** có thanh tiến trình: các
    bước kết thúc ở những thời điểm phía app không đoán được, và một thanh
    nhảy giật hoặc đứng im còn tệ hơn là không có.

    Đáng nói là app **đã có sẵn** một màn chờ làm tử tế — `CalculatingScreen`
    của luồng khai hồ sơ, với năm dòng chữ luân phiên. Chỉ màn thực đơn là
    bị bỏ quên.


18. **Nhóm quản trị có giao diện — làm từ 2026-12-08.**

    §10.2 xếp đợt 8 cuối vì "không có người dùng nào chờ", và tám endpoint
    đã chạy từ 2026-12-06 mà không màn hình nào gọi. Nay làm giao diện,
    lý do của tác giả: **hội đồng cần thấy hệ thống quản lý và dùng dữ
    liệu ra sao**, không chỉ thấy nó trả JSON đúng.

    Màn đầu — *Số liệu hệ thống* (§7.11.5 + §7.11.6) — dựng theo một
    nguyên tắc: **báo chỗ trống to ngang báo tổng số**. Một màn chỉ hiện
    "771 món" sẽ giấu đi đúng thứ quyết định được phép kết luận gì:

    - `noProfile` **tách riêng** khỏi `cold`. Chưa có hồ sơ là chưa đo,
      khác hẳn đã đo và chưa có tín hiệu nào.
    - Khi `feedback` và `diary` đều bằng 0, màn nói thẳng rằng tập huấn
      luyện **không có tín hiệu nào từ bữa ăn thật** — hai nguồn mang
      trọng số 1.0 và 0.9.
    - Món thiếu số liệu ghi rõ là bị bộ lọc an toàn **BỎ QUA**, không
      phải coi là đạt.
    - `popularityUsable: false` hiện thành một câu, không phải ô trống.

    Bảy nhãn nguồn tín hiệu khớp **đúng ENUM** `ml_training_samples.source`,
    có phép kiểm chốt. Bản đặc tả cũ từng viết `rating` và
    `onboarding_swipe` — hai chuỗi không nằm trong ENUM — và màn đọc theo
    sẽ hiện mọi ô bằng 0 mà không báo lỗi gì.

    Ba màn còn lại, cùng một nguyên tắc — **nói ra cái giá, không chỉ
    nói kết quả**:

    - *Danh mục món* (§7.11.1 · §7.11.2) mở sẵn ở bộ lọc **thiếu số liệu**,
      ghi rõ thiếu cột nào chứ không chỉ đếm, và ô để trống thì **giữ
      nguyên** giá trị cũ chứ không ghi đè `null`. Lưu xong, nếu sửa trúng
      cột mà vector đặc trưng dựa vào thì hiện cảnh báo `featureVectorStale`
      — bảy trong hai mươi chiều lấy thẳng từ những cột đó.
    - *Tài khoản* (§7.11.3 · §7.11.4) phân biệt **`stage == null`** ("chưa
      có hồ sơ sở thích", tức chưa đo) với `cold` (đã đo, chưa có tín
      hiệu). Khóa thì hỏi lý do, vì §7.11.4 đòi và vì **không cột nào lưu
      nó** — nó đi vào nhật ký. Hộp thoại nói thẳng "đây là khóa, không
      phải xóa", và `SELF_LOCK_FORBIDDEN` có câu riêng chỉ ra lối gỡ.
    - *Bệnh lý và quy tắc* (§7.11.7 · §7.11.8) chỉ cho sửa **ngưỡng của
      quy tắc số**. Quy tắc nhãn là phát biểu về **nghĩa** của bệnh lý và
      `chk_rule_evidence` buộc nó ở mức `definitional`; không có ngưỡng nào
      để dịch. Nút ghi "**Thử rồi lưu**", và kết quả phép thử hiện **số món
      còn lại theo từng vai trò, vai trò ít nhất lên đầu** — tổng số giấu
      mất điều quan trọng: 300 món còn lại mà không món `main` nào thì
      không ghép nổi bữa trưa. `422 RULE_TOO_RESTRICTIVE` hiện **nguyên văn
      câu của máy chủ**, không diễn giải lại.

    Vai trò tới từ §7.1.4 (xem mục 5) và chỉ quyết định **có vẽ dòng menu
    hay không**. `tools/ops/make_admin.py` nâng/hạ quyền một tài khoản **đã
    đăng ký**; nó không tạo tài khoản và không đặt mật khẩu, vì
    `POST /auth/register` **cố ý** bỏ qua `role` trong body — một endpoint
    cho phép người gọi tự chọn vai trò là toàn bộ câu chuyện phân quyền
    gói trong một dòng. Công cụ cũng từ chối hạ quyền **quản trị viên cuối
    cùng**: làm thế thì không ai còn mở được §7.11 và lối về duy nhất lại
    là chính tệp đó.

---

## 8. Phần đã quyết và **không** lệch tài liệu

Ghi lại để không sửa nhầm khi soát:

- §7.3 ba từ điển vẫn là 🌐 **công khai**, đúng như §6 — luồng đăng ký cần danh
  sách bệnh lý trước khi có tài khoản.
- §7.5.1 đủ tám tham số truy vấn đúng như tài liệu, kể cả
  `excludeUnsafe` mặc định `true` và `pageSize` tối đa 100.
- §7.7.2 **không áp Bộ lọc F1**, đúng như ghi chú của tài liệu. Có một phép
  kiểm trong `tools/smoke/smoke_backend.py` khai một dị ứng rồi ghi đúng món bị F1
  loại vào nhật ký và đòi `201`.
- §7.8.1 giữ nguyên quy tắc hai vế và cho **đánh giá lại** cùng một món (dòng
  mới, không ghi đè).
- §7.8.2 là `GET /feedbacks` như §6, không phải `/feedbacks/me`.
- Vi chất trả `null` khi chưa có số liệu, đúng như ghi chú §7.5.2 — `null`
  không bao giờ bị thay bằng `0`.
- **`ApiClient` chỉ làm mới token khi gặp `TOKEN_EXPIRED`**, không phải
  với mọi `401`. Đây là ranh giới đúng, ghi lại vì cách đọc ngược rất dễ
  nghĩ ra: coi "401 là phải làm mới" sẽ biến một phiên **đã bị thu hồi**
  thành một vòng thử lại vô nghĩa với máy chủ. Token rác hoặc token đã thu
  hồi trả `TOKEN_INVALID` và **không** được thử lại. Chốt bằng một phép
  kiểm thật trong `live_account_test.dart` (đã thử viết phép kiểm ngược lại
  trước, và nó sai — chính nó phơi ra ranh giới này).
- **App không còn chức năng "Xóa tài khoản"** (bỏ 2026-12-07). Đặc tả chưa bao
  giờ có endpoint xóa tài khoản, và §7.11.4 nói rõ **cố ý** chỉ có xóa mềm; app
  thì có một hàng "Xóa tài khoản" hứa xóa sạch hồ sơ, khẩu vị, thực đơn và nhật
  ký rồi gọi một hàm đồng bộ chỉ xóa trạng thái trong bộ nhớ app — máy chủ giữ
  nguyên mọi thứ, đăng nhập lại là thấy. Bỏ hàng đó chứ không sửa lời: một lời
  hứa về dữ liệu sức khỏe của người khác là chỗ cuối cùng được phép nói gần
  đúng. Xóa thật, nếu làm, phải kèm một `dataset_version` mới — 11 bảng tham
  chiếu `users` đều `ON DELETE CASCADE`, trong đó có `ml_training_samples`, nên
  một lệnh `DELETE` rút mẫu ra khỏi một tập đã đóng băng và làm
  `ml_models.n_train` lệch khỏi dữ liệu mà mọi con số Chương 3 dựa vào. Còn lại
  là `signOut` (nói đúng việc nó làm) và `PATCH /admin/users/{id}`.

---

### Ba cái bẫy khi đưa lên Cloud Run, cả ba đều hỏng âm thầm

Không cái nào là lỗi của mã nguồn. Cả ba là lỗi **triển khai**, và điểm
chung là thông điệp lỗi chỉ sai hướng.

**1 · `.gcloudignore` nuốt mất thư mục mã nguồn.**

```
viết        data/
nuốt luôn   backend/Api.Infrastructure/Data/   (nơi có AppDbContext.cs)
báo lỗi     40 dòng CS0246 'AppDbContext' could not be found
```

Hai nguyên nhân chồng lên nhau: mẫu không có `/` đầu thì khớp ở **mọi
cấp**, và trên Windows gcloud so khớp **không phân biệt hoa thường**. Lỗi
đọc như thiếu `using` trong C#, thực tế là tệp không được tải lên.

Quy tắc: loại thư mục ở gốc thì viết `/ten/`, không viết `ten/`.

**2 · Audience của token thừa một dấu gạch chéo.**

`MlOptions.BaseUrl` **phải** kết thúc bằng `/`, nếu không
`new Uri(base, "predict")` nuốt mất đoạn cuối. Nhưng Cloud Run so khớp
audience **chính xác từng ký tự**: token ký cho `https://x.run.app/` bị từ
chối ở dịch vụ công bố là `https://x.run.app`.

Cách nó hỏng mới là phần đáng nhớ: Cloud Run trả `403` **ở cổng**, trước
khi chạm tới ứng dụng. Dịch vụ ML **không ghi log gì cả** vì không có gì
tới nơi, nên nhìn vào thì nó hoàn toàn khỏe mạnh — và đúng là nó khỏe.
Backend trả `503 ML_UNAVAILABLE` theo đúng cơ chế suy giảm mềm, tức là
không kêu ca. Năm endpoint hỏng, không nơi nào nói vì sao.

Nay tách thành `MlOptions.Audience`, có phép kiểm riêng.

**3 · BOM trong bí mật, do đường ống PowerShell.**

```powershell
$key | gcloud secrets create ml-key --data-file=-      # chèn BOM
$key | Out-File -NoNewline -Encoding ascii             # sạch
```

PowerShell mã hóa chuỗi theo bảng mã console khi đẩy cho chương trình
ngoài, và thêm `U+FEFF`. Hậu quả phía .NET:

```
Could not reach the ML service: Request headers must contain only ASCII characters.
```

Lời gọi không rời khỏi tiến trình. Cùng nguyên nhân đó làm
`MySqlConnector` bị `Access denied` với mật khẩu CSDL, trong khi `pymysql`
vẫn nối được — hai thư viện xử lý ký tự thừa khác nhau, nên triệu chứng
trông như "sai mật khẩu" thay vì "sai bảng mã".

Bằng chứng phân biệt: bí mật duy nhất tạo **qua tệp** là bí mật duy nhất
chạy đúng ngay từ đầu.

Quy tắc: dữ liệu phải chính xác từng byte thì **cho đi qua tệp**, không cho
đi qua đường ống của PowerShell.

### Mô hình nạp lúc khởi động, và giữ lại giữa các lời gọi

Đo trước khi sửa, trên tiến trình nguội:

```
import sklearn          10 470 ms
import GradientBoosting  1 545 ms
import numpy               851 ms
joblib.load(gb-v6-2)        52 ms
```

Con số đáng nói là cái cuối: **đọc tệp mô hình chỉ tốn 52 ms**. Toàn bộ
phần còn lại là import Python.

Và chỗ bất ngờ: `sklearn` **không được import ở đâu trên đường phục vụ**.
`ml/api.py` không import nó, `ml/steps/serve.py` cũng không — chỉ `train.py` và
`evaluate.py` có, mà API không bao giờ chạm tới. Nó chui vào tiến trình khi
`joblib.load` giải nén mô hình, vì bản pickle gọi tên các lớp của sklearn.

Nghĩa là **lời gọi đầu tiên sau mỗi lần khởi động gánh toàn bộ** chỗ đó. Đo
lại trong tiến trình mới, đĩa đã nóng:

```
load_active_model lần 1    1 269 ms
load_active_model lần 2        1 ms
```

Trên một máy chạy liên tục thì không ai thấy. Nền tảng cho dịch vụ ngủ khi
rảnh, nên "lời gọi đầu tiên sau mỗi lần khởi động" là **một người dùng
thật, lặp đi lặp lại**.

**Hai thay đổi:**

1. `ml/api.py` có `lifespan` gọi `warm_model` lúc khởi động. Chi phí chuyển
   về lúc dịch vụ lên, nơi không ai chờ. Thất bại được **báo chứ không
   ném**: không có mô hình là trạng thái hợp lệ — Giai đoạn 0 và 1 không
   cần mô hình nào — nên một dịch vụ từ chối khởi động vì thiếu mô hình sẽ
   làm hỏng đường sinh thực đơn cho đúng những người ít cần nó nhất. CSDL
   chưa kịp lên cũng vậy: in ra rồi phục vụ tiếp.
2. `ml/steps/serve.py` giữ mô hình giữa các lời gọi, **khóa theo `(id,
   artifact_path)`** đọc lại từ CSDL mỗi lần.

Khóa là phần quan trọng. `is_active` **di chuyển**: quản trị viên huấn
luyện lại rồi kích hoạt mô hình khác, và một cache không bao giờ nhìn lại
sẽ phục vụ mô hình cũ đến hết đời tiến trình, không dấu vết nào. Truy vấn
CSDL vẫn chạy mỗi lời gọi — vài mili giây — chỉ bỏ qua bước giải nén.

Và cache **chỉ được ghi sau mọi phép kiểm**: một mô hình bị từ chối vì lệch
phiên bản đầu vào hay thiếu không gian đặc trưng phải bị từ chối lại lần
sau, không phải được nhớ.

Bốn phép kiểm trong `tools/check/check_ml_e2e.py` mục 5b, ba trong số đó về
chuyện **buông** chứ không phải chuyện giữ. `check_ml_e2e` 217 phép kiểm.

> Hạn chờ 5 giây ở mục dưới vẫn giữ nguyên, nhưng nay nó là **lưới an
> toàn** chứ không phải thứ chạm tới mỗi lần dịch vụ ngủ dậy.

### Hạn chờ ML: 2 giây → 5 giây

§8.1 ghi "Backend đặt **timeout 2 giây**". Đã đổi thành **5 giây**, đọc được
từ biến môi trường `ML_TIMEOUT_MS`. Tài liệu đã sửa theo.

Hai giây đúng cho một dịch vụ **đã nóng sẵn** — trường hợp duy nhất tồn tại
khi cả ba tiến trình chạy trên một máy. Nền tảng lưu trữ cho dịch vụ ngủ khi
rảnh, và riêng việc đánh thức đã tốn:

```
load_active_model, tiến trình nguội     3200 ms   (đo được)
hạn chờ cũ                              2000 ms
```

Hậu quả nếu giữ 2 giây: người đầu tiên xin thực đơn sau mỗi lần dịch vụ ngủ
nhận một thực đơn `rule_based` **mà không được báo gì** — suy giảm âm thầm
đúng là mục đích của cơ chế, nên nó sẽ không kêu. Hỏng theo kiểu không ai
thấy là kiểu khó phát hiện nhất.

**Giá phải trả, nói rõ ra:** hạn chờ này dùng chung cho tám controller, không
riêng màn sinh thực đơn. Màn thực đơn có `_BuildingPlan` nói rõ nó đang làm
gì, nên năm giây ở đó chấp nhận được. Những đường khác — tra cứu món, hạn mức
ngày, xem trước quy tắc — **không có màn chờ như vậy**, và nay chúng suy giảm
chậm hơn trước. Đây là một đánh đổi đã nhận, không phải một chi tiết bị bỏ
quên; nếu nó thành vấn đề thì cách sửa là đặt hạn chờ riêng cho từng đường
chứ không phải hạ lại số chung.

Hạn chờ đọc được từ môi trường vì **con số đúng là thuộc tính của nền tảng,
không phải của tệp mã**. Thời gian khởi động lạnh mỗi nơi một khác, và đo nó
không nên đồng nghĩa với biên dịch lại backend. Giá trị không phải số dương
thì bị bỏ qua, giữ mặc định: một lỗi gõ trong trang cấu hình của nền tảng
không được phép biến hạn chờ thành 0.

Vẫn **không có retry**. Thử lại sẽ đẩy trường hợp xấu nhất lên 10 giây, và
câu trả lời của §8.1 cho một dịch vụ chậm là ngừng hỏi, không phải hỏi lại.

> Cách rẻ hơn vẫn còn đó và chưa làm: **nạp mô hình lúc khởi động** thay vì
> lúc có người gọi, đẩy 3,2 giây về lúc dịch vụ lên. Làm xong thì hạn chờ 5
> giây hiếm khi cần tới. Xem `DEPLOY_CHECKLIST.md` mục 3.1.

### Máy chủ ghi, nhưng app phải đọc lại

`PATCH /meal-plan-items/{id}` với `status = "eaten"` **tự tạo dòng nhật ký**
— §7.6.6: "người dùng không phải nhập lại". Phía app, `markEaten` chỉ gọi
endpoint rồi cập nhật ô trong thực đơn; danh sách `diary` không ai động tới.

Màn nhật ký lại nạp đúng một lần:

```dart
void didChangeDependencies() {
  if (_started) return;
  _started = true;
  _load();
}
```

Tab dựng một lần rồi giữ sống, nên bấm "đã ăn" ở tab thực đơn rồi chuyển
sang tab nhật ký thì `_load()` không chạy lại. Người dùng nhìn vào danh sách
nạp từ lúc chưa ăn gì — **dòng nằm trong `food_diary` suốt, không ai đọc.**

Máy móc để đọc đã có đủ: `AppSession.loadDiary`, `ensureDiaryCovers`,
`DiaryApi.range` đều đúng và đều kiểm qua. Thiếu đúng một lời gọi:

```dart
if (result.diaryEntryCreated) {
  await ensureDiaryCovers(_selectedDay, force: true);
}
```

Đọc lại cả ngày thay vì tự dựng dòng từ response: máy chủ quyết định id,
năng lượng sau khi nhân khẩu phần, và cả việc có tạo dòng hay không.
`SessionScope` là `InheritedNotifier` nên `notifyListeners()` dựng lại mọi
màn đang đọc — không cần màn nhật ký tự biết gì về chuyện này.

Phép kiểm cũ **khẳng định chính cái lỗi**:

```dart
// No second write of its own.
expect(session.diary, isEmpty);
```

Ý định đúng — `markEaten` không được POST thêm dòng thứ hai, vì hai dòng là
đếm đôi bữa ăn trong mọi con số tuân thủ. Nhưng `isEmpty` đạt được vì lý do
sai: rỗng không phải vì không ghi trùng, mà vì chưa bao giờ có ai đổ dữ liệu
vào. Nay tách làm hai điều kiện: số `POST` đúng bằng 1, **và** danh sách phải
có dòng đọc về.

Cùng một họ với lỗi form sửa món ở mục trên: cả hai đều là **app tin vào bản
sao cục bộ của mình thay vì hỏi lại máy chủ**, và cả hai đều lọt qua vì mock
trả lời điều mà máy chủ thật không trả lời.

### §7.11.2 là **thay toàn bộ**, không phải sửa một phần

Thân của `PUT /admin/foods/{id}` là thân của §7.5.3, nên nó mang cả món:
`name`, `categoryId`, `dishRole`, `servingSizeG`, `isActive` đều bắt buộc,
và `nutrition` **thay cả dòng**. Hệ quả nằm trong `AdminFoodController`:

```csharp
nutrition.ProteinG = n.ProteinG ?? 0;   // ba macro NOT NULL -> 0
nutrition.SodiumMg = n.SodiumMg;        // phần còn lại      -> NULL
db.FoodTags.RemoveRange(existing);      // tagIds bỏ qua     -> XÓA SẠCH
```

Dòng thứ ba là dòng đáng sợ nhất: một thân không có `tagIds` xóa **mọi nhãn**
của món, nhãn dị nguyên trong đó. Món mất nhãn "Hải sản" vẫn chạy bình
thường, chỉ là người dị ứng hải sản được gợi ý nó — không lỗi, không log.

Mà §7.11.1 **không cấp nổi** những trường ấy: phần tử của nó là dạng danh
sách của §7.5.1, chỉ có `caloriesKcal` và `servingSizeG`. Nên form sửa buộc
phải **đọc trước, sửa, ghi cả**:

1. Mở form → `GET /foods/{id}` (§7.5.2), lấy đủ số liệu, mô tả và `tags` có
   `id`. Chưa đọc xong thì không cho gõ.
2. Điền sẵn **mọi** ô, không riêng ô trống: người sửa purin cần thấy đạm
   đang là 6.4, vừa để biết món đã đủ phần còn lại, vừa vì con số đó sắp
   được gửi lại.
3. Lưu → đặt số vừa gõ lên trên bản đã đọc, gửi nguyên thân, `tagIds` chép
   lại y nguyên. Ô để trống gửi `null` chứ **không bỏ khóa**: bỏ khóa thì
   bước đọc-sửa-ghi mất tính trung thực, còn gửi `0` thì bộ lọc an toàn tin
   đó là số thật.

Phiên bản đầu của console gửi đúng `{"nutrition": {...}}` và nhận
`400 VALIDATION_FAILED` mọi lần — **nút Lưu chưa từng chạy**. Mười một phép
kiểm vẫn xanh vì mock nhận mọi `PUT`. Nay mock từ chối thân thiếu trường
đúng như máy chủ, và hai phép kiểm mới soát: form điền sẵn số liệu thật, và
thân gửi đi còn `tagIds`.

Một điểm dễ đọc nhầm, không phải lỗi: §7.11.1 **không áp bộ lọc F1 nào cả**.
Không lọc thì nó trả đủ 771 món; 624 là bộ lọc `hasMissingNutrition=true` mà
console mở sẵn. Việc bỏ qua món thiếu số liệu xảy ra ở **bước dựng thực đơn**,
không phải ở danh sách này — câu chữ trên màn đã sửa để nói rõ chỗ đó.

### Trang quản trị là một ứng dụng web riêng, không phải một tab trong app

§7.11 gọi nó là "trang quản trị" ở bốn chỗ, và đó là đúng chữ: nhóm quản trị
là **ngoại lệ duy nhất** của quy tắc "mọi endpoint chỉ thao tác trên dữ liệu
của chính người đang đăng nhập". Một nhóm endpoint đọc và sửa dữ liệu người
khác thì nên có cửa riêng, không phải nằm cách thực đơn của ai đó hai cú chạm
trong app người dùng mang theo người.

Nên có **hai điểm vào trên cùng một `lib/`**:

| | |
|---|---|
| `mobile/lib/main.dart` | app người dùng — Android, iOS |
| `mobile/lib/main_admin.dart` | trang quản trị — web |

Dùng chung `data/api/admin_api.dart`, bốn view và toàn bộ `core/`; không có
bản sao nào. App người dùng **không có** mục quản trị nào cả.

```
flutter run   -d chrome    -t lib/main_admin.dart
flutter build web --release -t lib/main_admin.dart
```

Hai điều kéo theo:

1. **`Program.cs` phải mở CORS cho origin của console.** Nó là một ứng dụng
   trình duyệt thật, nên mọi lời gọi của nó bị trình duyệt hủy trước khi gửi
   nếu origin không có trong danh sách. Đã thêm `8099` cạnh `8088` và `5173`,
   vẫn chỉ trong nhánh `IsDevelopment()`.
2. **Bố cục khác hẳn app.** `DataTable` nhiều cột cho tài khoản và danh mục,
   thanh điều hướng 232 px, nội dung giới hạn 1180 px rồi căn giữa. Form sửa
   là **hộp thoại** chứ không phải bottom sheet, và nút lưu ghim ở chân form:
   một bottom sheet trên cửa sổ rộng đẩy chính nút lưu của nó xuống dưới mép,
   không dựng tới.

Vai trò vẫn không mở thêm gì: mỗi endpoint §7.11 tự kiểm `role` trong token.
Trang này chỉ quyết định cái gì được vẽ. Tài khoản thường tới đúng địa chỉ
console thì nhận một câu từ chối nói rõ lý do, không phải trang trắng.

## 9. Lược đồ đã đổi — ERD trong báo cáo thiếu

Nhánh `feature/app-api-client` sửa CSDL để khớp những gì app hỏi mà server
không có chỗ chứa. ERD và phần mô tả bảng trong báo cáo **chưa có** các cột và
bảng dưới đây:

| Di trú | Thay đổi | Vì sao |
|---|---|---|
| `007_target_weight.sql` | `health_profiles.target_weight_kg DECIMAL(5,2) NULL` + `chk_target_weight` | App hỏi cân nặng mục tiêu ngay ở bước khảo sát, server không có chỗ ghi |
| `008_condition_code.sql` | `conditions.code VARCHAR(40) NOT NULL UNIQUE` | `conditions.id` là `AUTO_INCREMENT` nên **không dùng được làm khóa liên hệ thống**; §7.5.2 đã hứa sẵn `conditionCode: "hypertension"`, và app cùng `mock_rules.dart` đã dùng đúng những chuỗi đó |
| `009_user_food_marks.sql` | bảng mới `user_food_marks (user_id, food_id, kind ENUM('loved','blocked'))` | Dấu trang món (`loved`) và "không gợi ý món này nữa" (`blocked`). Không có bảng nào trong đặc tả nhận được **ý kiến về một món chưa từng ăn** — §7.8.1 cố ý chặn điều đó |

Số chốt sau ba di trú, dùng để soát lại bảng thống kê lược đồ nếu báo cáo có:
**25 bảng · 231 cột · 34 cột khóa ngoại · 19 ràng buộc CHECK** (pin trong
`tools/check/test_schema_build.py`).

Một điểm đáng viết vào chương thiết kế chứ không chỉ sửa ERD: `blocked` là
**bộ lọc cứng**, đặt cùng tầng với luật dị ứng, không phải tín hiệu ML. Lý do
là mọi tín hiệu ML đều mềm — nhãn 0.0 chỉ hạ điểm và món vẫn đủ điều kiện —
nên món người dùng đã từ chối sẽ quay lại ngay khi nhóm vai trò của nó cạn
(`side_protein` có lúc chỉ còn 2 món). Nhưng nó **không** đi vào tập huấn
luyện: `ml/training/build_dataset.py` gọi bộ lọc với `public_only=True` và **không có
`user_id`**, nên sở thích riêng của một người không chạm tới mô hình chung —
và `ml_training_samples.source` vẫn đúng **5 giá trị** như chương 3 ghi.

---

## 10. Nơi kiểm chứng từng dòng trên

| Công cụ | Phủ cái gì |
|---|---|
| `tools/smoke/smoke_backend.py` | 708 phép kiểm · 47 endpoint, chạy thật trên CSDL. Gồm mục preflight CORS: `urllib` không gửi `Origin` và `flutter test` cũng không, nên không phép kiểm nào khác thấy được một origin bị bỏ sót. Bỏ qua mục nào thì dòng kết luận nói rõ, không ký nhận thay |
| `tools/smoke/smoke_ml_api.py` | 227 phép kiểm · 10 endpoint nội bộ |
| `tools/check/check_ml.py` | 287 phép kiểm hàm thuần, gồm mục 12 phân loại lý do F1 |
| `tools/check/check_ml_e2e.py` | 213 phép kiểm trên CSDL nháp, gồm mục 7 đối chiếu `allowed_foods` với `exclusion_reasons` |
| `tools/check/check_step4.py` | 178 phép kiểm Bước 4, gồm mục 16 soát bản sao C# của `MEAL_STRUCTURE`, cả phần **bắt buộc** tách riêng |
| `tools/check/check_energy_cohort.py` | Đo cam kết ±10 % năng lượng trên **toàn cohort** qua `POST /plan`, nhiều lượt rút mỗi người. Ba cổng trên chỉ kiểm trên vài thực đơn chúng tự dựng; đây là phép đo trên cả 50 người |
| `backend/Api.Tests` | 267 test, gồm câu cảnh báo F1, bảng vi chất và vai trò bắt buộc của từng bữa |
| `mobile/tool/smoke_api.dart` | 117 phép kiểm, chạy chính tầng API của app qua socket thật. Chạy trên **Dart thuần**, nên chỉ phủ tới §7.5.2 — xem mục 12 |
| `mobile/test/live_plan_test.dart` | 11 phép kiểm §7.6 qua máy chủ thật. Bỏ qua khi không có `API_BASE_URL`, nên `flutter test` cả thư mục vẫn chạy offline |
| `mobile/test/live_diary_test.dart` | 11 phép kiểm §7.7 + §7.8 qua máy chủ thật, cùng cách bỏ qua |
| `mobile/test/live_account_test.dart` | 8 phép kiểm §7.1.3 · §7.1.5–7.1.7 · §7.2.4 · §7.5.3 · §7.9.1 · §7.10.1. Đọc mã đặt lại ra từ `.mail-outbox` đúng như `smoke_backend.py` |
| `mobile/test` | 327 test, trong đó `step1_parity_test` và `step4_parity_test` so bản Dart với bản Python |
| `tools/data/gen_entities.py` | Đối chiếu entity C# với `db/schema.sql`, cả hai chiều |
| `tools/check/test_schema_build.py` | Dựng lại `db/schema.sql` trên CSDL nháp và chốt số bảng / cột |
