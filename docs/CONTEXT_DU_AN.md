# Context dự án: vòng mô phỏng persona và huấn luyện

Số liệu tính đến 23/12/2026.

## 1. Mục tiêu

Dự án là ứng dụng gợi ý món ăn có học máy. Hệ thống đang thiếu người dùng thật để giải bài toán cold start và để huấn luyện mô hình. Vòng mô phỏng dùng 20 persona (người dùng giả lập) có khẩu vị riêng. Mỗi persona làm khảo sát khẩu vị, nhận thực đơn, chấm điểm từng món, và gửi đánh giá về backend. Đánh giá đó là dữ liệu cho mô hình.

Các phần đã có:

- Khảo sát khẩu vị cho 20 persona: xong.
- Chạy bù thực đơn, nhật ký và đánh giá theo ngày: một phần, xem mục 3.
- Huấn luyện mô hình trên dữ liệu đánh giá và đo chất lượng: đã làm hai vòng.

## 2. Kiến trúc và dịch vụ

| Thành phần | Vai trò | Nơi chạy |
|---|---|---|
| Backend (ASP.NET, `backend/`) | API cho app và quản trị, ghi CSDL, gọi ML | Cloud Run `datn-api` |
| ML service (Python, `ml/`) | Dựng vector khẩu vị, chấm điểm món, huấn luyện mô hình | Cloud Run `datn-ml`, CPU luôn được cấp |
| CSDL | MySQL, lược đồ trong `db/schema.sql` | Cloud SQL `datn-mysql` (db-f1-micro), CSDL `nutrition_rec` |
| n8n | Chạy persona mô phỏng: đánh giá theo ngày, huấn luyện | n8n Cloud (gói dùng thử, sắp hết hạn) |
| Gemini | Sinh đánh giá của persona | Google AI Studio |
| App di động | Giao diện người dùng | `mobile/` (Flutter) |

## 3. Trạng thái vòng mô phỏng

- **Persona:** 20 tài khoản `persona.p01` đến `persona.p20` đều đã làm khảo sát khẩu vị. Đợt chạy bù hiện dùng 15 người đầu (p01–p15).
- **Ngày đã chạy bù:**
  - 29/11–06/12: xong.
  - 25/11–28/11: xong.
  - 07/12–14/12: xong.
  - 15/12–23/12: **chưa chạy**.
- **Tập dữ liệu huấn luyện:**

| Tập | Số mẫu | Mô hình | Trạng thái |
|---|---|---|---|
| `r12160030` | 4.356 | `gb-r12160030-1` | **Đang kích hoạt** |
| `r12231404` | 4.627 | `gb-r12231404-1` | Đã huấn luyện, chưa kích hoạt |

- **Kết quả đánh giá** (5 fold, chia theo người, trung bình ± độ lệch):

| Mô hình | nDCG@5 (`ml`) | Precision@5 | AUC | F1 |
|---|---|---|---|---|
| `gb-r12160030-1` | 0,828 ± 0,034 | 0,909 ± 0,045 | 0,704 ± 0,053 | 0,863 ± 0,010 |
| `gb-r12231404-1` | 0,838 ± 0,027 | 0,917 ± 0,042 | 0,718 ± 0,052 | 0,873 ± 0,007 |

  - Gợi ý theo khẩu vị (`content_based`) đạt nDCG@5 khoảng 0,83–0,84. Gợi ý theo độ phổ biến (`popularity`) đạt khoảng 0,64. Chênh lệch khoảng +0,19.
  - Chênh lệch giữa hai mô hình nhỏ hơn độ lệch giữa các fold. Chưa đủ để kết luận mô hình mới tốt hơn.
  - Điểm đã ghi vào `ml_evaluations`, mỗi mô hình 275 dòng.

## 4. API backend

Gốc: `https://datn-api-891395513348.asia-southeast1.run.app/api/v1`. Mọi API trừ đăng nhập và đăng ký cần header `Authorization: Bearer <accessToken>`.

