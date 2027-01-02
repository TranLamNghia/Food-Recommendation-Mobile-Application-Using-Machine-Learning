# Ứng dụng khuyến nghị thực đơn dinh dưỡng cá nhân hóa bằng Machine Learning

Đồ án tốt nghiệp — *"Ứng dụng di động khuyến nghị thực đơn dinh dưỡng cá nhân
hóa bằng học máy dựa trên lịch sử người dùng và mục tiêu sức khỏe"*.

Tệp này là **bản đồ**: cái gì nằm ở đâu, chạy bằng lệnh nào, và đang triển khai
tới đâu. Phần giải thích *vì sao* nằm trong `docs/` — xem mục cuối.

---

## Bài toán, trong một đoạn

> Với người dùng này, dựa trên hồ sơ sức khỏe và những món họ từng thích hoặc
> không thích, **tổ hợp món nào** vừa hợp khẩu vị, vừa thỏa hạn mức năng lượng
> và tỷ lệ dinh dưỡng theo mục tiêu?

Điểm dễ hiểu nhầm nhất: đây **không phải bài toán xếp hạng món đơn lẻ**. Đầu ra
là một **thực đơn** — tập món cho các bữa trong ngày, phải cân đối như một tổng
thể. Xếp hạng chỉ là bước trung gian.

---

## Bốn khối

| Khối | Thư mục | Công nghệ | Quy mô |
|---|---|---|---|
| Ứng dụng di động | `mobile/` | Flutter | 104 tệp · 30.412 dòng Dart |
| API nghiệp vụ | `backend/Api/` | ASP.NET Core 10 | 92 tệp · 20.574 dòng C# |
| Dịch vụ học máy | `ml/` | Python · FastAPI · scikit-learn | 23 tệp · 10.610 dòng |
| Cơ sở dữ liệu | `db/` | MySQL 8 | 25 bảng |
| Công cụ vận hành | `tools/` | Python | 70 tệp · 34.164 dòng |

`backend/Api/` theo **Vertical Slice Architecture**, không phải Clean
Architecture: mỗi thư mục là một lát nghiệp vụ trọn vẹn (`Auth/`, `Planning/`,
`Diary/`, `Admin/`, `Onboarding/`…), chứa cả controller lẫn truy vấn của chính
nó. Lý do chọn như vậy — và vì sao *không* nên chuyển sang Clean Architecture ở
quy mô này — ghi trong `REFACTOR_PLAN.md`.

---

## Thuật toán sinh thực đơn — bốn bước

```
BƯỚC 1  Hạn mức năng lượng      hồ sơ → BMI, BMR, TDEE → hạn mức từng bữa   O(1)
   ↓
BƯỚC 2  Bộ lọc F1               toàn bộ món → tập ứng viên an toàn          O(n)
   ↓                            dị ứng · chế độ ăn · bệnh lý · món bị chặn
BƯỚC 3  Chấm điểm ưa thích      ứng viên → điểm [0,1] mỗi món               O(n)
   ↓                            ←────────── ĐÂY LÀ PHẦN HỌC MÁY
BƯỚC 4  Chọn tổ hợp             điểm → THỰC ĐƠN từng bữa        O(K · |S| · n)
```

**Chỉ Bước 3 là học máy.** Ba bước còn lại là công thức dinh dưỡng, luật an toàn
và bài toán tối ưu tổ hợp. Nói rõ điều này khi báo cáo sẽ tránh được câu hỏi
*"vậy học máy nằm ở đâu?"*.

### Mỗi bước nằm ở đâu — và vì sao có bản sao

Đây là chỗ dễ trình bày sai nhất, nên ghi đúng theo mã:

| Bước | Bản chuẩn | Bản sao, và lý do tồn tại |
|---|---|---|
| 1 | `tools/data/gen_step1_cases.py` (tham chiếu) | `Nutrition/NutritionTargets.cs` (máy chủ) · `health_profile.dart` (app hiện số ngay) |
| 2 | `ml/steps/f1_filter.py` | — |
| 3 | `ml/steps/serve.py` | — |
| 4 | `ml/steps/menu_builder.py` | `menu_builder.dart` (thực đơn **ngoại tuyến** khi mất mạng) · `MealStructure.cs` (cấu trúc bữa) |

