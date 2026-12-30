# Checklist đưa hệ thống lên mạng

Tệp này viết cho người sắp bấm nút, không phải cho người đọc kiến trúc. Mỗi
mục có đủ bốn phần: **làm gì**, **vì sao**, **gõ gì**, **biết xong khi nào**.

Chưa có mục nào được làm. Đánh dấu `[x]` khi xong.

Mọi con số trong tệp này đều đo được trên máy, không phải ước lượng. Chỗ nào
tôi chưa đo thì tệp nói thẳng là chưa biết.

---

## Hiểu hệ thống trong ba mươi giây

Hiện tại có **ba tiến trình** phải cùng sống, cộng một CSDL:

```
điện thoại  ──HTTPS──>  Backend (.NET)  ──HTTP──>  ML Service (Python)
                             │                          │
                             └──────> MySQL <───────────┘
```

Điều này quan trọng vì nó quyết định hóa đơn và độ khó: **không phải một
ứng dụng, mà ba thứ phải chạy cùng lúc.** Mọi nền tảng tính tiền theo số
thứ đang chạy.

Trang quản trị là thứ thứ tư, nhưng nó chỉ là tệp tĩnh — rẻ và dễ.

---

## Phần 0 — Quyết định trước khi gõ phím

### [x] 0.1 Chọn nhà cung cấp — **Railway**

Bạn nhắc tới ba cái. Khác nhau ở chỗ này:

| | MySQL sẵn | chạy được Python | ghi chú |
|---|---|---|---|
| **Railway** | ✔ | ✔ | hợp nhất với dự án này |
| Google Cloud | ✔ (Cloud SQL) | ✔ | mạnh nhất, cấu hình nhiều nhất |
| Cloudflare | ✘ | ✘ (Workers không chạy .NET/Python thường) | phải tách CSDL đi chỗ khác |

**Khuyến nghị: Railway.** Lý do không phải vì nó tốt nhất, mà vì nó là nơi
duy nhất trong ba cái cho bạn đặt **cả ba tiến trình và MySQL cạnh nhau**,
không phải ghép ba dịch vụ của ba nơi.

Cloudflare vẫn dùng được, nhưng cho **trang quản trị** — xem mục 4.1.

> Chưa chọn xong thì đừng làm tiếp. Các mục sau viết theo Railway; đổi nhà
> cung cấp thì lệnh đổi nhưng ý nghĩa từng mục giữ nguyên.

### [x] 0.2 Chấp nhận là sẽ tốn tiền

Ba tiến trình chạy liên tục. Gói miễn phí của mọi nền tảng đều **cho service
ngủ khi rảnh** — và chuyện ngủ đó gây ra lỗi thật, xem mục 3.1.

**Đồng hồ đã chạy:** Railway hiện báo `30 days or $5.00 left`. Đó là hạn dùng
thử, và MySQL mới là **một** trong bốn thứ sẽ chạy. Backend, ML service và
trang quản trị chưa lên.

Đáng tính trước, vì nếu hết tiền giữa tuần bảo vệ thì cả hệ thống tắt.

---

## Phần 1 — CSDL

### [x] 1.1 Tạo MySQL trên nền tảng

**Vì sao:** backend và ML service đều đọc thẳng CSDL. Không có nó thì không
có gì chạy.

**Biết xong khi nào:** có đủ năm giá trị trong tay — host, port, user,
password, tên CSDL.

### [x] 1.2 Dựng lược đồ — ĐỌC KỸ MỤC NÀY

**Nguy hiểm:** `db/schema.sql` **dòng 16 là `DROP DATABASE IF EXISTS
nutrition_rec`**. Chạy nhầm tệp này lên CSDL đang có dữ liệu là xóa sạch,
không hỏi lại.

**Làm gì:** không chạy thẳng tệp đó. Dùng công cụ của dự án, nó dựng trên
CSDL nháp rồi mới đối chiếu:

```bash
python tools/check/test_schema_build.py
```

