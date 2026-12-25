# nutrition_app

Ứng dụng khuyến nghị thực đơn dinh dưỡng cá nhân hóa — phần giao diện Flutter.

## Hai chế độ, và cách phân biệt mã

App chạy được ở **hai chế độ**, và đó là chủ ý:

| Chế độ | Dữ liệu từ đâu | Dùng khi nào |
|---|---|---|
| **Trực tuyến** | backend ASP.NET Core → MySQL → ML service | chạy thật |
| **Ngoại tuyến** | thuật toán bản Dart + dữ liệu giả, ngay trên máy | không có server: demo, bảo vệ, chạy test |

Chế độ ngoại tuyến **không phải mã chết**. `test/step1_parity_test.dart` và
`test/step4_parity_test.dart` so từng con số của bản Dart với bản Python, nên
nó là một trong ba bản cài đặt của thuật toán được giữ ngang bằng — và là cái
phao cho hôm bảo vệ nếu máy không ra được mạng.

### Quy ước nhãn

Mỗi tệp hoặc mỗi phương thức thuộc **logic nội bộ** mở đầu bằng **một dòng**:

```dart
// OFFLINE: the Dart copy of step 4, held in parity with ml/steps/menu_builder.py.
```

Mã gọi server được dán nhãn đối xứng, để ở những tệp có cả hai thì nhìn là thấy:

```dart
// ONLINE: POST /auth/login — specification §7.1.2.
```

Liệt kê toàn bộ vùng ngoại tuyến bằng một câu lệnh:

```bash
grep -rn "// OFFLINE:" mobile/lib
grep -rn "// ONLINE:"  mobile/lib
```

Quy tắc: `data/recommender/`, `data/rules/` và `data/mock/` là **ngoại tuyến
toàn bộ** — nhãn đặt ở đầu tệp. `data/api/` là **trực tuyến toàn bộ**.
`data/session.dart` có cả hai, nên nhãn đặt trên từng phương thức.

## Chạy

```bash
flutter pub get
flutter test                  # 313 test
flutter run                   # mặc định: chế độ ngoại tuyến
```

Trỏ vào server thật bằng biến môi trường lúc biên dịch:

```bash
flutter run --dart-define=API_BASE_URL=http://10.0.2.2:5055/api/v1
```

`10.0.2.2` là địa chỉ máy chủ nhìn từ máy ảo Android — `localhost` trong máy
ảo là chính nó. Không truyền `API_BASE_URL` thì app ở chế độ ngoại tuyến.

Muốn có nút "Tiếp tục với Google" thì thêm
`--dart-define=GOOGLE_CLIENT_ID=<client ID loại Web>`. Không truyền thì nút
không hiện. Client loại Android phải khai đúng package name và SHA-1 của khóa ký.
Sai một trong hai thì Android báo `canceled`; lý do nằm trong log của app.

Khởi động hai service phía sau:

```bash
python tools/run/run_ml_service.py --port 8077
ML_SERVICE_URL=http://127.0.0.1:8077 python tools/run/run_backend.py --urls http://127.0.0.1:5115
```

### Trên máy ảo Android, không mở backend ra mạng

`10.0.2.2` chỉ tới được khi backend bind `0.0.0.0`, tức **mở ra cả mạng
LAN**. Không cần thế: `adb reverse` nối `localhost` trong máy ảo về loopback
của máy chủ, nên backend vẫn chỉ bind `127.0.0.1`.

```bash
adb reverse tcp:5115 tcp:5115
flutter run -d emulator-5554 \
  --dart-define=API_BASE_URL=http://localhost:5115/api/v1
```

Phải dựng lại `adb reverse` sau mỗi lần khởi động lại máy ảo.

**Android chặn HTTP thuần từ API 28**, nên nếu không có gì thêm thì request
chết ngay trên thiết bị với *"Cleartext HTTP traffic to … not permitted"* —
`package:http` báo thành `ClientException`, và `ApiClient` dịch thành
`NETWORK_UNREACHABLE`, một thông báo đẩy người đọc đi xem đường mạng thay vì
xem chỗ thật. `android/app/src/debug/res/xml/network_security_config.xml` mở
cleartext **chỉ** cho `10.0.2.2`, `localhost`, `127.0.0.1` và **chỉ trong bản
debug**; bản release vẫn chặn, đúng với `https://` mà §2.1 yêu cầu.

Trên máy này `ANDROID_SDK_ROOT` trỏ vào `C:\Android`, một SDK **không có**
`emulator/` lẫn `system-images/`, nên máy ảo không khởi động nổi và
`flutter doctor` báo thiếu Android toolchain. SDK thật ở
`%LOCALAPPDATA%\Android\Sdk`; đặt lại biến đó rồi mới chạy `emulator` và
`flutter`.

## Kiểm chứng tầng mạng trên socket thật

`flutter test` dùng bộ vận chuyển giả, nên nó chỉ chứng minh app tự nhất quán
với chính mình. Để chứng minh app và server **đồng ý với nhau**, có một công
cụ dòng lệnh chạy chính tầng API của app qua socket thật:

```bash
cd mobile && dart run tool/smoke_api.dart --base http://127.0.0.1:5115/api/v1
# 117 phép kiểm
```

Nó dừng ở §7.5.2, và đó là **hệ quả của ràng buộc Dart thuần dưới đây**, không
phải thiếu sót: parser thực đơn nằm ngoài phần Dart thuần. Phần còn lại của §7
được ba bộ kiểm chạy bằng `flutter test` — engine của Flutter có mặt, và socket
của nó là socket thật:

```bash
cd mobile
API_BASE_URL=http://127.0.0.1:5115/api/v1 flutter test \
  test/live_plan_test.dart test/live_diary_test.dart test/live_account_test.dart
# 30 phép kiểm: §7.6 · §7.7 · §7.8 · §7.1.3 · §7.1.5–7.1.7 · §7.2.4 · §7.5.3
#               · §7.9.1 · §7.10.1
```

Không có `API_BASE_URL` thì cả ba tự bỏ qua, nên `flutter test` cả thư mục vẫn
chạy ngoại tuyến và vẫn nhanh. Chúng tìm ra ba lỗi mà bộ vận chuyển giả không
thể thấy — xem `DOC_DEVIATIONS.md` §7.12 và §7.14.

Lưu ý một ràng buộc dễ phá mà khó thấy: `dart run` biên dịch **Dart thuần**, không thấy engine của Flutter. Nên `data/api/` và các model nó dùng (`FoodBrief`) **không được import `package:flutter/...`** — chỉ một trường `Color` trong model là công cụ này hết biên dịch được. Phần trình bày (màu, emoji) nằm ở `core/dish_look.dart` dưới dạng extension.

Nó **để lại một tài khoản** mỗi lần chạy, `dart-*@example.test`, vì §7.1
không có endpoint nào xóa tài khoản. Dọn bằng:

```bash
python -c "import sys; sys.path.insert(0, 'tools'); from smoke_backend import delete_accounts; delete_accounts('dart-xxxx@example.test')"
```