Backend **không tự chấm điểm**: `Planning/MealPlanController.cs` gọi
`ml.PlanAsync` sang dịch vụ ML (`backend/Api.Infrastructure/Ml/MlClient.cs`). Đặc tả
`SYSTEM_ARCHITECTURE.md` §3 vẽ Bước 2 và 4 nằm ở Backend — **mã thì không**, cả
hai ở trong `ml/`.

Bản sao là nợ có ý thức, nên có phép kiểm canh:

| Phép kiểm | Canh cái gì |
|---|---|
| `check_be_parity.py` | Bước 1 ra **cùng một con số** ở cả ba bản |
| `check_feature_parity.py` | không gian đặc trưng Python ≡ Dart |
| `check_step4_parity.py` | bộ dựng thực đơn Python ≡ Dart |

Lý do phải canh bằng phép kiểm chủ động: khi hai bản lệch nhau, **không gì báo
lỗi cả**. Mô hình vẫn chạy, vẫn trả điểm — điểm chỉ đơn giản là sai.

### Bước 3 chạy theo ba giai đoạn

| Giai đoạn | Khi nào | Cách chấm |
|---|---|---|
| 0 — nguội | chưa có tín hiệu nào | độ phổ biến (`ml/steps/popularity.py`) |
| 1 — Rocchio | ít tín hiệu | vector sở thích cá nhân (`ml/core/rocchio.py`) — **không** phải học máy |
| 2 — lai | đủ tín hiệu | mô hình toàn cục trộn với Rocchio |

## Vòng lặp học

```
người dùng vuốt / đánh giá / ăn / thay món
        ↓
   interactions, feedbacks, food_diary   (MySQL)
        ↓
   build_dataset  →  train  →  evaluate   (tools/ops/retrain.py)
        ↓
   ml_models (is_active = 0)   ←── KHÔNG tự kích hoạt
        ↓
   người vận hành xem số rồi mới bật
```

Tự động hóa bằng **Cloud Run Job + Cloud Scheduler**, Chủ nhật 03:00 giờ Việt
Nam. Job chỉ *tạo và đo* mô hình mới; kích hoạt là thao tác tay có chủ ý — một
lịch tự kích hoạt có thể đẩy mô hình tệ hơn lên production lúc ba giờ sáng mà
không ai biết.

---

## Chạy trên máy

Cần: .NET 10 SDK, Flutter, Python 3.11, MySQL 8. Khóa bí mật đọc từ `.env`
(xem `.env.example`) — **không bao giờ** commit tệp này, kho mã là public.

```bash
# 1. Cơ sở dữ liệu   (CẢNH BÁO: dòng 16 của schema.sql là DROP DATABASE)
python tools/run/run_sql.py db/schema.sql
python tools/run/run_sql.py db/seed.sql --database nutrition_rec

# 2. Ba tiến trình, mỗi cái một cửa sổ
python tools/run/run_ml_service.py    # FastAPI  → http://localhost:8000
python tools/run/run_backend.py       # ASP.NET  → http://localhost:5000/api/v1
cd mobile && flutter run              # ứng dụng

# Trang quản trị (Flutter web, cổng 8088 — cổng này đã ghi sẵn trong CORS)
cd mobile && flutter run -d chrome --web-port 8088 -t lib/main_admin.dart
```

Swagger UI nằm ở **`/docs`** (không phải `/swagger`), đọc tài liệu từ
`/openapi/v1.json`. Trang này mở cả ở production — nó không lộ dữ liệu gì: mọi
endpoint được bảo vệ vẫn đòi token.

---

## Bộ kiểm

Chạy lại ngày **18/12/2026**, tất cả xanh:

| Lệnh | Kết quả |
|---|---|
| `dotnet test backend/Api.Tests/Api.Tests.csproj` | 340 |
| `cd mobile && flutter test` | 341 (+6 bỏ qua) |
| `python tools/check/check_ml.py` | 300 |
| `python tools/check/check_ml_e2e.py` | xanh |
| `python tools/check/check_paths.py` | 2 chỗ, cả hai nằm trong `data/foods/README.md` |
| `python tools/check/check_docs_sync.py` | 5 nguồn số liệu khớp |