Khi dựng lên CSDL thật trên mạng, **xóa hai dòng 16–17 trước**, vì CSDL đã
do nền tảng tạo sẵn.

**Biết xong khi nào:** `check_docs_sync` xanh khi trỏ vào CSDL mới.

> **Xong 09/12.** Dự án `reliable-unity`, môi trường `production`, service
> MySQL trạng thái Online, có `mysql-volume`. Đối chiếu bảng:
>
> ```
> db/schema.sql   25 bảng
> Railway         25 bảng
> thiếu: không · thừa: không
> ```
>
> Khớp chính xác. Lược đồ đã lên đúng.
>
> Nhưng **lược đồ không phải dữ liệu**: 25 bảng rỗng cũng cho ra đúng hình
> này. Mục 1.3 bên dưới mới là phần có dữ liệu, và nó chưa được kiểm.

### [x] 1.3 Nạp dữ liệu danh mục

771 món, 13 bệnh lý, 20 quy tắc, bảng tham chiếu RDA. Không có chúng thì
app đăng nhập được nhưng không sinh nổi thực đơn.

**Kiểm trước khi làm tiếp.** Mở tab **Console** trên Railway, chạy:

```sql
SELECT
  (SELECT COUNT(*) FROM foods)            AS mon,
  (SELECT COUNT(*) FROM food_nutrition)   AS dinh_duong,
  (SELECT COUNT(*) FROM conditions)       AS benh_ly,
  (SELECT COUNT(*) FROM condition_rules)  AS quy_tac,
  (SELECT COUNT(*) FROM rda_reference)    AS rda,
  (SELECT COUNT(*) FROM tags)             AS nhan;
```

Trên máy đang là:

```
mon 771 · benh_ly 13 · quy_tac 20 · rda 204
```

Ra 0 hết nghĩa là mới có lược đồ, chưa có dữ liệu — app sẽ đăng nhập được
nhưng **không sinh nổi thực đơn nào**, vì Bước 4 không có món để chọn.

**Chưa biết:** đường nạp nhanh nhất lên CSDL ở xa.

### [x] 1.4 Mang 50 tài khoản mô phỏng lên — và nói rõ chúng là mô phỏng

**Quyết định: mang lên, và để hệ thống tự khai báo.**

Không mang thì `n_signals = 0`, giai đoạn `cold`, mô hình không có gì để
học, `generationSource` là `rule_based` mãi — đồ án về máy học mà phần máy
học không chạy.

Nguy hiểm thật không nằm ở việc 50 tài khoản đó tồn tại. Nó nằm ở chỗ
**trình bày chúng như người thật**. Nguồn gốc của chúng:

```
hồ sơ cơ thể     ObesityDataSet — bộ dữ liệu công bố, 75% là SMOTE nội suy
lựa chọn món     mô phỏng, 50 × 45 = 2250 lượt, gen_taste_vectors.py
phương pháp      ML_PIPELINE.md §11.4 "dùng khi chưa có dữ liệu người thật"
```

Phương pháp **đã viết trong báo cáo**. Thứ chịu được soi là phương pháp
được ghi rõ; thứ không chịu được là một màn hình ghi "51 người dùng" rồi
bị hỏi "51 người này là ai".

**Đã làm:** màn thống kê tách đôi con số ngay trên thẻ đếm tổng, kèm tên
nguồn và số mục tài liệu. Dùng tham số `q` của §7.11.3, một lời gọi thêm,
**không sửa backend, không lệch đặc tả**.

### [ ] 1.4b Nên có vài người thật

Đây mới là câu trả lời thẳng cho "lấy dữ liệu từ ai". Kho mã đã có sẵn:

```bash
python tools/data/make_survey_deck.py     # in phiếu
python tools/data/import_swipes.py ...    # nhập một phiếu đã điền
```

Hiện **chưa có phiếu nào** — cả 50 đều là `mophong-*`. Năm đến mười người
thật đủ đổi hẳn câu trả lời trước hội đồng:

