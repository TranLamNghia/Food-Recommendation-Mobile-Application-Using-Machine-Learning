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

Bốn bước trong `cloudbuild.yaml` giờ làm việc đó, theo thứ tự:

1. **`push-images`** — đẩy ảnh lên Artifact Registry. Phải có bước này:
   khối `images:` của Cloud Build chỉ chạy **sau khi mọi bước xong**, nên
   không có nó thì bước deploy báo `Image … not found`.
2. **`deploy-no-traffic`** — dựng revision mới kèm `--tag candidate`,
   traffic vẫn ở revision cũ. Bản mới hỏng thì chưa ai gặp.
3. **`health-gate`** — xem bên dưới. Hỏng thì build dừng ở đây, và traffic
   không đi đâu cả.
4. **`send-traffic`** — `--to-latest --remove-tags candidate`, **không bao
   giờ** `--to-revisions`. Dạng thứ hai chính là thứ đã ghim service lần
   trước.

### Vì sao phải gán tag

Một revision Cloud Run **không có địa chỉ riêng**: `status.url` của nó
rỗng. Còn địa chỉ của service thì trỏ về revision đang nhận traffic — tức
bản cũ, nên hỏi nó thì cổng luôn xanh và chẳng kiểm được gì.

`--tag candidate` sinh ra một địa chỉ gọi thẳng vào bản mới:

    https://candidate---datn-api-7ewzqkmzhq-as.a.run.app

Cloud Run đặt địa chỉ tag theo đúng một khuôn — tên tag, ba gạch nối, rồi
phần còn lại của địa chỉ service — nên suy ra từ địa chỉ service là đủ.
`run services describe` **không** nhận `--filter`, vì nó mô tả một tài
nguyên chứ không liệt kê nhiều cái.

### Hai service, hai cách hỏi

**`datn-api`** cho gọi ẩn danh, nên cổng hỏi thật `GET /health` qua địa chỉ
tag. Năm lần, giãn 10 giây, vì một revision nguội cần thời gian khởi động.

Đường đó chạm thật vào cơ sở dữ liệu qua EF. Đó là điểm mấu chốt: một
revision không nối được tới Cloud SQL vẫn phục vụ `/openapi/v1.json` với
`200`, nên một liveness không chạm CSDL sẽ gật đầu cho đúng thứ cổng này
sinh ra để chặn.

**`datn-ml`** đóng sau IAM và chỉ nhận lời gọi mang ID token. Máy chạy build
**không cấp được token đó** — đã thử cả hai đường:

- metadata server: `/instance/service-accounts/default/identity` không trả
  token, vì máy build không phải máy ảo GCE;
- `gcloud auth print-identity-token`: đáp thẳng *"No identity token can be
  obtained from the current credentials"*.

Nên với nó, cổng đọc điều kiện `Ready` của revision:

```bash
gcloud run revisions list --service datn-ml --region "$REGION" \
  --filter "metadata.name=$revision" \
  --format 'value(status.conditions[0].type,status.conditions[0].status)'
```

Yếu hơn một lời gọi thật — nó nói container khởi động và lắng nghe được,
không nói gì về việc service trả lời đúng — nhưng nó bắt được đúng thứ hay
hỏng nhất: ảnh không chạy nổi.

> Đừng cấp `roles/run.invoker` cho service account của build để "sửa" chỗ
> này. Đã thử: lỗi 401 vẫn y nguyên, vì gốc rễ là không có token chứ không
> phải thiếu quyền. Thông điệp *"your client does not have permission"* của
> Cloud Run dẫn người đọc đi sai hướng.

Cổng **không** bắt được một cột thiếu ở bảng mà nó không chạm — một truy vấn
không thể bao hết 25 bảng mà vẫn còn là liveness. Nó lọc những hỏng hóc hay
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

Trigger là cấu hình trên GCP, không nằm trong kho. Hai bước, và bước đầu phải
làm bằng tay vì nó là cấp quyền OAuth cho một ứng dụng trên tài khoản GitHub.

### 1. Nối kho với Cloud Build

Console → Cloud Build → Repositories → **1st gen** → Connect repository, chọn
Cloud Build GitHub App. Xong thì kho hiện trong danh sách với Connection =
"Cloud Build GitHub App".

> Cẩn thận hai danh tính. Console phải mở bằng tài khoản có quyền trên project
> (`roles/owner`), còn GitHub App gắn vào tài khoản GitHub đang đăng nhập.
> Chúng là hai hệ thống khác nhau và không có gì nhắc khi chúng lệch nhau —
> triệu chứng là trang báo thiếu `cloudbuild.builds.get`, trông hệt như một
> vấn đề phân quyền thật.

### 2. Service account cho build

Build không chạy bằng tài khoản mặc định: organization policy đòi một
user-managed service account, và không nên mượn `datn-scheduler` (nó không có
vai trò nào ở cấp project) hay compute SA (nó có `roles/editor`, rộng quá
mức cần cho việc này).