Hai bộ dưới đây cần **ba tiến trình đang chạy**, nên không nằm trong lần đo trên
— số gần nhất ghi ở `DEPLOY_CHECKLIST.md`:

| Lệnh | Số gần nhất |
|---|---|
| `python tools/smoke/smoke_ml_api.py` | 233 · 11 endpoint |
| `python tools/smoke/smoke_backend.py` | ~708 · 47 endpoint |

Một lưu ý khi đọc kết quả: `check_ml_e2e.py` in ra nhiều chỉ số, và tự nó kết
lại rằng *mọi con số phía trên đến từ dữ liệu giả, không phải kết quả thực
nghiệm*. Đừng mang những số đó vào Chương 4 — số thực nghiệm nằm trong bảng
`ml_evaluations`.

## Đang triển khai

| Dịch vụ | Địa chỉ | Ghi chú |
|---|---|---|
| `datn-api` | Cloud Run `asia-southeast1` | nối Cloud SQL qua socket |
| `datn-ml` | Cloud Run `asia-southeast1` | **đóng** — chỉ `datn-api` gọi được, bằng ID token |
| `datn-admin` | Cloud Run `asia-southeast1` | Flutter web tĩnh, nginx |
| `datn-mysql` | Cloud SQL MySQL 8 | `db-f1-micro`, 10 GB |
| `datn-retrain` | Cloud Run Job | Scheduler gọi, CN 03:00 ICT |

Tài liệu API chạy thật, mở được từ trình duyệt:
**`https://datn-api-7ewzqkmzhq-as.a.run.app/docs`** — 40 đường dẫn, **50
endpoint**. Trang này tiện khi cần chỉ cho người khác xem hệ thống có gì mà
không phải dựng máy.


Mật khẩu CSDL nằm trong **Secret Manager**, đi thẳng vào tiến trình, không qua
biến môi trường và không qua tay người.

Ảnh 771 món lưu trên **Cloudinary**; CSDL chỉ giữ URL. Chuỗi `f_auto,q_auto,w_600`
nhúng trong URL nên cùng một đường dẫn trả JPEG cho Android và WebP cho Chrome.
Ảnh **sinh bằng AI, là ảnh minh họa** — giao diện tự nói ra điều đó
(`DishImageNotice`), không để hội đồng phải hỏi.

---

## Đọc tiếp

| Tệp | Nội dung |
|---|---|
| `docs/CONTEXT_CORE.md` | **đọc trước tiên** — bài toán, cơ chế vuốt, trọng số tín hiệu |
| `docs/SYSTEM_ARCHITECTURE.md` | bốn bước, khởi đầu nguội, luồng dữ liệu |
| `docs/ML_PIPELINE.md` | vector đặc trưng, ba giai đoạn, đánh giá, phạm vi thực nghiệm |
| `docs/DATABASE_DESIGN.md` | 25 bảng, kèm lý do từng ràng buộc |
| `docs/API_SPECIFICATION.md` | 54 endpoint công khai + 11 nội bộ |
| `docs/ERD_TIENG_VIET.md` | sơ đồ quan hệ |
| `DEPLOY_CHECKLIST.md` | từng bước triển khai, và số đo thật |
| `DOC_DEVIATIONS.md` | chỗ mã **khác** đặc tả, và vì sao |

---

## Hạn chế đã biết

Nói ra để không ai phải tự phát hiện:

- **Màn vuốt không có nút hoàn tác.** Thuần cử chỉ, nên một cú vuốt lỡ tay đi
  thẳng vào tập huấn luyện. Đánh đổi có chủ ý; nhiễu từ nguồn này đã bị hạ
  trọng số sẵn (0,7 so với 1,0 của đánh giá sao).
- **Ảnh món là ảnh AI minh họa**, không phải ảnh chụp món thật.
- **Thực đơn sinh theo từng ngày**, không có dải trượt quá 7 ngày — giống
  MealBird, là chủ ý chứ không phải thiếu.