> Mô hình huấn luyện trên 50 hồ sơ mô phỏng từ ObesityDataSet vì chưa đủ
> người dùng thật — phương pháp ở §11.4. Ngoài ra có N phiếu khảo sát
> thật, dùng để kiểm chứng.

Việc này **bạn làm**, tôi không thay được: cần người thật điền phiếu.

## Phần 2 — Khóa bí mật

### [x] 2.1 Hiểu vì sao mục này tồn tại

Kho mã này **công khai**. Có bốn khóa, và không khóa nào được nằm trong mã:

| khóa | dùng để | lộ ra thì sao |
|---|---|---|
| `JWT_SIGNING_KEY` | ký token đăng nhập | ai cũng ký được token giả, vào tài khoản bất kỳ |
| `ML_INTERNAL_KEY` | backend chứng minh với ML service | ai cũng gọi thẳng ML, mà ML đọc cả bảng `users` |
| `MYSQL_PASSWORD` | vào CSDL | mất tất cả |
| `USDA_API_KEY` | tra cứu dinh dưỡng | nhẹ nhất, nhưng vẫn là của bạn |

### [x] 2.2 Đổi cách sinh khóa

**Vấn đề:** hiện `tools/run/run_backend.py` sinh `JWT_SIGNING_KEY` rồi **ghi vào
tệp `.env`**. Trên nền tảng không có tệp `.env`, và hệ thống tệp thường bị
xóa mỗi lần khởi động lại.

**Làm gì:** sinh khóa **một lần trên máy bạn**, rồi dán vào phần biến môi
trường của nền tảng.

```bash
python -c "import base64,secrets; print(base64.b64encode(secrets.token_bytes(48)).decode())"
```

**Biết xong khi nào:** backend khởi động trên mạng mà không ghi tệp nào.

> Khóa trên máy và khóa trên mạng **phải khác nhau**. Dùng chung là một lần
> lộ thì mất cả hai.

### [x] 2.3 Backend và ML phải có cùng `ML_INTERNAL_KEY`

Backend gửi nó trong header `X-Internal-Key`; ML service kiểm. Lệch một ký
tự là mọi lời gọi sinh thực đơn hỏng.

---

## Phần 3 — Ba tiến trình

### [x] 3.1 Xử chuyện ML service ngủ dậy — MỤC KHÓ NHẤT

**Hiện tượng sẽ gặp:** người dùng đầu tiên sau mỗi lúc hệ thống rảnh bấm
"Xem thực đơn hôm nay" và nhận lỗi. Lần thứ hai thì được.

**Vì sao:**

```
backend chờ ML tối đa          2000 ms   (MlOptions.cs dòng 50)
ML nạp mô hình lần đầu          3200 ms   (đo được, tiến trình nguội)
```

3200 > 2000. Nền tảng cho service ngủ khi rảnh, nên mỗi lần ngủ dậy là một
lần vượt hạn. Backend trả `503 ML_UNAVAILABLE`.

**Quan trọng:** đây **không phải lỗi mới**. Trên máy bạn nó không xuất hiện
vì tiến trình chạy liên tục, mô hình nạp sẵn trong bộ nhớ. Lên mạng mới lộ.

**Đã làm — nới hạn chờ lên 5000 ms.** Bạn quyết, lý do: màn thực đơn đã có
màn chờ nói rõ nó đang dựng gì, nên năm giây ở đó không phải là màn hình
treo.

```
MlOptions.TimeoutMs   2000 → 5000      (§8.1 đã sửa theo)
biến môi trường       ML_TIMEOUT_MS    đổi được, không cần biên dịch lại
```

Hạn chờ đọc được từ môi trường vì mục này bắt **đo lại** sau khi lên nền
tảng — mà đo xong không nên phải dựng lại backend để thử một con số.

**Giá phải trả, cần biết:** hạn chờ dùng chung cho **tám** controller, không
riêng màn thực đơn. Ba đường sau gọi ML mà **không có màn chờ** như vậy, nên
chúng suy giảm chậm hơn trước:

- tra cứu độ an toàn của món (màn chi tiết món)
- hạn mức dinh dưỡng ngày (màn nhật ký)
- xem trước quy tắc (trang quản trị)

Chấp nhận được, nhưng nếu thành vấn đề thì cách sửa là **đặt hạn chờ riêng
cho từng đường**, không phải hạ lại số chung.

### [x] 3.1b Nạp mô hình lúc khởi động

**Xong 11/12, và đã đo lại như mục này yêu cầu.**

Đo mới cho thấy nguyên nhân khác dự đoán ban đầu: đọc tệp mô hình chỉ tốn
**52 ms**, phần đắt là `import sklearn` — mà sklearn không được import ở đâu
trên đường phục vụ, nó chui vào khi joblib giải nén mô hình.

```
trước:  load_active_model lần đầu     1 269 ms   (10 500 ms khi đĩa nguội)
sau:    /health lời gọi đầu              132 ms
        load_active_model lần 2            1 ms
```

Mô hình nay nạp trong `lifespan` lúc khởi động, và được giữ lại giữa các lời
gọi với khóa `(id, artifact_path)` đọc lại từ CSDL mỗi lần — để quản trị
viên đổi mô hình thì cache buông ngay.

Hạn chờ 5 giây giữ nguyên, nhưng nay là **lưới an toàn** chứ không phải thứ
chạm tới mỗi lần dịch vụ ngủ dậy.

### [x] 3.2 Backend phải đọc cổng từ biến môi trường

**Xong 09/12.** Luật nằm trong `Api/Http/ListenAddress.cs` để phép kiểm với
tới được, `Program.cs` chỉ gọi nó.

```
PORT=8080, không ai nói gì khác   → http://0.0.0.0:8080
có --urls hoặc ASPNETCORE_URLS    → giữ nguyên, PORT bị bỏ qua
PORT = 0, -1, 65536, "8080x"      → bỏ qua, giữ mặc định
```

Trường hợp `PORT=0` là trường hợp đáng sợ nhất và dễ bỏ sót: `0.0.0.0:0`
**không báo lỗi**, nó chiếm một cổng ngẫu nhiên. Dịch vụ khởi động, báo
thành công, và không phục vụ ai. Một lỗi gõ trong trang cấu hình không được
phép làm điều đó.

11 phép kiểm mới, `dotnet test` 283.

### [x] 3.3 ML service cũng vậy

**Xong 09/12.** Kiểm bằng cách chạy thật, bốn trường hợp:

```
không có PORT (máy này)     → 127.0.0.1:8000     giữ nguyên như cũ
PORT=7788                   → 0.0.0.0:7788       cổng nền tảng cấp
PORT=7788 + --port 9000     → 0.0.0.0:9000       cờ gõ tay thắng
PORT=7788 + --host 127.0.0.1→ 127.0.0.1:7788     cờ gõ tay thắng
```

Nó cũng tự đổi sang `0.0.0.0` khi thấy `PORT`: trong container,
`localhost` là chính container, còn proxy chuyển tiếp thì ở ngoài — nghe
loopback ở đó là không phục vụ ai.

### [x] 3.4 Backend gọi ML bằng địa chỉ nào

Trên máy là `http://127.0.0.1:8077`. Trên nền tảng, hai service là hai máy
khác nhau — phải là địa chỉ nội bộ nền tảng cấp, đặt qua `ML_SERVICE_URL`.

> Ghi nhớ cũ vẫn đúng: **không dùng `localhost`**, dùng số IP. Trên máy,
> `localhost` mất 2,19 giây để phân giải còn `127.0.0.1` mất 0,14 giây — mà
> hạn chờ chỉ có 2 giây.

---

## Phần 4 — Hai giao diện

### [x] 4.1 Trang quản trị

Đây là **tệp tĩnh**, dựng sẵn rồi tải lên. Rẻ và dễ nhất trong cả tệp này.