| Việc | Phương thức, đường dẫn | Body hoặc query | Ghi chú |
|---|---|---|---|
| Đăng nhập | `POST /auth/login` | `{email, password}` | Trả `accessToken` (JWT). |
| Đăng ký | `POST /auth/register` | `{email, password, displayName}` | Mật khẩu từ 8 ký tự, có cả chữ và số. Trùng email trả 409. |
| Hồ sơ sức khỏe | `PUT /profile` | `{gender, dateOfBirth, heightCm, weightKg, targetWeightKg?, activityLevel, goal}` | Tuổi 13–100. `gender`: male, female, other. `activityLevel`: sedentary, light, moderate, active, very_active. `goal`: lose_weight, maintain, gain_weight, healthy_eating. |
| Bệnh và dị ứng | `PUT /profile/conditions` | `{conditions:[{conditionId, severity, note?}]}` | Thay toàn bộ danh sách. `severity`: mild, moderate, severe. Lấy `conditionId` từ `GET /conditions`. |
| Khảo sát khẩu vị | `GET /onboarding/survey?size=30` | | Trả `sessionId` và 30 món. |
| Gửi khảo sát | `POST /onboarding/survey` | `{sessionId, swipes:[{foodId, action}]}` | `action`: like, dislike, neutral, unknown. Cần tối thiểu 20 lượt có ý kiến. Chỉ làm một lần; lần sau trả 409. |
| Thực đơn ngày | `GET /meal-plans?date=YYYY-MM-DD&autoGenerate=true` | | ML sinh thực đơn. Chưa có hồ sơ thì trả 409 `PROFILE_REQUIRED`. |
| Ghi nhật ký | `POST /food-diary` | `{foodId, ateOn, mealType, servingSizeG?}` | `mealType`: breakfast, lunch, dinner, snack. Không ghi ngày tương lai. Món đã có trong bữa đó trả 409. |
| Đánh giá món | `POST /feedbacks` | `{foodId, rating (1–5), comment?}` | Món phải đã có trong thực đơn và đã ghi nhật ký. Trả 201 kèm `profileUpdated`. |
| Dựng tập dữ liệu (quản trị) | `POST /admin/models/dataset` | `{version?}` (tối đa 15 ký tự) | 202, chạy nền. Trùng version trả 409. |
| Huấn luyện (quản trị) | `POST /admin/models/train` | `{datasetVersion, algorithm?, activate?}` | 202, chạy nền. `activate` mặc định là false. Cần quyền admin. |

Lưu ý khi gọi:

- **202 chỉ nghĩa là đã nhận việc.** Dựng tập dữ liệu và huấn luyện chạy nền, có thể mất vài phút. Kiểm tra bảng `ml_models` để biết đã xong chưa.
- Từ bản triển khai ngày 23/12, đánh giá được đưa vào vector khẩu vị. `profileUpdated: true` nghĩa là vector được dựng lại trong lần gọi đó.
- Chưa kiểm tra endpoint công khai nào trả giới hạn theo ngày (`daily-limits`).

## 5. Ràng buộc và điều cần tránh

- **Không chạy `db/schema.sql` trên CSDL có dữ liệu.** Dòng đầu là `DROP DATABASE`.
- **Không đưa khóa, mật khẩu hay service account vào mã, log hoặc chat.** Hiện có key Gemini và mật khẩu admin nằm trong node n8n. Cần thay trước khi chia sẻ rộng.
- **Tài khoản persona là dữ liệu thật trong CSDL production.** Đánh giá và nhật ký đã ghi là vĩnh viễn. Trước khi xóa, cần sao lưu.
- **Dữ liệu mô phỏng phải được gắn nhãn** khi báo cáo, theo quyết định trong `DEPLOY_CHECKLIST.md`.
- **Khảo sát chỉ làm một lần cho mỗi tài khoản.** Muốn làm lại phải can thiệp CSDL.
- **Tập dữ liệu huấn luyện đóng băng theo version.** Không ghi đè version đã có.
- **Mô hình học máy chỉ được dùng khi người dùng có đủ tín hiệu.** Dưới 30 tín hiệu thì dùng gợi ý theo khẩu vị (`content`). Từ 30 đến 100 thì trộn dần (`hybrid`). Trên 100 thì dùng mô hình (`ml`).
- **CSDL db-f1-micro có CPU bị giới hạn.** Khi chạy nhiều việc cùng lúc, đã quan sát lỗi 503 ở `meal-plans` và 500 ở `login` (23/12).

## 6. Việc đang dở và việc tiếp theo

- **Chạy bù 15/12–23/12.** Workflow n8n "Persona daily rating (backfill)", id `dngjt4kgPyZGGmlA`. Đặt `DAYS = 9`, `END_OFFSET = 0` ở node `Days`, rồi chạy. Chưa chạy.
- **Quyết định kích hoạt:** dùng `gb-r12231404-1` hay giữ `gb-r12160030-1`. Chưa có quyết định.
- **Quyết định nâng cấp Cloud SQL** tạm thời trong lúc chạy đợt cuối. Chưa có quyết định.
- **Gói n8n dùng thử sắp hết hạn.** Cần chuyển sang n8n tự host, gói trả phí, hoặc Python với Task Scheduler để tiếp tục.
- **Chưa làm:** đánh giá cho đợt 15/12–23/12 và số liệu tương ứng.
