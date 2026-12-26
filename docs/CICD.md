# Tích hợp và triển khai tự động

Hai đường, tách bạch, vì chúng cần hai mức quyền khác hẳn nhau.

| | Chạy ở đâu | Khi nào | Làm gì |
|---|---|---|---|
| **Kiểm thử** | GitHub Actions | mỗi PR, mỗi push vào `main`/`develop` | chạy test, không có quyền gì |
| **Triển khai** | Cloud Build | push vào `main` đụng mã máy chủ | dựng ảnh, deploy, chuyển traffic |

## Vì sao không deploy từ GitHub Actions

Kho này **công khai**. Deploy cần quyền ghi lên Google Cloud, và cách thường
thấy là đặt một khoá dịch vụ vào GitHub Secrets. Secrets không lộ ra trong
log, nhưng chúng tồn tại, và mỗi workflow có quyền đọc chúng là một đường cần
canh — trên một kho mà bất kỳ ai cũng fork và mở PR được.

Cloud Build trigger không cần khoá nào nằm trong kho: Google xác thực với
GitHub qua ứng dụng Cloud Build, và quyền deploy thuộc về service account của
dự án. Không có gì để rò.

Nên GitHub Actions chỉ chạy test — việc không đòi hỏi quyền gì cả.

## Nhánh

```
tính năng  →  develop  →  main  →  (tự động) Cloud Run
```

`main` là **cái đang chạy thật**. Mỗi lần nó đổi, Cloud Run đổi theo.

## Cổng kiểm tra trước khi chuyển traffic

Đây là phần đáng đọc kỹ, vì nó sửa một sự cố đã xảy ra.

Trước đây việc deploy là tay: `gcloud builds submit`, rồi `gcloud run deploy`.
Một lần tôi chạy thêm `update-traffic --to-revisions <tên>=100`, và service
rơi từ chế độ LATEST sang **ghim cứng** vào một revision. Hai lần deploy sau
đó dựng revision mới mà không revision nào nhận traffic — Cloud Run lặng lẽ
cho chúng về hưu, API vẫn chạy mã cũ, và không có thông báo nào. Mất một lúc
mới nhận ra vì mọi lệnh đều báo thành công.

Ba bước trong `cloudbuild.yaml` giờ làm việc đó, theo thứ tự:

1. **`deploy-no-traffic`** — dựng revision mới, traffic vẫn ở revision cũ.
   Bản mới hỏng thì chưa ai gặp.
2. **`health-gate`** — gọi `GET /health` trên **URL riêng của revision mới**.
   Năm lần, giãn 10 giây, vì một revision nguội cần thời gian khởi động. Hỏng
   thì build dừng ở đây, và traffic không đi đâu cả.
3. **`send-traffic`** — `--to-latest`, **không bao giờ** `--to-revisions`.
   Dạng thứ hai chính là thứ đã ghim service lần trước.

`/health` chạm thật vào cơ sở dữ liệu qua EF. Đó là điểm mấu chốt: một
revision không nối được tới Cloud SQL vẫn phục vụ `/openapi/v1.json` với
`200`, nên một liveness không chạm CSDL sẽ gật đầu cho đúng thứ cổng này sinh
ra để chặn.

Nó **không** bắt được một cột thiếu ở bảng mà nó không chạm — một truy vấn
không thể bao hết 25 bảng mà vẫn còn là liveness. Cổng lọc những hỏng hóc hay
gặp nhất, không phải mọi hỏng hóc.

## Di trú cơ sở dữ liệu vẫn là việc tay

`db/migrations/applied/` **không tự chạy**. Khi một thay đổi cần cột mới:

1. Chạy migration lên Cloud SQL **trước**
2. Rồi mới trộn vào `main`

Làm ngược lại thì revision mới deploy xong sẽ đọc một cột chưa tồn tại.
`health-gate` có thể bắt được nếu bảng `foods` dính líu, nhưng đừng trông vào
đó — thứ tự ở trên mới là thứ đảm bảo.

## Dựng ảnh mà không deploy

`cloudbuild.yaml` mặc định `_DEPLOY=no`, nên lệnh tay vẫn chỉ dựng ảnh như
trước:

```bash
gcloud builds submit --config cloudbuild.yaml
```

Chỉ trigger của `main` đặt `_DEPLOY=yes`. Một tệp, một nguồn sự thật cho cách
dựng — thay vì hai tệp gần giống nhau rồi một ngày chúng khác nhau mà không ai
để ý.

## Tạo trigger

Trigger là cấu hình trên GCP, không nằm trong kho. Lần đầu cần nối kho GitHub
với Cloud Build (một lần, qua giao diện web), rồi:

```bash
gcloud builds triggers create github \
  --name=deploy-main \
  --repo-owner=TranLamNghia \
  --repo-name=Food-Recommendation-Mobile-Application-Using-Machine-Learning \
  --branch-pattern='^main$' \
  --build-config=cloudbuild.yaml \
  --substitutions=_DEPLOY=yes \
  --included-files='backend/**,ml/**,cloudbuild.yaml,backend/Dockerfile,ml/Dockerfile'
```

**Không có `--region`, nên trigger chạy ở global** — có lý do. Lần đầu tôi
thử `--region=asia-southeast1` và Cloud Build từ chối:

    FAILED_PRECONDITION: due to quota restrictions, Cloud Build cannot run
    builds of this machine type in this region

`cloudbuild.yaml` đặt `machineType: E2_HIGHCPU_8` vì ảnh ML phải cài
scikit-learn và bộ phụ thuộc của nó, việc rất chậm trên máy nhỏ nhất. Loại
máy đó không có quota ở `asia-southeast1` trên dự án này; ở global thì có.
Đổi sang máy nhỏ hơn cũng được, nhưng trả bằng thời gian build mỗi lượt.

Nên mọi lệnh `gcloud builds` dưới đây đều **không** kèm `--region`. Dùng kèm
thì chúng nhìn vào một hàng đợi khác và báo là không có build nào.

`--included-files` là phần đáng chú ý: một PR chỉ đụng `mobile/` không cần
dựng lại ảnh máy chủ. Không lọc thì mỗi lần sửa giao diện Flutter cũng tốn
một lượt build và một revision mới.

## Xem kết quả

```bash
gcloud builds list --limit=5
gcloud builds log <BUILD_ID>
gcloud run revisions list --service=datn-api --region=asia-southeast1
```

Cloud Run **có** `--region`; Cloud Build thì không, vì trigger ở global. Hai
dịch vụ, hai cách đánh địa chỉ, dễ nhầm.

## Những gì chưa có

- **`datn-admin` không nằm trong đường này.** Nó dựng từ `deploy/admin/` và
  chưa bao giờ ở trong `cloudbuild.yaml`; deploy nó vẫn là việc tay.
- **Không có môi trường staging.** Cổng health là thứ duy nhất đứng giữa
  `main` và người dùng.
- **Không tự quay lui.** Cổng chặn một bản hỏng *trước khi* nó nhận traffic,
  nhưng nếu một bản hỏng theo kiểu `/health` không thấy, quay lui vẫn là tay:
  `gcloud run services update-traffic datn-api --to-revisions=<revision cũ>=100`
  — và nhớ rằng lệnh đó ghim service, nên sau khi sửa xong phải
  `--to-latest` để gỡ ghim.