```bash
cd mobile
flutter build web --release -t lib/main_admin.dart \
  --dart-define=API_BASE_URL=https://<backend>/api/v1
cd ..
rm -rf deploy/admin/web && cp -r mobile/build/web deploy/admin/web
gcloud run deploy datn-admin --source deploy/admin --region asia-southeast1
python tools/check/check_admin_bundle.py --write
```

Nó chạy trên **Cloud Run**, không phải một dịch vụ trang tĩnh, và lý do nằm
trong `deploy/admin/Dockerfile`: mọi bucket Cloud Storage dùng chung một tên
máy chủ, nên mở CORS cho trang quản trị sẽ là mở cho mọi trang ai đó đặt
trên Cloud Storage. Một service Cloud Run có tên máy chủ riêng, nên
`CORS_ORIGINS` kể đúng một origin — xem 4.2 ngay dưới.

Dòng cuối không bỏ được. Trang này nằm ngoài CI/CD (xem `docs/CICD.md`), và
`check_admin_bundle.py --write` là thứ ghi lại bundle trên Cloud Run được
dựng từ commit nào. Chạy nó **sau** khi deploy xong; job `admin` trên GitHub
Actions đọc dấu đó để báo đỏ khi mã của trang quản trị đổi mà bundle chưa
dựng lại.

### [x] 4.2 Mở CORS cho địa chỉ thật của trang quản trị

**Xong 10/12.** Nay có hai chính sách:

```
dev-web   các cổng local cố định, chỉ áp dụng khi IsDevelopment()
web       các origin ghi trong CORS_ORIGINS, áp dụng ở mọi môi trường
```

Dán vào Variables của nền tảng, phân tách bằng dấu phẩy:

```
CORS_ORIGINS=https://<địa-chỉ-trang-quản-trị>
```

**Không đặt biến này thì API không có chính sách CORS nào** — cố ý như vậy.
Một lần triển khai quên khai báo console phải hỏng ở chỗ nhìn thấy được,
chứ không được mở cho cả internet. `AllowAnyOrigin()` nghĩa là bất kỳ trang
web nào cũng gọi được API này bằng trình duyệt của người đọc, với phiên
đăng nhập của họ.

Dấu `/` ở cuối bị cắt tự động — CORS so khớp chính xác, trình duyệt gửi
`https://a.com` còn chính sách giữ `https://a.com/` thì không bao giờ khớp,
và đó là cách viết sai phổ biến nhất. 11 phép kiểm, `dotnet test` **294**.

### [x] 4.3 App điện thoại — bản phát hành chỉ đi HTTPS

Bạn nói đúng từ đầu: **HTTPS là bắt buộc.** Android chặn HTTP thường từ API
28. Tệp cho phép HTTP (`network_security_config.xml`) **chỉ nằm trong thư
mục `debug`** — tôi đã kiểm. Bản phát hành không có đường nào đi HTTP.

Nghĩa là: backend **phải** có HTTPS trước khi dựng bản phát hành. Không có
cách đi vòng, và cũng không nên tìm.

### [x] 4.4 Dựng lại app trỏ về máy chủ thật

**Bẫy:** địa chỉ máy chủ được **nung vào lúc biên dịch**
(`String.fromEnvironment('API_BASE_URL')`, đã kiểm). Không phải thứ đọc lúc
chạy. Đổi địa chỉ là **phải dựng lại app**, không sửa cấu hình được.

```bash
flutter build apk --release \
  --dart-define=API_BASE_URL=https://<backend>/api/v1
```

---

## Phần 5 — Kiểm trước khi gọi là xong

### [x] 5.1 Chạy bộ kiểm trên máy chủ thật

```bash
python tools/smoke/smoke_backend.py --base https://<backend>/api/v1
```

708 phép kiểm. Nó **tạo rồi xóa tài khoản thật** trên CSDL đó, nên chạy
trước khi có người dùng thật.

### [ ] 5.2 Kiểm bằng người

Không bộ kiểm nào thay được việc này. Đăng ký một tài khoản trên điện thoại
thật, đi hết: hồ sơ → vuốt khảo sát → xem thực đơn → ghi món đã ăn.