```bash
P=datn-nutrition-machinelearning
SA="datn-deployer@$P.iam.gserviceaccount.com"

gcloud iam service-accounts create datn-deployer --project="$P" \
  --display-name="Cloud Build deployer for datn-api and datn-ml"

for role in roles/logging.logWriter \
            roles/artifactregistry.writer \
            roles/run.admin; do
  gcloud projects add-iam-policy-binding "$P" \
    --member="serviceAccount:$SA" --role="$role" --condition=None
done

# "Act as" chỉ trên tài khoản mà hai service đang chạy bằng — gắn lên chính
# service account đó, KHÔNG lên project, nên nó mạo danh được đúng một cái.
gcloud iam service-accounts add-iam-policy-binding \
  "891395513348-compute@developer.gserviceaccount.com" \
  --member="serviceAccount:$SA" \
  --role="roles/iam.serviceAccountUser" --project="$P"
```

Bốn vai trò, không hơn: ghi log build, đẩy ảnh, deploy và chuyển traffic, và
mạo danh tài khoản chạy service. `datn-deployer` không đọc được Cloud SQL,
không sửa được IAM, không chạm được Secret Manager.

### 3. Tạo trigger — qua console, không qua gcloud

```
Name          deploy-main
Region        global
Event         Push to a branch
Source        Cloud Build repositories → 1st gen → kho vừa nối
Branch        ^main$
Included      backend/**        ← ba mục RIÊNG, không phải một chuỗi
              ml/**
              cloudbuild.yaml
Config        Cloud Build configuration file → Repository → /cloudbuild.yaml
Substitution  _DEPLOY = yes
Service acct  datn-deployer@...
```

**`gcloud builds triggers create github` không dùng được** với kho nối kiểu
GitHub App: nó trả `INVALID_ARGUMENT: Request contains an invalid argument.`
và API không nói thêm gì — kể cả với bộ cờ tối giản, kể cả qua
`--trigger-config`. Lệnh `update` cũng vậy. Console thì chạy, nên nó là đường
chính thức ở đây.

Hai ô dễ hỏng:

- **`_DEPLOY = yes`.** Thiếu nó thì trigger chỉ dựng ảnh rồi dừng, vì
  `cloudbuild.yaml` mặc định `'no'`.
- **Included files: mỗi glob một mục.** Gõ cả ba vào một ô thành một glob
  `backend/** · ml/** · cloudbuild.yaml`, không khớp tệp nào, và trigger im
  lặng không bao giờ chạy. Không có cảnh báo nào.

### Sửa một trigger đã tạo

`gcloud ... update` trả cùng lỗi `INVALID_ARGUMENT`, và REST với `updateMask`
cũng vậy. Cách chạy được là PATCH **toàn bộ** resource:

```bash
ID=$(gcloud builds triggers describe deploy-main --format='value(id)')
TOKEN=$(gcloud auth print-access-token)
BASE="https://cloudbuild.googleapis.com/v1/projects/$P/locations/global/triggers/$ID"

curl -s -H "Authorization: Bearer $TOKEN" "$BASE" -o cur.json
# sửa cur.json
curl -s -X PATCH -H "Authorization: Bearer $TOKEN" \
  -H "Content-Type: application/json" --data @cur.json "$BASE"
```

## Xem kết quả

```bash
gcloud builds list --limit=5
gcloud builds log <BUILD_ID>
gcloud run revisions list --service=datn-api --region=asia-southeast1
```

Cloud Run **có** `--region`; Cloud Build thì không, vì trigger ở global. Hai
dịch vụ, hai cách đánh địa chỉ, dễ nhầm.

## Những gì chưa có

- **`datn-admin` không nằm trong đường này, có chủ ý.** Nó là Flutter web,
  phải biên dịch bằng SDK 3.47.2; ảnh Flutter công khai mới nhất là 3.44.0,
  nên dựng nó trong Cloud Build nghĩa là hoặc chạy SDK lệch bản so với máy
  lập trình viên, hoặc clone cả SDK mỗi lượt build — thêm 6–10 phút vào mọi
  lần deploy, cho một trang đổi vài tuần một lần.

  Thay vào đó, deploy nó vẫn là việc tay (các lệnh nằm trong
  `deploy/admin/Dockerfile`) nhưng việc **quên** thì không còn im lặng. Job
  `admin` trong `.github/workflows/test.yml` chạy
  `tools/check/check_admin_bundle.py`, bộ này so commit ghi trong
  `deploy/admin/BUILT_FROM` với HEAD trên đúng những tệp mà
  `mobile/lib/main_admin.dart` kéo vào — 55 tệp, tính bằng cách đi theo chuỗi
  `import`, không phải một danh sách gõ tay sẽ lạc hậu. Tệp nào trong số đó
  đổi mà bundle chưa dựng lại thì PR đỏ.

  Lý do bộ kiểm này tồn tại: `datn-admin` đã phục vụ bundle dựng ngày 18/12
  suốt mười ngày, thiếu bản vá thẻ đếm tài khoản, và không gì đỏ lên.
- **Không có môi trường staging.** Cổng health là thứ duy nhất đứng giữa
  `main` và người dùng.
- **Không tự quay lui.** Cổng chặn một bản hỏng *trước khi* nó nhận traffic,
  nhưng nếu một bản hỏng theo kiểu `/health` không thấy, quay lui vẫn là tay:
  `gcloud run services update-traffic datn-api --to-revisions=<revision cũ>=100`
  — và nhớ rằng lệnh đó ghim service, nên sau khi sửa xong phải
  `--to-latest` để gỡ ghim.