Bốn lỗi tìm được hôm nay đều **chỉ lộ ra khi chạy thật**, không lỗi nào bị
bộ kiểm bắt trước.

### [x] 5.3 Xác nhận không còn tài khoản rác

```sql
SELECT COUNT(*) FROM users WHERE email LIKE '%@example.test';
```

Phải bằng 0.

---

## Thứ tự làm — XONG, nhưng trên Google Cloud, không phải Railway

Phần này viết hồi còn nhắm Railway. **Chúng ta đã đổi sang Google Cloud
Run** giữa chừng, nên mọi ô `[ ]` cũ bên dưới đều đã xong bằng đường khác
hoặc không còn nghĩa. Giữ lại danh sách cũ sẽ nói dối là còn chín việc,
trong khi còn không việc nào.

```
[x] 1.1  MySQL online            → Cloud SQL  datn-mysql  (db-f1-micro, 10 GB)
[x] 1.2  25 bảng, khớp schema.sql
[x] 1.3  771 món đã lên          → và 771/771 có ảnh
[x] 1.4  50 tài khoản mô phỏng   → đã mang lên; nay có cả feedback người thật
[x] 2.2  khóa bí mật             → Secret Manager, KHÔNG phải biến môi trường
[x] ---  hai service             → Cloud Run  datn-api  ·  datn-ml
[x] 3.1  hạn chờ ML 5 giây
[x] 3.2  backend đọc PORT        [x] 3.3  ML đọc PORT
[x] 3.4  ML_SERVICE_URL          → URL nội bộ Cloud Run, gọi kèm ID token
[x] 4.1  trang quản trị          [x] 4.2  CORS ở production
[x] 4.3  HTTPS                   [x] 4.4  dựng lại app  (APK 56,5 MB)
[x] 5.x  kiểm                    → đăng ký 201 · /foods 200 · 3/3 món có ảnh
[x] ---  huấn luyện lại tự động  → Cloud Run Job + Scheduler, CN 03:00 ICT
```

Khác biệt đáng ghi lại so với kế hoạch Railway ban đầu:

- **Root Directory = `/` vẫn đúng, vì lý do cũ.** Dịch vụ ML với tay ra
  `tools/` ngoài thư mục của nó, và `requirements.txt` nằm ở gốc kho mã.
  Trỏ root vào `ml/` thì container khởi động, không import nổi, rồi chết.
  Trên Cloud Build cũng vậy: build context là gốc, chỉ khác đường dẫn
  Dockerfile (`backend/Dockerfile`, `ml/Dockerfile`).
- **Mật khẩu CSDL không bao giờ qua tay người.** Nó đi thẳng từ Secret
  Manager vào tiến trình. Kho mã này là **public**, nên đây không phải
  chuyện gọn gàng mà là chuyện bắt buộc.
- **`datn-ml` không mở ra Internet.** Chỉ `datn-api` gọi được, bằng ID
  token. Gọi thẳng `/health` của nó từ ngoài trả `403` — đó là đúng, không
  phải hỏng.

## Việc đã hẹn, chưa làm

Hai thứ người dùng nêu ngày 11/12, ghi ở đây để không trôi mất.

### [x] A · CRUD món ăn trong trang quản trị

Màn danh mục hiện **chỉ sửa** số liệu dinh dưỡng của món đã có. Thiếu
thêm món mới và gỡ món. Yêu cầu: làm đơn giản, đúng phạm vi đồ án.

`POST /foods` đã có trong đặc tả (§7.5.3, món riêng của người dùng) và
`PUT /admin/foods/{id}` đã có. Cần kiểm xem có endpoint tạo món **danh
mục chung** chưa, hay phải thêm.

### [x] B · Ảnh món ăn — Cloudinary, và sinh ảnh hàng loạt — XONG 16/12

**771/771 món có ảnh**, 0 ảnh mồ côi (đối chiếu id Cloudinary ↔ CSDL khớp
tuyệt đối), đã chép sang Cloud SQL 771/771.

1. **Lưu trữ.** Cloudinary, cloud name `u5wnqgqn`, gói Free. CSDL giữ URL
   trong `foods.image_url`; ảnh không bao giờ vào CSDL. Chuỗi phân phối
   `f_auto,q_auto,w_600` nhúng thẳng vào URL, nên **cùng một URL** trả
   JPEG 22 KB cho Android và WebP 11 KB cho Chrome. Cache 30 ngày,
   `immutable`. Hết 0,36 trên 25 credit.
2. **Sinh ảnh.** `tools/ops/generate_food_images.py` — sinh bằng Vertex AI
   `gemini-2.5-flash-image` (dự án này **không** có Imagen), đẩy lên
   Cloudinary, ghi `foods.image_url`. 1290 token ra mỗi ảnh ≈ 0,039 USD.
   Nạp lên CSDL ở xa bằng `tools/ops/sync_image_urls.py`, mặc định chỉ
   đếm, `--apply` mới ghi, và **dừng nếu hai danh mục lệch**.

Hai thứ cắn tôi lúc chạy, ghi lại để lần sau không mất một đêm:

- **Hạn mức Vertex AI tính theo PHÚT, không theo ngày.** Lần chạy đầu
  hỏng 759/768 nhưng vẫn lác đác thành công tới món thứ 631 — đó là bằng
  chứng. Sửa bằng lùi dần 15→30→60→240s cộng nghỉ 4 giây mỗi món; nhịp
  ổn định khoảng 57 giây/món.
- **Token `gcloud` chỉ sống khoảng một giờ.** Giữa chừng 67 món OK rồi
  620 món lỗi 401. Nó che mình giỏi: 401 không phải 429 nên không kích
  hoạt lùi dần, thông điệp đọc như lỗi cấu hình, và tiến trình **thoát
  với mã 0**. Sửa bằng lớp `Token` tự làm mới ở phút thứ 45 và ép lấy
  lại ngay khi gặp 401.

Quyết định đã chốt: ảnh sinh bằng AI là **ảnh minh họa**, không phải ảnh
chụp món thật — và chính giao diện nói ra điều đó. `DishImageNotice`
(trong `mobile/lib/core/widgets/dish_image.dart`) đứng ở màn giới thiệu
trước khi người dùng vuốt. `DishImage` có ba tầng: `imageUrl`, rồi
`imageAsset`, rồi gradient theo `dish_role` — nên món thiếu ảnh vẫn ra
một khối có nghĩa chứ không phải ô xám.

Bản phát hành Android chặn cleartext, nên `imageUrl` buộc phải `https://`:
`backend/Api.Application/Http/HttpsUrlAttribute.cs` chặn ở tầng nhập liệu, 11 phép
kiểm đi kèm.

## Đã đo, không còn phải đoán

- **Lời gọi đầu sau khi nạp mô hình lúc khởi động.** Đo `ml/steps/plan.py`
  bảy lần liên tiếp ở giai đoạn hybrid: 2,83 · 2,72 · 2,68 · 2,53 · 2,46 ·
  2,71 · 2,56 giây. **Không có cú sốc ở lần đầu** — mô hình nằm sẵn trong
  bộ nhớ, vì `_cached_model` khóa theo `(id, artifact_path)`. Cái
  `import sklearn` mất 10,5 giây chỉ xảy ra một lần lúc khởi động.
- **Nạp 771 món lên CSDL ở xa.** `tools/ops/sync_image_urls.py`, chạy một
  lần, 771/771.
- **Trọn vòng huấn luyện lại trên Cloud Run Job.** 34 giây, `exit(0)`.

## Những chỗ tệp này chưa biết

Nói ra để bạn không tưởng là đã tính hết:

- Chi phí thật mỗi tháng.
- Nền tảng cho ngủ sau bao lâu rảnh — mỗi nơi một khác.
- Thời gian khởi động lạnh của backend .NET trên nền tảng.
