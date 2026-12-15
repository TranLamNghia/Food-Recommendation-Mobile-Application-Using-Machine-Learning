# Phần học máy — nhiệm vụ, mô hình và quy trình đánh giá

Tài liệu này mô tả chi tiết phần học máy của hệ thống: những gì phải xây, mô
hình nào, dữ liệu huấn luyện lấy từ đâu, và đánh giá bằng cách nào.

`SYSTEM_ARCHITECTURE.md` mô tả thuật toán khuyến nghị bốn bước trong bối cảnh
toàn hệ thống; tài liệu này đi sâu vào riêng phần học máy và phần triển khai.
`DATABASE_DESIGN.md` mô tả bốn bảng `ml_*` ở mức từng cột.

---

## 1. Điều cần hiểu trước: đây không phải một mô hình

Sai lầm phổ biến khi đọc đề cương là hình dung một mô hình duy nhất nhận hồ sơ
người dùng rồi trả về thực đơn. Hệ thống không hoạt động như vậy. Có **bốn
giai đoạn** theo độ trưởng thành dữ liệu, và một người dùng mới sẽ đi lần lượt
qua cả bốn.

```
   cold  ─────────►  content  ─────────►  hybrid  ─────────►  ml
    │                  │                    │                 │
 chưa có           ~30 lượt vuốt         pha trộn          đủ tín hiệu
 tín hiệu          onboarding            theo α            (n > n_max)
    │                  │                    │                 │
 luật               Rocchio            α·ML + (1−α)·cos    mô hình toàn cục
```

Giai đoạn hiện tại của mỗi người được ghi ở `user_preference_profiles.stage`.

| Giai đoạn | `stage` | Cách chấm điểm | `meal_plans.generation_source` |
|---|---|---|---|
| 0 | `cold` | Luật: lọc bệnh lý, xếp theo `popularity_score` và độ khớp dinh dưỡng | `rule_based` |
| 1 | `content` | Tương đồng cosin với hồ sơ Rocchio | `content_based` |
| Chuyển tiếp | `hybrid` | `α · điểm_ML + (1−α) · điểm_cosin` | `hybrid` |
| 2 | `ml` | Mô hình học có giám sát toàn cục | `ml` |

Cột `generation_source` không phải để trang trí: nó cho phép trả lời câu
*"thực đơn này do phương pháp nào sinh ra"* khi phân tích kết quả, và là cơ sở
để tách số liệu theo từng giai đoạn trong Chương 3.

---

## 2. Vector đặc trưng món ăn

Mọi giai đoạn đều dựa trên một biểu diễn chung: mỗi món ăn là một vector
**20 chiều**.

| Khối | Số chiều | Nội dung | Nguồn |
|---|---|---|---|
| Dinh dưỡng | 3 | Tỷ lệ đạm / bột đường / béo trên tổng năng lượng | đo được |
| Năng lượng | 1 | `kcal` chuẩn hóa min–max về `[0,1]` | đo được |
| Vị ngọt | 1 | `sugar_g / serving_size_g` chuẩn hóa min–max | **đo được** |
| Vị mặn | 1 | `sodium_mg` chuẩn hóa min–max | **đo được** |
| Chất xơ | 1 | `fiber_g` chuẩn hóa min–max | **đo được** |
| Mức cay | 1 | `spice_level / 3` | **người nhập đánh giá** |
| Nhóm món | 12 | Mã hóa one-hot theo `food_categories` | đo được |

#### Chiều vị ngọt: mẫu số phải là khối lượng suất, không phải lượng bột đường

Bản `v1` dùng `sugar_g / carbs_g`. Nó **vỡ ở món ít bột đường**, vì tỷ lệ nổ
khi mẫu số nhỏ. Đo trên 771 món thật, **45 món bị kẹp về đúng 1,000** — 6 %
danh mục đọc ra "ngọt tối đa":

```
  1.000  Trứng luộc                 (0,5 g bột đường)   ← không ngọt
  1.000  Canh hẹ đậu phụ            (2,2 g)             ← canh mặn
  1.000  Canh măng nấu thịt bò nạc  (2,4 g)             ← canh mặn
  1.000  Cá trắm kho khế            (1,6 g)             ← món kho
  1.000  Dưa hấu                                        ← ngọt thật
  1.000  Nước ép lựu                                    ← ngọt thật
```

Khi trứng luộc và nước ép lựu không phân biệt được trên chiều này thì Rocchio
**không thể học được sở thích ngọt** — nó là một chiều đầy nhiễu, không phải
một chiều đặc trưng. Đây là lỗi **công thức**, không phải lỗi dữ liệu.

`v2` đổi mẫu số sang `serving_size_g`. Vẫn là **nồng độ** nên vẫn giữ nguyên
ý định ban đầu — khẩu vị là về *cấu trúc* món ăn, không về khối lượng, một
suất 400 g chứa 20 g đường không ngọt bằng một suất 100 g chứa 15 g — nhưng
mẫu số là khối lượng cả suất nên không bao giờ nhỏ bất thường:

```
          v1 (sugar/carb)      v2 (sugar/serving, chuẩn hóa)
  kẹp ở 1,000     45/771                1/771
  Nước ép lựu      1.000                1.000
  Chuối tiêu       0.984                0.735
  Chuối sứ         0.406                0.542
  Dưa hấu          1.000                0.374
  Canh hẹ đậu phụ  1.000                0.099
  Trứng luộc       1.000                0.048
  Cơm trắng        0.007                0.030
  Phở gà           0.002                0.002
```

Đo lại bằng `tools/data/measure_pipeline_figures.py --section sweet`. Mốc trên của
thang `v2` do **`Nước ép lựu`** đặt, ở cả danh mục 318 món và 771 món, nên
cột `v2` gần như không đổi khi danh mục lớn lên — đó là dấu hiệu công thức
`v2` ổn định, không phải trùng hợp.

Phép **suy giá trị khuyết** cũng phải đổi mẫu số theo, nếu không nó tạo tác
ngay trên chiều vừa sửa: khi còn chia cho `carbs_g`, cơm trắng (60 g bột
đường) bị suy ra một lượng đường lớn và đọc thành 0,201 trên thang ngọt dù
cơm không ngọt.

Đổi chiều đặc trưng thì **phải tăng `FEATURE_VERSION`** (v1 → v2), nếu không
một mô hình cũ sẽ được nạp lại với một vector khác và không ai biết. Lúc đổi
chưa thu tín hiệu nào nên không mất gì; sau khi thu dữ liệu thì phải tính lại
toàn bộ `user_preference_profiles`.

**Vì sao ngọt và mặn dùng số đo, còn cay dùng mức.** `sugar_g` và `sodium_mg`
có trong bảng thành phần thực phẩm, nên lấy thẳng số. Không nguồn nào công bố
capsaicin hay độ đắng, nên một cột `capsaicin_mg` sẽ là cột **không thể điền** —
và nếu điền tay thì đó là **độ chính xác giả**, tệ hơn một mức 0–3 trung thực.

**Thêm chiều đo được không tốn thêm bước nào của người dùng.** Hệ thống học
khẩu vị từ **lượt vuốt**, không hỏi *"bạn thích cay mức nào"*. Hai chiều mới
chỉ làm lượt vuốt giàu thông tin hơn: vector tự học ra *"người này tránh món
nhiều natri"* mà không cần thêm một câu hỏi nào.

**Vị chua và vị đắng không được biểu diễn.** Trước đây có nhóm nhãn
`tag_type = 'taste'` (`Chua`, `Mặn`, `Ngọt`, `Béo`, `Thanh đạm`) định gánh
phần này. Đã **bỏ toàn bộ nhóm đó**: khi đối chiếu với số đo thì nhãn gắn tay
mâu thuẫn với dữ liệu — món gắn `Mặn` trung bình 1041 mg natri (thấp nhất
805), món không gắn trung bình 959 mg nhưng **cao nhất tới 1378**. Và 0/20
quy tắc nào dùng tới một nhãn vị. Một nhãn vừa sai vừa không ai dùng thì bỏ
tốt hơn giữ.

### 2.1 Vì sao có chiều chất xơ

Ba chiều ngọt – mặn – xơ không phải để mô tả *vị*, mà để vector biểu diễn
được những **nhu cầu dinh dưỡng mà người dùng thật sự có**. Chất xơ là ví dụ
rõ nhất: "tôi muốn ăn nhiều chất xơ" là một nhu cầu phổ biến, và nếu chất xơ
không nằm trong vector thì sở thích đó **không biểu diễn được** — bộ gợi ý
chỉ bắt được nó gián tiếp qua nhóm món.

Đo trên 771 món thật, mô phỏng người dùng thích 10 món giàu xơ nhất rồi chấm
điểm cosin cho phần còn lại
(`tools/data/measure_pipeline_figures.py --section fibre`):

| Vector | Chất xơ trung bình của top-20 | Thu hẹp được |
|---|---|---|
| Cả danh mục (mốc dưới) | 1,60 g | — |
| **Không có** chiều xơ | 2,37 g | 13,2 % |
| **Có** chiều xơ | 3,40 g | 30,8 % |
| 20 món giàu xơ nhất (mốc trên) | 7,45 g | 100 % |

Tỷ lệ thu hẹp **thấp hơn** mốc đo ở danh mục 318 món (41,8 % → 13,2 % và
59,7 % → 30,8 %), nhưng không phải vì chiều xơ kém đi: mốc trên đã nhảy từ
4,67 g lên 7,45 g, tức khoảng cách cần lấp rộng hơn gấp đôi. Đại lượng không
đổi là **cái mà chiều xơ thêm vào**: nó vẫn nâng chất xơ của top-20 thêm hơn
một gam (2,37 → 3,40 g), và vẫn hơn gấp đôi phần thu hẹp được so với khi
không có nó.

Lưu ý phạm vi: chiều này phục vụ sở thích **suy ra từ hành vi vuốt**. Một mục
tiêu do người dùng **tự khai** — "tôi cần 25 g xơ mỗi ngày" — là đại lượng
theo **ngày**, không phải thuộc tính của một món, nên nó không thuộc về phép
đo góc ở đây. Xem mục 2.2.

**Nhãn vị là phán đoán của người nhập, không phải suy diễn tự động.** Tôi đã
thử suy nhãn `Chua` từ nguyên liệu và kết luận là không làm được một cách
trung thực:

- Trong 46 nguyên liệu mà 60 công thức dùng, **chỉ có một** mang vị chua là cà
  chua. Các chất gây chua thật — mẻ, dấm bỗng, me — **không có trong bảng
  thành phần thực phẩm**.
- Lượng cà chua tách hai nhóm rất đẹp (có nhãn 50–60 g, không nhãn đúng 40 g),
  nhưng công thức và nhãn được viết trong **cùng một phiên làm việc**, nên
  ngưỡng đó chỉ phát hiện lại quy ước của chính người nhập — một vòng lặp tự
  quy chiếu khoác vẻ ngoài luật suy diễn.

Vì vậy nhãn vị được gán tay và **phải ghi rõ trong báo cáo là phán đoán**,
cùng cách đã ghi cho `spice_level` và cho mức hấp thu ở `rda_reference`.

Cài đặt hiện tại: `mobile/lib/data/recommender/food_vector.dart`.

### 2.1 Vì sao dùng **tỷ lệ** macro chứ không phải số gam

Một món 600 kcal và một món 300 kcal có cùng cấu trúc dinh dưỡng (ví dụ cùng
20% đạm) thì phải nằm gần nhau trong không gian đặc trưng, vì **khẩu vị của
người dùng là về cấu trúc, không về khối lượng**. Khối lượng do Bước 4 lo khi
ghép tổ hợp thỏa hạn mức. Dùng số gam thì hai món giống nhau về bản chất lại
cách xa nhau chỉ vì khẩu phần khác nhau.

### 2.2 Vì sao không có khối riêng cho phương pháp chế biến

Đề cương nêu vector gồm *"thành phần dinh dưỡng, nhóm thực phẩm, phương pháp
chế biến và khẩu vị"*. **Cả bốn thành phần vẫn còn** — phương pháp chế biến do
khối one-hot nhóm món gánh, vì 8 trong 12 mã nhóm *chính là* phương pháp chế
biến:

| | | | |
|---|---|---|---|
| `mon_chien` → chiên | `mon_nuong` → nướng | `mon_xao` → xào | `mon_kho` → kho |
| `mon_luoc_hap` → luộc, hấp | `mon_canh` → nấu canh | `mon_goi` → trộn, sống | `mon_nuoc` → nấu nước |

Bốn mã còn lại — `com`, `trang_mieng`, `do_uong`, `mon_cuon` — phân theo vai
trò hoặc dạng món chứ không theo cách tác động nhiệt.

Lý do gộp về một trục là **tính toàn vẹn dữ liệu**. Mì tôm nấu nước và mì tôm
xào khô là *hai món khác nhau với dinh dưỡng khác nhau*, không phải một món
với hai cách chế biến. Để hai trục độc lập thì không gì ngăn một dòng thuộc
nhóm `mon_nuoc` lại mang cách chế biến `xao` — dữ liệu tự mâu thuẫn mà không
ràng buộc nào bắt được.

### 2.2 Một nhu cầu dinh dưỡng đi qua ba tầng, không phải một

Dễ nhầm rằng mọi nhu cầu đều giải quyết ở cùng một chỗ. Thật ra hệ thống có
ba tầng và mỗi tầng trả lời một loại câu hỏi khác nhau:

| Tầng | Trả lời | Đơn vị | Chất xơ nằm ở đâu |
|---|---|---|---|
| **Bước 2** — lọc F1 theo `condition_rules` | "món này có bị cấm không" | mỗi món / mỗi ngày | **Không loại món nào.** Thích ăn nhiều xơ không phải bệnh lý — xem mục dưới về vì sao lọc cứng ở đây là sai |
| **Bước 3** — vector + Rocchio | "người này có hợp kiểu món này không" | mỗi món | **Có** — chiều `fiber_g`, và mục tiêu tự khai nhúng thẳng vào `p_u` |
| **Bước 4** — cái túi đa chiều | "cả ngày đã đủ chưa" | **mỗi ngày** | **Có** — pha 5 của `menu_builder` thi hành ngưỡng natri và sàn xơ cấp ngày; xem mục 7.0 |

**Mục tiêu tự khai phải tác động ở CẢ BA tầng, không chỉ tầng cuối.** Bản
trước của mục này viết rằng "phép đo góc cosin không bao giờ trả lời được nó
— đó là việc của Bước 4". Câu đó **sai**, và đo được là sai. Nó trộn hai mệnh
đề khác nhau:

- cosin không **bảo đảm** được một tổng theo ngày — đúng;
- cosin không **giúp gì** cho một mục tiêu tự khai — sai.

Vector ưa thích `p_u` chỉ là một vector. Mục tiêu tự khai **nhúng thẳng vào
nó được** bằng cách cộng thêm vào đúng chiều tương ứng — đây vốn là cách
Rocchio hoạt động trong tìm tin: vector truy vấn khởi tạo được từ ý định rõ
ràng, không nhất thiết phải học hết từ phản hồi.

Đo trên **771 món** thật, dựng thực đơn 2000 kcal cho 12 hồ sơ khẩu vị **cố ý
không liên quan tới xơ** (thích món canh, món kho và món nước), mục tiêu
25 g/ngày. Mười hai hồ sơ đó định nghĩa ở `taste_profiles` trong
`tools/data/measure_pipeline_figures.py`; chạy lại bằng `--section goal`:

| Đưa mục tiêu vào đâu | Xơ/ngày | Đạt mục tiêu | Số suất bị đổi | Điểm hợp khẩu vị |
|---|---|---|---|---|
| Không đâu cả | 8,3 g · 33 % | 0/12 | — | 0,5925 |
| **Chỉ nhúng vào `p_u`** | 18,6 g · 74 % | **0/12** | 4,2 | 0,6166 |
| **Chỉ sửa ở Bước 4** | 25,4 g · 102 % | **12/12** | **2,2** | 0,5955 |
| **Cả hai** | 27,1 g · 108 % | **12/12** | 5,2 | **0,6359** |

"Số suất bị đổi" là số suất khác đi so với thực đơn cùng hồ sơ, cùng hạt
giống, khi **không** đặt mục tiêu ở đâu cả — tức mức độ thực đơn bị kéo khỏi
những món mà riêng khẩu vị sẽ chọn.

Đọc bảng này ra kết luận:

1. **Nhúng vào `p_u` KHÔNG lấp nổi khoảng cách.** Nó đưa xơ từ 8,3 g lên
   18,6 g — hơn gấp đôi — nhưng vẫn **0/12** đạt ngưỡng. Phiên bản trước của
   mục này, đo trên danh mục 318 món, ghi 12/12 cho đúng cấu hình này và kết
   luận rằng nhúng vào `p_u` là đủ. Kết luận đó **sai**, và cách nó sai mới là
   điều đáng ghi: cơ chế không đổi một dòng mã nào, chỉ danh mục đổi.
2. **Đây chính là bằng chứng rằng vector không phải một bảo đảm.** Cùng một
   cơ chế cho 0/12 trên danh mục 305 món, 12/12 trên 318 món, và 0/12 trên
   771 món. Vector chỉ **xếp hạng**; không có gì trong phép đo góc buộc tổng
   cả ngày phải đạt ngưỡng. Ba số đo trái ngược của cùng một cơ chế nói rõ
   hơn bất cứ lập luận nào: nó nghiêng được, nhưng không bảo đảm được.
3. **Chỗ bảo đảm được là Bước 4, và nó rẻ hơn dự đoán.** Chỉ sửa ở Bước 4 đạt
   12/12 trong khi chỉ đổi 2,2 suất mỗi ngày — ít hơn cả 4,2 suất mà việc
   nhúng `p_u` làm đổi, và khẩu vị gần như không nhích (0,5925 → 0,5955). Giả
   thiết cũ rằng "để tất cả cho Bước 4 thì tốn khẩu vị" không còn đứng được
   trên danh mục này: có 113 món từ 3 g xơ trở lên để pha 5 chọn, so với 64
   món ở danh mục cũ, nên nó không còn phải đổi thô.
4. **Dùng cả hai vẫn là cấu hình nên chọn**, nhưng vì một lý do khác với lý
   do cũ. Nó không giúp Bước 4 đỡ việc — ngược lại, nó làm đổi nhiều suất
   nhất (5,2). Nó cho **điểm hợp khẩu vị cao nhất bảng** (0,6359): khi `p_u`
   đã nghiêng về phía xơ thì những món pha 5 buộc phải đưa vào lại đúng là
   những món người đó thích, thay vì bị áp đặt. Hai tầng không chồng chéo vô
   ích, nhưng ích lợi nằm ở khẩu vị, không ở số lần sửa.

### Nhưng mục tiêu KHÔNG dùng được cơ chế lọc cứng của bệnh lý

Tác động sớm không có nghĩa là lọc sớm. Thử lọc cứng theo ngưỡng xơ đúng như
cách lọc dị nguyên:

| Ngưỡng lọc cứng | Còn lại | `main` | `side_protein` | `side_veg` | `soup` |
|---|---|---|---|---|---|
| không lọc | 771 | 174 | 236 | 95 | 68 |
| `fiber ≥ 1 g` | 461 | 113 | **51** | 92 | 61 |
| `fiber ≥ 2 g` | 254 | 59 | **13** | 68 | 28 |
| `fiber ≥ 3 g` | 113 | 22 | **3** | 43 | 15 |
| `fiber ≥ 5 g` | 26 | 5 | **0** | 10 | 2 |

Vai trò `side_protein` **sụp từ 236 xuống 3 món** ở ngưỡng 3 g và **về 0** ở
ngưỡng 5 g. Lý do mang tính bản chất chứ không phải thiếu dữ liệu: thịt và cá
vốn **không có chất xơ**, nên danh mục lớn gấp 2,4 lần cũng không cứu được —
tỷ lệ sống sót của vai trò này ở ngưỡng 3 g là 1,3 %, so với 45 % của
`side_veg`. Ba món còn sót đều là món nấm hoặc đậu phụ.

Để so sánh, lọc cứng cho dị ứng hải sản loại 408/771 món — hơn một nửa danh
mục, vì nước mắm tính là hải sản — mà **không vai trò nào về 0**, còn lại 363
món. Dị nguyên rải đều các vai trò, còn một vi chất thì tập trung theo nhóm
thực phẩm. Đo lại bằng
`tools/data/measure_pipeline_figures.py --section filter`.

Nên quy tắc là: **bệnh lý thì LOẠI, mục tiêu thì NGHIÊNG.** Cùng tác động
sớm, khác cách tác động. Lọc cứng một mục tiêu sẽ tái hiện đúng thất bại của
ngưỡng natri 600 mg mỗi suất — Bước 4 không dựng nổi bữa ăn.

Con số mục tiêu lấy từ `rda_reference`, bảng đã có sẵn:

```
gender='all'  age 19–120  fiber_g  25.00 g   nguồn: WHO 2023 (khuyến nghị mạnh)
gender='all'  age 10–18   fiber_g  25.00 g   (có điều kiện)
gender='all'  age  6–9    fiber_g  21.00 g   (có điều kiện)
gender='all'  age  2–5    fiber_g  15.00 g   (có điều kiện)
```

`gender = 'all'` vì WHO **không phân biệt giới** cho chất xơ, khác hẳn sắt
(nam 11,90 / nữ 26,10 mg).

**Mục tiêu này có khả thi với danh mục hiện tại không** — câu hỏi bắt buộc
phải hỏi, vì chính nó đã hạ gục ngưỡng natri 600 mg mỗi suất trước đây (loại
58/60 món, Bước 4 không dựng nổi thực đơn). Đo trên 771 món
(`tools/data/measure_pipeline_figures.py --section feasible`):

| | Chất xơ cả ngày |
|---|---|
| Thực đơn 14 món tối đa xơ | **115,1 g** (460 % mục tiêu) |
| Thực đơn 14 món trung bình | 22,4 g (89 %) |
| Mục tiêu WHO | 25 g |

Khả thi, và khoảng cách trung bình phải lấp là 2,6 g. Danh mục có 113 món ≥3 g
và 26 món ≥5 g để Bước 4 lấy khi cần kéo lên — gấp gần đôi số món sẵn có ở
danh mục 318 món, và đó là lý do pha 5 giờ chỉ phải đổi 2,2 suất thay vì phải
đổi thô như §2.5 từng ghi.

**Trạng thái, theo đúng thứ tự ưu tiên mà bảng đo chỉ ra:**

1. **Nhúng mục tiêu vào `p_u`** — **xong**: `PreferenceProfile.withNutrientGoals`.
   Rẻ nhất, và trên danh mục 771 món nó lấp 61 % khoảng cách (8,3 → 18,6 g
   trên mục tiêu 25 g) — **không tới đích**, xem §2.5 kết luận 1. Giá trị của
   nó nằm ở khẩu vị, không ở việc đạt ngưỡng.
2. **Ràng buộc vi chất cấp ngày trong Bước 4** — **xong**: pha 5, xem mục 7.0.
   Đây là chỗ duy nhất **bảo đảm** được, và sau khi đo lại thì nó cũng là chỗ
   **duy nhất đạt được**. Trên 771 món thật, ngưỡng natri của WHO và sàn xơ
   25 g thỏa **đồng thời 12/12**.
3. Chỗ lưu mục tiêu người dùng khai — **chưa làm, cần quyết**:
   `health_profiles.goal` hiện chỉ có
   `lose_weight/maintain/gain_weight/healthy_eating`. Cách rẻ nhất là thêm giá
   trị `'goal'` vào `conditions.condition_type` rồi dùng lại `user_conditions`
   — **không thêm bảng nào**, nhưng là đổi ENUM trong ERD.

Pha 5 cũng làm lộ ra rằng **ngưỡng đạm 48 g/ngày của KDIGO không phải lúc nào
cũng đạt** — khả thi về nguyên tắc, và trên danh mục 771 món phép sửa tới được
11/12 lần. Chi tiết ở mục 7.0.1, kèm cả ba lần đo và lý do con số này đi lên
mỗi khi danh mục lớn hơn.

### 2.3 Thứ tự chiều phải ổn định

Danh sách nhóm món được **sắp xếp** trước khi dựng one-hot. Nếu thứ tự chiều
phụ thuộc vào thứ tự duyệt, vector sở thích lưu ở lần trước sẽ không còn so
được với vector dựng ở lần sau — một lỗi âm thầm và rất khó truy.

Vì vậy `user_preference_profiles.feature_version` và `ml_models.feature_version`
ghi phiên bản định nghĩa đặc trưng. Đổi tập nhóm món là đổi số chiều, nên
**mọi hồ sơ sở thích cũ phải dựng lại**.

---

## 3. Giai đoạn 0 — chưa có tín hiệu nào

Người dùng vừa tạo tài khoản, chưa vuốt, chưa ăn. Không có gì để học.

Thực đơn sinh bằng luật thuần:

1. Tính hạn mức năng lượng và macro (Bước 1 — Mifflin-St Jeor + TDEE)
2. Lọc F1 theo bệnh lý và dị ứng (Mục 4)
3. Xếp hạng theo `popularity_score` kết hợp độ khớp với hạn mức của suất
4. Ghép tổ hợp bằng bộ tối ưu cái túi (Mục 7)

Đây đồng thời là **phương án đối chứng `rule_based`** trong bảng đánh giá. Một
lợi ích thiết kế: không phải viết riêng một baseline, vì Giai đoạn 0 chính là
nó.

---

## 4. Bộ lọc F1 — tầng an toàn, đặt trước mọi mô hình

Trước khi chấm điểm, loại bỏ mọi món vi phạm **ràng buộc cứng** — ràng buộc
không được phép vi phạm trong bất kỳ trường hợp nào, kể cả khi người dùng rất
thích món đó.

Bộ quy tắc lưu **dưới dạng dữ liệu** trong `condition_rules`, không hard-code.
Ba dạng quy tắc:

| `rule_type` | Trường dùng | Ý nghĩa |
|---|---|---|
| `exclude_tag` | `tag_id` | Loại mọi món mang nhãn đó (dị ứng hải sản, đậu phộng, gluten) |
| `require_tag` | `tag_id` | Chỉ giữ món mang nhãn đó (ăn chay, ăn kiêng tôn giáo) |
| `nutrient_limit` | `nutrient`, `comparator`, `threshold`, `scope` | Áp ngưỡng dinh dưỡng (natri ≤ 600 mg với tăng huyết áp) |

Ràng buộc `chk_rule_shape` đảm bảo tính nhất quán đa hình: quy tắc theo nhãn
thì ba trường dinh dưỡng phải `NULL`, và ngược lại. Không có ràng buộc này thì
một dòng vừa có `tag_id` vừa có `threshold` sẽ lọt vào mà không ai biết nó
được hiểu theo nghĩa nào.

### 4.1 Ràng buộc cứng và mềm trong cùng một bảng

```sql
is_hard  TINYINT(1)   NOT NULL DEFAULT 1
penalty  DECIMAL(4,3) NULL
CONSTRAINT chk_rule_penalty CHECK (is_hard = 1 OR penalty IS NOT NULL)
```

`is_hard = 1` → loại ở Bước 2. `is_hard = 0` → **trừ điểm** ở Bước 3 bằng
`penalty`, món vẫn nằm trong tập ứng viên.

Phân biệt này quan trọng với Bước 4: nếu mọi ràng buộc đều cứng, tập ứng viên
teo lại và bộ tối ưu không tìm nổi tổ hợp thỏa hạn mức năng lượng. Ràng buộc
mềm giữ đường xoay xở.

### 4.2 Giới hạn phạm vi món riêng tư

Mọi truy vấn lấy tập ứng viên phải kèm mệnh đề phạm vi:

```sql
WHERE f.is_active = 1
  AND (f.owner_id IS NULL OR f.owner_id = :current_user_id)
```

`owner_id IS NULL` là món danh mục chung; có giá trị là món riêng của người
dùng đó. Chỉ mục `idx_active_category (owner_id, is_active, category_id)` đặt
`owner_id` đứng đầu vì mệnh đề này **luôn** có mặt.

**Món riêng không vào tập huấn luyện của mô hình toàn cục.** Số liệu dinh
dưỡng của chúng do người dùng tự khai; nhiễm vào mô hình dùng chung là làm hại
mọi người dùng khác. Chúng chỉ cập nhật vector sở thích cá nhân, nơi thiệt hại
giới hạn đúng trong phạm vi người tạo ra nó.

---

## 5. Giai đoạn 1 — Rocchio, **không** phải học máy

Sau phiên vuốt onboarding (~30 món), dựng vector sở thích:

```
            Σ w(aᵢ) · vᵢ
    p_u  =  ───────────────      w: thích = +1, trung tính = 0, không thích = −1
             Σ |w(aᵢ)|
```

Điểm của một món là cosin giữa `p_u` và vector món, đưa về thang `[0,1]`:

```
    score(u, i) = (1 + cos(p_u, vᵢ)) / 2
```

Lưu ở `user_preference_profiles`: `weights` (JSON), `sum_abs_weight`,
`n_signals`, `stage = 'content'`.

### 5.1 Lượt vuốt "chưa biết" bị loại khỏi phép tính

Trọng số `w` chỉ nhận ba giá trị `+1 / 0 / −1`; lượt `unknown` **không tham
gia cả tử số lẫn mẫu số**. Người dùng nói *"tôi chưa biết món này"* khác hoàn
toàn với *"tôi thấy nó bình thường"*. Gộp `unknown` vào như một giá trị 0 sẽ
làm phình mẫu số và kéo vector về gốc, tức làm loãng mọi sở thích thật.

### 5.2 Vì sao không huấn luyện mô hình riêng cho từng người

Với ~30 mẫu và 20 chiều đặc trưng, một mô hình như Rừng ngẫu nhiên sẽ **quá
khớp nghiêm trọng** — nó học thuộc đúng 30 món đó thay vì học ra quy luật
khẩu vị.

Rocchio bản chất vẫn là một mô hình tuyến tính học từ chính 30 mẫu ấy, chỉ
khác ở chỗ nghiệm được tính bằng **công thức đóng** thay vì tối ưu lặp. Nhờ
vậy nó có ba tính chất mà một mô hình học máy không có khi dữ liệu ít:

- **Ổn định** khi số mẫu nhỏ — không có phương sai do khởi tạo ngẫu nhiên
- **Tức thì** — tính xong ngay khi người dùng vuốt hết, không cần chờ huấn luyện
- **Giải thích được** — chỉ rõ *"gợi ý món này vì bạn đã thích các món cùng nhóm"*

Đây là một lựa chọn kỹ thuật có lý lẽ, cần trình bày trong báo cáo như vậy chứ
đừng coi là giải pháp tạm thời.

### 5.3 Dữ liệu vuốt không bị bỏ phí

Toàn bộ tín hiệu vuốt vẫn ghi vào `interactions` và **tham gia tập huấn luyện
của mô hình toàn cục** ở Giai đoạn 2, với `source = 'swipe'`.

---

## 6. Giai đoạn 2 — một mô hình toàn cục

```
    x = [ đặc trưng người dùng  ⊕  đặc trưng món ăn  ⊕  đặc trưng chéo ]
    y = mức độ ưa thích ∈ [0, 1]
```

### 6.1 Một mô hình cho tất cả, không phải mỗi người một mô hình

| Ưu điểm | Giải thích |
|---|---|
| Tận dụng dữ liệu chéo | Người có hồ sơ tương tự đóng góp dữ liệu cho nhau, giảm mạnh nhu cầu dữ liệu trên mỗi người |
| Chống quá khớp | Tập huấn luyện lớn hơn nhiều lần dữ liệu của một cá nhân |
| Vận hành đơn giản | Một mô hình để huấn luyện, đánh giá, triển khai — thay vì hàng trăm mô hình rời rạc |

Tính cá nhân hóa **không** đến từ việc mỗi người một mô hình, mà từ **đặc
trưng chéo** nằm ngay trong vector đầu vào. Đặc trưng chéo quan trọng nhất
chính là `cos(p_u, vᵢ)` — độ tương đồng với hồ sơ Rocchio đã dựng ở Giai đoạn 1.

Nghĩa là Giai đoạn 1 **không bị bỏ đi** khi lên Giai đoạn 2; nó trở thành một
đầu vào của Giai đoạn 2.

### 6.2 Ba thuật toán sẽ thử

```sql
algorithm ENUM('logistic_regression','random_forest','gradient_boosting')
```

| Thuật toán | Vai trò trong đồ án |
|---|---|
| `logistic_regression` | Mốc tuyến tính. Giải thích được qua hệ số, nhanh, khó quá khớp |
| `random_forest` | Bắt được tương tác phi tuyến giữa đặc trưng. Cho `feature_importance` |
| `gradient_boosting` | Thường cho kết quả tốt nhất trên dữ liệu bảng, nhưng cần hiệu chỉnh siêu tham số kỹ hơn |

`ml_models` lưu `hyperparams`, `scaler_params`, `feature_importance` dạng JSON
cùng `artifact_path` trỏ tới tệp mô hình đã huấn luyện. `is_active = 1` đánh
dấu mô hình đang phục vụ.

Lưu `scaler_params` là bắt buộc, không phải tùy chọn: mô hình huấn luyện trên
dữ liệu đã chuẩn hóa thì khi suy luận phải chuẩn hóa **bằng đúng tham số đó**.
Tính lại min–max trên dữ liệu mới là một lỗi âm thầm làm điểm số lệch dần theo
thời gian.

Lưu là một việc, **nạp lại** là việc khác, và trong một thời gian chỉ việc đầu
được làm: `ServingModel` dựng vector từ danh mục **sống**, nên khi danh mục lên
771 món thì `max_sodium` nhân 2,9 lần mà không chốt nào bật — danh sách nhóm
món không đổi nên tên đặc trưng vẫn khớp. Từ 2026-12-07, mô hình mang theo
không gian đã lưu (`ServingModel.space`) và `ml/steps/serve.py` mã hóa mỗi món hai
lần: hàng đầu vào của mô hình theo thang **đã lưu**, còn cosine nội dung theo
thang **sống** — vì vector sở thích của người dùng cũng ở thang sống, và hai vế
của một cosine phải cùng không gian. Thang lệch thì `warnings` nói ra tên tham
số, hai giá trị và hướng dịch.

### 6.3 Chuyển tiếp mượt giữa hai giai đoạn

Không chuyển đột ngột, vì người dùng sẽ thấy thực đơn đổi bất thường ngay khi
vừa vượt ngưỡng:

```
    score(u,i) = α · score_ML(u,i)  +  (1 − α) · score_cosin(u,i)

           ⎧ 0                              nếu  n < n_min
       α = ⎨ (n − n_min) / (n_max − n_min)   nếu  n_min ≤ n ≤ n_max
           ⎩ 1                              nếu  n > n_max

       n_min ≈ 30 ,  n_max ≈ 100      (hiệu chỉnh bằng thực nghiệm)
```

`α` lưu ở `user_preference_profiles.alpha`, `n` là `n_signals`.

---

## 7. Bước 4 — bộ tối ưu, **không phải học máy**

Điểm này rất dễ bị hỏi lẫn khi bảo vệ, nên cần phân biệt rõ:

> **Mô hình sinh ra điểm số. Bộ tối ưu sinh ra thực đơn.**

Bài toán là **cái túi đa chiều**: chọn tập món `S` tối đa tổng điểm ưa thích,
đồng thời thỏa hạn mức năng lượng và ba hạn mức macro, với cấu trúc bữa cho
trước. Hàm mục tiêu có phạt:

```
    F(S) = Σ score(i)  −  λ·|kcal(S) − E| / E  −  μ·Σ|macro(S) − T| / T
```

Cài đặt hiện tại chạy **năm** pha:

| Pha | Việc | Lý do tồn tại |
|---|---|---|
| 1 | Tham lam theo **mật độ điểm** trên các suất bắt buộc | Chiến lược kinh điển của cái túi |
| 2 | Bù suất tùy chọn ở **cấp ngày** | Một món không thể cân một bữa sáng 699 kcal |
| 3 | Tìm kiếm cục bộ — hoán đổi từng món, tối ưu **từng bữa** | Lời giải tham lam chỉ nhìn một suất tại một thời điểm |
| 4 | Bù lại ở **cấp ngày** | Sửa hậu quả của pha 3 |
| 5 | **Thi hành ràng buộc vi chất ở cấp ngày** | Ngưỡng cứng `per_day` trước đây không được thi hành ở đâu cả |

### 7.0 Pha 5 — chỗ trước đây hổng hoàn toàn

`condition_rules` lưu các ngưỡng cứng của bệnh lý với `scope = 'per_day'`, và
tài liệu nói Bước 4 kiểm chúng. **Bước 4 không kiểm.** Nó chỉ bám `kcal` và ba
chất sinh năng lượng, nên bốn ngưỡng theo ngày — natri ≤ 2000 mg của WHO,
purin ≤ 400 mg, đạm ≤ 48 g của KDIGO — không được thi hành ở bất cứ tầng nào
của hệ thống.

Pha 5 sửa bằng **hoán đổi một món cùng vai trò**, không thêm và không bớt món:
thêm thì phá hạn mức năng lượng, bớt thì phá cấu trúc bữa. Mỗi vòng xử lý vi
phạm **nặng nhất** trước, đo theo **tỷ lệ trên ngưỡng** — phải là tỷ lệ, vì
thiếu 5 g chất xơ trên ngưỡng 25 g nặng hơn nhiều so với vượt 5 mg natri trên
ngưỡng 2000 mg, mà đo bằng lượng tuyệt đối thì hai cái bằng nhau.

Một phép đổi chỉ được nhận khi thỏa cả ba:

1. làm vi phạm đang xét **nhỏ lại**;
2. **không tạo vi phạm mới** ở ràng buộc nào khác đang thỏa;
3. độ lệch năng lượng sau đổi vẫn trong 10 %, hoặc không tệ hơn mức đang có.

Điều kiện 2 là chỗ dễ sai nhất: không có nó thì pha 5 sẽ lấp chất xơ bằng cách
nhồi món nhiều natri, và người tăng huyết áp nhận một thực đơn đạt xơ nhưng vi
phạm đúng ngưỡng quan trọng với họ. Điều kiện 3 giữ cho pha này không chữa một
vi phạm bằng cách tạo ra một vi phạm khác.

Khi nhiều phép đổi cùng mức cải thiện thì chọn phép **giữ khẩu vị tốt nhất** —
đo được ở mục 2.2 rằng bỏ mặc tiêu chí này làm điểm hợp khẩu vị rơi 7,1 % thay
vì 2,1 %.

**Kết quả trên 771 món thật**, hạn mức 2000 kcal, 12 hồ sơ khẩu vị
(`tools/data/measure_pipeline_figures.py --section constraints`):

| Ràng buộc | Natri | Xơ | Đạm | Thỏa | Số suất bị đổi | Khẩu vị |
|---|---|---|---|---|---|---|
| không có | 4654 mg | 8,3 g | 99 g | — | — | 0,5925 |
| natri ≤ 2000 (tăng huyết áp) | **1829 mg** | 11,0 g | 89 g | **12/12** | 3,4 | 0,5126 |
| xơ ≥ 25 (mục tiêu tự khai) | 4817 mg | **25,4 g** | 102 g | **12/12** | 2,2 | 0,5955 |
| **cả hai cùng lúc** | **1787 mg** | **25,7 g** | 85 g | **12/12** | 5,3 | 0,4868 |
| đạm ≤ 48 + natri ≤ 2000 (bệnh thận) | 1844 mg | 12,2 g | **46 g** | **11/12** | 5,0 | 0,4919 |

Hai ràng buộc ngược hướng nhau **thỏa được đồng thời** — đó là phép thử thật
của điều kiện 2. Giá phải trả hiện rõ ở cột cuối: riêng từng ràng buộc thì
khẩu vị gần như không đổi, nhưng **hai cái cùng lúc kéo nó từ 0,5925 xuống
0,4868**. Ràng buộc cộng lại không cộng tuyến tính, vì tập món thỏa đồng thời
cả hai nhỏ hơn giao của hai tập một cách đáng kể.

### 7.0.1 Ngưỡng đạm của KDIGO: đã lên 11/12, và chỗ còn thiếu vẫn là thuật toán

Mục này đã **phải viết lại hai lần**, và quá trình đó đáng ghi lại vì nó cho
thấy hai loại hạn chế rất dễ bị nhầm với nhau — và vì cả hai lần viết lại đều
do danh mục lớn lên, không do mã đổi.

**Lần đo thứ nhất, trên 305 món: bất khả thi thật.** Lấy món nhẹ đạm nhất cho
từng suất bắt buộc thì sàn cứng là **59,6 g**, trong đó riêng hai suất
`side_protein` chiếm 30,1 g vì món nhẹ đạm nhất ở vai trò đó là **trứng luộc
14,8 g**. Ngưỡng KDIGO 48 g (người 60 kg) nằm dưới sàn, nên không tổ hợp nào
thỏa được.

**Rồi danh mục thêm 13 món chay** — vá cho một lỗ hoàn toàn khác, là việc người
ăn chay không có món canh nào. Trong đó có mấy món mặn làm từ **nấm**, và nấm
nhẹ đạm hơn trứng rất nhiều. Sàn cứng đo lại:

| Vai trò | Số suất | Đạm tối thiểu | Món nhẹ nhất |
|---|---|---|---|
| `main` | 3 | 14,3 g | Khoai lang luộc 2,0 g |
| `side_protein` | 2 | **11,1 g** *(trước: 30,1 g)* | **Nấm rơm rang muối 5,0 g** |
| `side_veg` | 3 | 2,5 g | Bí đỏ luộc 0,6 g |
| `soup` | 2 | **5,8 g** *(trước: 11,9 g)* | **Canh mướp nấu nấm rơm 2,9 g** |
| `dessert` | 1 | 0,4 g | Bưởi 0,4 g |
| `drink` | 1 | 0,4 g | Nước ép bưởi 0,4 g |
| | | **34,5 g** *(trước: 59,6 g)* | |

**Sàn rơi từ 59,6 g xuống 34,5 g, và ngưỡng 48 g trở thành khả thi.** Kết luận
"bất khả thi" trước đó đã sai ngay khi danh mục đổi — và nó sai vì tôi quy một
hạn chế **dữ liệu** thành hạn chế **thiết kế**.

**Lần đo thứ ba, trên 771 món: sàn rơi tiếp xuống 15,5 g**
(`tools/data/measure_pipeline_figures.py --section kdigo`):

| Vai trò | Số suất | Đạm tối thiểu | Món nhẹ nhất |
|---|---|---|---|
| `main` | 3 | 6,0 g | Khoai lang luộc 2,0 g |
| `side_protein` | 2 | **2,4 g** | Kho quẹt 1,2 g |
| `side_veg` | 3 | 1,8 g | Bí đỏ luộc 0,6 g |
| `soup` | 2 | **3,0 g** | Súp bí đỏ 1,5 g |
| `snack` | 1 | 1,5 g | Khoai lang chiên 1,5 g |
| `dessert` | 2 | 0,8 g | Bưởi 0,4 g |
| `drink` | 1 | 0,0 g | Trà tắc 0,0 g |
| | | **15,5 g** | |

Một lưu ý về con số 15,5 g: sàn `side_protein` giờ do **Kho quẹt** đặt, một
món chấm có khẩu phần nhỏ. Sàn này vì vậy là biên dưới lý thuyết — nó giả định
một ngày gồm toàn những món nhẹ nhất ở mỗi vai trò, điều không ai ăn. Giá trị
của nó là để trả lời đúng một câu hỏi: ngưỡng có nằm **dưới** mức bất khả thi
hay không. Không.

**Và lần này pha 5 đạt 11/12**, không còn 4/12. Thử tăng trần số vòng sửa:

| Vòng tối đa | Đạm | Natri | Thỏa | Số suất bị đổi |
|---|---|---|---|---|
| 12 | 46 g | 1855 mg | **11/12** | 5,1 |
| 20 | 46 g | 1855 mg | 11/12 | 5,1 |
| 30 | 46 g | 1855 mg | 11/12 | 5,1 |
| 50 | 46 g | 1855 mg | 11/12 | 5,1 |

**Vẫn bão hòa, và bão hòa ngay từ vòng 12** — không phải hết ngân sách mà là
**cực trị cục bộ**. Pha 5 chỉ đổi **một món mỗi bước** và chỉ nhận phép đổi
làm vi phạm nặng nhất nhỏ lại; cấu hình nào cần đổi **hai món cùng lúc** mới
xuống dưới ngưỡng thì nó không tới được. Nới trần vòng lặp không sửa được loại
hạn chế này — kết luận đó không đổi, chỉ còn áp vào 1 hồ sơ thay vì 8.

Ba lần đo của cùng một cơ chế — 0/12, 4/12, 11/12 — cho thấy chuyện gì xảy ra
khi một hạn chế **dữ liệu** bị nhìn thành hạn chế **thuật toán**: mỗi lần danh
mục lớn lên, phần "thuật toán" lại teo đi. Phần còn lại ở 1/12 có thể cũng
vậy. Báo cáo nên viết "đo được 11/12 trên danh mục 771 món", không viết "thuật
toán chỉ đạt được 11/12".

Phân biệt cho rõ, vì ba thứ này đòi ba cách chữa khác nhau:

| Loại hạn chế | Biểu hiện | Cách chữa |
|---|---|---|
| **Dữ liệu** | sàn cứng cao hơn ngưỡng | thêm món — đã làm hai lần, 59,6 → 34,5 → 15,5 g |
| **Thuật toán** | sàn thấp hơn ngưỡng mà vẫn không tìm ra | cho phép đổi đôi, hoặc nhận bước đi ngang (luyện thép mô phỏng) |
| **Thiết kế** | ngưỡng mâu thuẫn với cấu trúc bài toán | đổi cấu trúc bữa, hoặc thêm hệ số khẩu phần |

Hiện tại là loại **thuật toán**. Hai hạn chế thiết kế vẫn còn và vẫn đáng nêu
trong báo cáo:

* **Cấu trúc bữa cố định.** `_mealStructure` bắt bữa trưa và bữa tối mỗi bữa
  một suất `side_protein`.
* **Khẩu phần cố định.** Chế độ giảm đạm trong thực tế giảm **lượng** món đạm
  chứ không bỏ hẳn món. Mỗi món chỉ có một `serving_size_g` nên không biểu
  diễn được "nửa suất thịt".

Hành vi hiện tại là **báo ra chứ không ỉm đi**: `DailyPlan.nutrientViolations`
liệt kê ngưỡng chưa thỏa kèm lượng thực tế. Thực đơn vi phạm mà trông như bình
thường là kiểu lỗi nguy hiểm nhất với người có bệnh.

### 7.0.2 `purine_mg` nằm ngoài tầm thi hành

Quy tắc cứng cho bệnh gút là purin ≤ 400 mg/ngày, nhưng lớp `Food` không mang
trường purin và bảng thành phần chỉ công bố purin cho **160/771 món**, nên
thêm vào cũng chỉ phủ 21 % danh mục. Phần bảo vệ cho bệnh gút vì vậy vẫn dựa
vào quy tắc `exclude_tag 'Giàu purin'` ở Bước 2 — nhãn đó phủ 191 món.

Ràng buộc purin truyền vào Bước 4 vẫn hợp lệ, nhưng hiện ra ở
`DailyPlan.unenforceableTargets` chứ **không** gộp vào `nutrientViolations`.
Lý do: tổng purin đọc ra bằng 0, nên gộp chung sẽ làm một thực đơn **chưa từng
được kiểm purin** hiện ra như đã đạt ngưỡng gút. Đó là kiểu sai tệ hơn cả báo
vi phạm.

### 7.1 Vì sao xếp theo mật độ điểm chứ không theo điểm thuần

Nếu xếp theo điểm thuần, một món 650 kcal điểm 0,9 sẽ **luôn** thắng món
300 kcal điểm 0,8, và bữa ăn cạn hạn mức chỉ sau một món. Mật độ `score/kcal`
ưu tiên món mang lại nhiều điểm nhất **trên mỗi đơn vị năng lượng tiêu tốn**.

Mật độ còn được cân thêm bởi độ khớp với hạn mức của suất, nếu không thì món
nhẹ nhất luôn thắng vì mẫu số nhỏ.

### 7.2 Vì sao cần pha 4

Pha 3 tối ưu **từng bữa riêng lẻ**, nên nó có thể kéo tổng năng lượng cả ngày
xa hạn mức dù mỗi bữa đều khá hơn: đổi một món chính nhẹ hơn vào bữa trưa làm
bữa đó khớp macro hơn, nhưng cả ngày hụt thêm.

Đây là một lỗi thật đã gặp trong quá trình phát triển: một hạt giống cho độ
lệch **−11,1%**, vượt cam kết 10% của đề cương, với bữa trưa chỉ đạt 760/953
kcal và **trống vai trò món canh** trong khi còn ba món canh chưa dùng. Thêm
pha 4 đưa về **−2,8%**.

Pha 4 an toàn vì nó chỉ thêm món khi món đó làm khoảng lệch cấp ngày **nhỏ
lại** — chạy thêm một lượt không bao giờ làm xấu đi.

### 7.3 `usedIds` phải cập nhật sau mỗi bữa

Lỗi thứ hai cùng loại: pha 3 chạy lần lượt từng bữa, và nếu `usedIds` không
được cập nhật sau mỗi bữa thì món vừa được đổi **vào** bữa sáng không nằm
trong tập đã dùng, nên bữa trưa thấy nó còn trống và lấy luôn — **cùng một món
hai lần trong một ngày**.

Món bị đổi **ra** cũng phải được trả lại tập ứng viên, vì nó không còn trong
thực đơn nữa.

---

## 8. Chống bong bóng lọc — cơ chế 70-30

Nếu luôn chọn món điểm cao nhất, vector `p_u` càng bị củng cố về hướng cũ và
vòng lặp phản hồi tự bóp nghẹt chính nó. Mô hình không hề **sai** — nó chỉ
không bao giờ **biết thêm**.

Hệ thống này dễ dính hơn bình thường vì **cơ chế vuốt chỉ chạy một lần** lúc
tạo tài khoản. Từ đó trở đi, nguồn dữ liệu mới duy nhất là chính thực đơn. Nên
hệ thống **phải tự thăm dò**.

```
p_u'  =  chuẩn_hóa( p_u + δ · n )      n = vector nhiễu ngẫu nhiên đơn vị

   70% số suất  →  xếp hạng theo cos(p_u,  vᵢ)   — KHAI THÁC
   30% số suất  →  xếp hạng theo cos(p_u', vᵢ)   — THĂM DÒ
```

### 8.1 Tỷ lệ thăm dò là thuộc tính **cấp thực đơn**

```sql
exploration_ratio DECIMAL(4,3) NULL
CONSTRAINT chk_expl_ratio CHECK (exploration_ratio IS NULL
                                 OR exploration_ratio BETWEEN 0 AND 0.5)
```

Đây là một lỗi thật đã gặp: ban đầu chia theo từng bữa, và
`(số_suất_của_bữa × 0.3)` làm tròn xuống cho ra **0** với mọi bữa — thăm dò
không bao giờ chạy. Phải phân bổ hạn mức thăm dò ở **cấp ngày** rồi rải vào
các suất.

Trần cứng 0,5 vì thăm dò quá nửa thực đơn thì nó không còn là gợi ý cá nhân
hóa nữa.

`meal_plan_items.exploration_delta` ghi biên độ nhiễu của từng suất, để sau
này phân tích được: *suất thăm dò có tỷ lệ được giữ lại là bao nhiêu so với
suất khai thác?* Đó là một con số đáng đưa vào Chương 3.

---

## 9. Dữ liệu huấn luyện — bảy nguồn, có trọng số

`ml_training_samples` gom tín hiệu từ bảy nguồn. Mỗi nguồn một nhãn và một
**trọng số theo độ tin cậy**:

| `source` | Bảng gốc | `label` | `sample_weight` |
|---|---|---|---|
| `feedback` 5★ | `feedbacks` | 1.000 | **1.0** |
| `feedback` 4★ | `feedbacks` | 0.750 | 1.0 |
| `feedback` 3★ | `feedbacks` | 0.500 | 1.0 |
| `feedback` 2★ | `feedbacks` | 0.250 | 1.0 |
| `feedback` 1★ | `feedbacks` | 0.000 | 1.0 |
| `diary` | `food_diary` | 0.800 | 0.9 |
| `swipe` (like) | `interactions` | 0.900 | 0.7 |
| `swipe` (neutral) | `interactions` | 0.500 | 0.7 |
| `swipe` (dislike) | `interactions` | 0.000 | 0.7 |
| `plan_kept` | `meal_plan_items` | 0.700 | 0.6 |
| `plan_replaced` | `meal_plan_items` | 0.150 | 0.6 |
| `plan_skipped` | `meal_plan_items` | 0.300 | **0.3** |
| `random_neg` | Lấy ngẫu nhiên từ món chưa hiển thị | 0.100 | 0.2 |
| — | `interactions` (`action = 'unknown'`) | **Loại khỏi tập** | — |

### 9.1 Trọng số mã hóa độ tin cậy, không phải mức độ thích

Đây là chi tiết đáng nêu khi bảo vệ. Hai cột `label` và `sample_weight` trả
lời hai câu khác nhau:

- `label` — *người dùng thích món này đến mức nào?*
- `sample_weight` — *ta tin con số đó đến mức nào?*

Một đánh giá 5 sao sau khi ăn (trọng số 1,0) đáng tin hơn hẳn một suất bị bỏ
không ăn (0,3), vì bỏ bữa là tín hiệu **nhập nhằng**: có thể do không thích,
có thể do hôm đó không có thời gian nấu. Nhãn 0,300 phản ánh phỏng đoán
"hơi không thích", còn trọng số 0,3 nói rằng đừng tin phỏng đoán đó quá.

### 9.2 Vì sao `unknown` bị loại thay vì gán 0.5

Giống lý do ở Mục 5.1, nhưng ở đây hậu quả nặng hơn: gán 0,5 là **bịa ra một
nhãn** mà người dùng chưa từng cung cấp, rồi huấn luyện mô hình trên nhãn bịa
đó. Loại khỏi tập là cách trung thực duy nhất.

### 9.3 Chống nhân đôi mẫu

```sql
UNIQUE KEY uq_sample (dataset_version, user_id, food_id, source)
```

Tập dữ liệu sẽ được sinh lại nhiều lần trong quá trình làm. Không có ràng buộc
này thì mỗi lần chạy lại sẽ nhân đôi toàn bộ mẫu, và mô hình huấn luyện trên
dữ liệu trùng lặp mà không ai biết.

Khóa gồm `source` vì cùng một cặp (người dùng, món) **có thể** sinh nhiều mẫu
từ các nguồn khác nhau — họ vuốt thích món đó, rồi ăn thật, rồi đánh giá 4
sao. Ba tín hiệu độc lập, ba dòng hợp lệ.

### 9.4 `profile_snapshot` — tránh rò rỉ dữ liệu

```sql
profile_snapshot JSON NULL
```

Cột này lưu vector sở thích **tại thời điểm thu tín hiệu**, không phải vector
hiện tại.

Lý do: đặc trưng chéo `cos(p_u, vᵢ)` là đầu vào của mô hình. Nếu khi dựng tập
huấn luyện ta dùng `p_u` **hiện tại** — vector đã được cập nhật *bởi chính tín
hiệu đang xét* — thì đặc trưng đã chứa thông tin về nhãn. Đó là **rò rỉ dữ
liệu** (data leakage): mô hình sẽ cho kết quả đánh giá rất đẹp mà vô dụng khi
chạy thật.

---

## 10. Đánh giá — chỗ làm nên một đồ án

`ml_evaluations` là bảng quan trọng nhất của phần học máy.

```sql
variant ENUM('ml','content_based','rule_based','popularity','hybrid')
metric  ENUM('precision','recall','ndcg','map','mae','rmse','f1','auc')
k_value TINYINT UNSIGNED NULL
fold    TINYINT UNSIGNED NULL
UNIQUE KEY uq_eval (model_id, variant, metric, k_value, fold)
```

### 10.1 Cột `variant` là lý do bảng này tồn tại

Bảng được thiết kế để **so sánh với các phương án đối chứng**, không chỉ để
báo cáo một con số. Đó là thứ phân biệt một đồ án nghiên cứu với một ứng dụng:

> Không phải *"mô hình đạt nDCG@10 = 0,72"*
> mà *"mô hình đạt 0,72 so với 0,51 của phương án xếp theo độ phổ biến"*

Bốn phương án đối chứng, xếp theo độ khó vượt qua:

| `variant` | Là gì | Ý nghĩa nếu không vượt được |
|---|---|---|
| `popularity` | Xếp theo `popularity_score`, bỏ qua cá nhân hóa | Toàn bộ phần học máy **chưa chứng minh được giá trị** |
| `rule_based` | Giai đoạn 0 — luật thuần | Cá nhân hóa không hơn luật dinh dưỡng |
| `content_based` | Giai đoạn 1 — Rocchio | Mô hình phức tạp không hơn cosin đơn giản |
| `hybrid` | Pha trộn theo α | — |

`popularity` là phương án tầm thường **bắt buộc phải vượt qua**. Nếu xếp món
theo độ phổ biến cũng cho kết quả tương đương, thì không có gì để báo cáo.

### 10.2 Các chỉ số và vì sao cần `k_value`

| Chỉ số | Dùng cho |
|---|---|
| `precision@k`, `recall@k` | Chất lượng top-k gợi ý |
| `ndcg@k`, `map` | Có tính tới **thứ tự** trong danh sách |
| `mae`, `rmse` | Sai số dự đoán điểm ưa thích |
| `f1`, `auc` | Phân loại thích / không thích |

`k_value` tồn tại vì người dùng chỉ thấy 4–6 suất mỗi ngày. `precision@5` nói
đúng điều ta quan tâm; `precision` trên toàn bộ 500 món thì không.

`ndcg@k` quan trọng hơn `precision@k` với hệ này: gợi ý đúng món nhưng xếp
cuối danh sách thì người dùng không bao giờ thấy.

### 10.3 `fold` — kiểm định chéo

Cam kết của đề cương là hiệu quả với **mọi** người dùng, không phải may mắn ở
một lần chia tập. `fold` cho phép lưu kết quả từng lần gập và báo cáo trung
bình ± độ lệch chuẩn.

Chia tập theo **người dùng**, không theo mẫu: nếu cùng một người xuất hiện ở
cả tập huấn luyện và tập kiểm tra, mô hình đã thấy khẩu vị của họ và con số
đánh giá bị thổi phồng.

---

## 11. Phạm vi thực nghiệm — hướng B

**Giai đoạn 2 cần người dùng thật, mà đồ án thì không có.** `ml_models.n_train`
và `n_test` đều `NOT NULL` — phải là số thật, không bịa được.

**Quyết định: tập trung đánh giá vào Giai đoạn 1, trình bày Giai đoạn 2 là đã
cài đặt nhưng hạn chế dữ liệu.**

### 11.1 Việc này nghĩa là gì trong thực tế

| Phần | Làm gì |
|---|---|
| Giai đoạn 0 (`rule_based`) | Cài đặt đầy đủ, đánh giá đầy đủ — là baseline |
| Giai đoạn 1 (`content_based`) | **Trọng tâm thực nghiệm.** Đánh giá ngoại tuyến đầy đủ với kiểm định chéo |
| Giai đoạn 2 (`ml`) | Cài đặt đầy đủ pipeline, chạy được, báo cáo kết quả kèm ghi rõ cỡ mẫu |
| So sánh | `content_based` vs `rule_based` vs `popularity` — bộ ba này đủ để kết luận |

Phần so sánh cốt lõi của đồ án do đó là: **khuyến nghị theo nội dung có hơn
luật thuần và hơn độ phổ biến hay không**. Đây là một câu hỏi nghiên cứu hoàn
chỉnh, trả lời được với dữ liệu thật ít ỏi, và không cần tới mô hình toàn cục.

### 11.2 Vì sao hướng này trung thực hơn

Phương án mô phỏng người dùng có một cái bẫy: sinh hồ sơ giả với khẩu vị đã
biết rồi cho chúng "vuốt" và "ăn" theo khẩu vị đó, thì mô hình sẽ học lại
**đúng quy luật mình vừa bịa ra**. Con số đánh giá sẽ rất đẹp và hoàn toàn vô
nghĩa.

Ghi rõ giới hạn cỡ mẫu trong báo cáo là cách xử lý đúng. Hội đồng đánh giá cao
sự trung thực về hạn chế hơn là một con số đẹp không giải thích được nguồn gốc.

### 11.3 Cách thu dữ liệu thật

Nguồn khả thi nhất là **chính người làm đồ án và một nhóm nhỏ dùng thử**: mỗi
người một phiên vuốt 30–40 món, rồi dùng app vài tuần để sinh tín hiệu
`diary`, `plan_kept`, `plan_replaced`, `feedback`.

Với 20–30 người dùng, Giai đoạn 1 có đủ dữ liệu để đánh giá có ý nghĩa, vì
Rocchio chỉ cần ~30 mẫu **trên mỗi người**. Giai đoạn 2 thì không — nhưng theo
hướng B thì không cần.

#### Bộ công cụ thu phiên vuốt, không cần chờ ứng dụng

Phiên vuốt onboarding không phải chờ app chạy mới thu được — nó là 45 câu hỏi
bốn lựa chọn. Hai công cụ dưới đây làm trọn việc đó:

```
python tools/data/make_survey_deck.py --count 45 --write
    → data/survey/survey_deck.json      (bộ món kèm vector, để tái lập)
    → data/survey/phieu_khao_sat.csv    (phiếu trống để chép cho từng người)

cp data/survey/phieu_khao_sat.csv data/survey/da_dien/nguoi-01.csv
# người tham gia điền cột `lua_chon` và phần thông tin ở đầu tệp

python tools/data/import_swipes.py --form data/survey/da_dien/nguoi-01.csv
python tools/data/import_swipes.py --form data/survey/da_dien/nguoi-01.csv --apply
    → users, health_profiles, user_conditions, interactions,
      user_preference_profiles (vector Rocchio tính luôn)
```

**Chọn bộ món bằng duyệt điểm xa nhất**, không chọn ngẫu nhiên. Mỗi người chỉ
vuốt ~40 món nên mỗi lượt phải mang về nhiều thông tin nhất có thể; nếu bộ món
gom cụm ở một góc của không gian đặc trưng thì mọi vector sở thích thu được
cũng nằm quanh góc đó, và hệ thống không phân biệt được hai người khác khẩu
vị. Vòng đầu chọn một món đại diện cho mỗi nhóm trong 12 nhóm (nếu để thuật
toán tự do, nó bỏ qua các nhóm nằm giữa không gian như `Cơm` — thứ người ta ăn
hằng ngày); vòng sau rải món ra khắp không gian. Điểm khởi đầu là món gần tâm
danh mục nhất, không ngẫu nhiên, vì hai người được khảo sát bằng hai bộ món
khác nhau thì vector của họ không so được với nhau.

**Hạn chế phải ghi vào báo cáo:** bộ 45 món **đã dùng để in phiếu** có
**39 món ở mức cay 0**, vì danh mục lúc rút bộ đó chỉ có 24/318 món cay.
Vector sở thích thu được từ phiếu vì vậy **yếu ở chiều "Mức cay"**. Đây là
hạn chế của dữ liệu, không của thuật toán, và `make_survey_deck.py` in cảnh
báo này ra cùng bộ món.

Con số đó là **sự thật về bộ phiếu đã phát**, nên giữ nguyên dù danh mục đã
đổi: phiếu in rồi, người điền rồi, không rút lại được. Danh mục hiện tại có
**187/771 món cay**, tức một bộ phiếu rút lại hôm nay sẽ không còn hạn chế
này — nhưng dữ liệu đang có trong tay thì vẫn mang nó, và chương 3 phải nói
theo bộ phiếu thật.

**Phiếu đã điền không được commit.** Chúng chứa họ tên, email, ngày sinh, chiều
cao, cân nặng và bệnh lý của người thật — dữ liệu sức khỏe cá nhân — và repo
này là repo công khai. `data/survey/da_dien/` đã có trong `.gitignore`; phiếu
trống thì vẫn commit vì nó là sản phẩm phải nộp.

`import_swipes.py` **kiểm hết rồi mới ghi**, và cả lần nhập là một giao dịch:
một phiếu nhập dở — có người dùng nhưng thiếu lượt vuốt, hoặc có lượt vuốt
nhưng thiếu hồ sơ sở thích — tệ hơn hẳn một phiếu chưa nhập, vì nó vẫn chạy
qua mọi script phía sau và âm thầm góp một người dùng khuyết vào tập huấn
luyện.

### 11.4 Tập mô phỏng — dùng khi chưa có dữ liệu người thật

Lần thu đầu cho ra `data/survey/da_dien/f1_user_food_behaviors_50x45.csv`:
50 người × 45 món, không thiếu một ô, 45 `ma_mon` khớp deck. Qua mọi phép
kiểm hình thức, mà **không mang tín hiệu nào**:

| phép đo | tệp đó | ngưỡng |
|---|---|---|
| cosine người–người | **+0,0359** | sau khi xáo ngẫu nhiên: +0,0340 ± 0,0053 → z = +0,4 |
| phương sai số lượt `thich` mỗi món / phương sai nhị thức | **1,15** | 1,00 là tình cờ; sd 0,21 → z = +0,7 |
| AUC của Rocchio, kiểm chéo bỏ-một | **0,528** | 0,500 là ngẫu nhiên |

Lý do: `ObesityDataSet` cho hồ sơ sức khỏe, nhưng phần **lựa chọn món** không
được sinh từ một mô hình sở thích nào — nó là rút ngẫu nhiên với một phân bố
biên cố định. Không mô hình nào học được gì từ đó; Chương 3 sẽ chỉ đo lại mức
đa số 41,0%.

`tools/data/gen_taste_vectors.py` thay phần đó bằng mô phỏng **có ground truth**: mỗi
người ảo nhận một vector khẩu vị ẩn `t_u` trong chính không gian 20 chiều của
hệ thống, lựa chọn rút ra từ `cos(t_u, v_i)` qua một ordered logit. Đầu bài
docstring của tệp đó giải thích từng lựa chọn thiết kế; ba điều quan trọng
nhất:

- **Nguyên mẫu khẩu vị lấy từ k-means trên chính 45 vector món**, không bốc
  tay. Hồ sơ Rocchio `p_u = Σ w·v / Σ|w|` là trung bình có dấu của vector
  món, nên nó chỉ biểu diễn được hướng nằm trong vùng vector món phủ tới.
  Một `t_u` bốc đều trong [0,1]²⁰ nằm ngoài vùng đó, và cosine khôi phục sẽ
  thấp vì hình học chứ không vì mô hình kém.
- **`chua_biet` độc lập với khẩu vị.** "Chưa từng ăn" là tính chất của món,
  nên nó rút theo xu hướng của từng món, không theo `t_u`. Cho nó phụ thuộc
  khẩu vị là biến dữ liệu thiếu thành *missing not at random*, và khi đó
  vector Rocchio lệch có hệ thống dù công thức đúng.
- **Hồ sơ sức khỏe chỉ được tác động qua hai cột** `FAVC` và `FCVC` — hai cột
  duy nhất của `ObesityDataSet` nói về thức ăn — với biên độ nhỏ. Nếu hồ sơ
  chi phối khẩu vị thì bài toán gợi ý thành bài toán hồi quy trên hồ sơ, và
  mô phỏng đã tự trả lời mất câu hỏi mà đồ án đặt ra.

```
python tools/data/gen_taste_vectors.py --write
    → data/survey/mo_phong/hanh_vi.csv        2250 lượt, cùng cột với tệp gốc
    → data/survey/mo_phong/khau_vi_that.json  vector ẩn + mọi tham số sinh

python tools/check/check_simulation.py --compare-original
```

`check_simulation.py` là bộ kiểm mà lần trước **không có**, và chính chỗ thiếu
đó là lý do tệp nhiễu đi qua được mọi phép kiểm. Nó so tập cần kiểm với chính
tập đó sau khi **xáo đánh giá của từng người giữa 45 món**: phép xáo phá mọi
liên hệ món↔người mà giữ nguyên mọi đại lượng biên, nên hiệu giữa hai bên
đúng là phần tín hiệu. Bảy phép kiểm, và phép thứ tám quan trọng hơn cả bảy:
`--compare-original` đòi tệp nhiễu đã biết **phải trượt**. Một bộ kiểm chỉ báo xanh
trên dữ liệu tốt thì chưa chứng minh được gì — nó có thể báo xanh trên mọi
thứ.

Kết quả của lần sinh đang commit (seed 20261112):

| phép đo | mô phỏng | tệp gốc |
|---|---|---|
| cosine người–người | +0,1212 → **z = +19,3** | +0,0359 → z = +0,4 |
| phương sai `thich`/nhị thức | 3,93 → **z = +13,8** | 1,15 → z = +0,7 |
| AUC Rocchio bỏ-một | **0,851** | 0,528 |
| cosine cùng nguyên mẫu / khác nguyên mẫu | +0,344 / +0,071 = **4,8×** | không áp được |
| `cos(p_u, t_u)` — khôi phục vector ẩn | **0,708** trung bình · 0,807 trung vị | không áp được |

Dòng cuối là đại lượng mà chỉ mô phỏng mới có, và nó cho ra một kết quả đáng
viết vào báo cáo hơn cả con số trung bình: **Rocchio khôi phục được khẩu vị
đúng theo mức bộ món đại diện cho khẩu vị đó.**

| cụm khẩu vị | số món trong 45 | `cos(p_u, t_u)` |
|---|---|---|
| món mặn ăn cơm | 18 | 0,898 |
| món luộc / rau | 9 | 0,776 |
| món nước | 8 | 0,689 |
| trái cây | 6 | 0,577 |
| nước ép | 4 | 0,599 |

Đây là hạn chế của **bộ món**, không của thuật toán: người nào có khẩu vị nằm
ở góc mỏng của danh mục thì hồ sơ của họ bị phần `không thích` chi phối và trỏ
ra xa khẩu vị thật. Nó cùng một gốc với hạn chế "39/45 món ở mức cay 0" ở
§11.3, và là lập luận định lượng cho việc cân lại bộ món ở lần khảo sát sau.

**Và điều phải viết thẳng ở Chương 3:** tập này chứng minh **mô hình chạy
đúng** — nó khôi phục được thứ đã biết trước — chứ **không** chứng minh người
Việt ăn gì. Hai câu đó khác nhau, và chỉ câu đầu mới đo được bằng dữ liệu sinh
ra. Phần hồ sơ sức khỏe thì mô phỏng được; phần khẩu vị thì không, nên con số
ở bảng trên không thay được một lần thu dữ liệu thật.

### 11.5 Nạp tập mô phỏng vào CSDL

`tools/data/import_simulation.py` là bước giữa hai tệp CSV ở trên và các bảng mà
đường ống đọc. Trước nó, `build_dataset` trả về 0 mẫu nên `train.py`,
`evaluate.py` và cả bảng so sánh của Chương 3 đều không chạy được.

```
python tools/data/import_simulation.py              # xem trước
python tools/data/import_simulation.py --apply      # 50 người, một giao dịch
python tools/data/import_simulation.py --delete        # xóa lần nạp trước
```

Khác `import_swipes.py` ở chỗ: tệp kia nhập một phiếu giấy đã khai sẵn
`ngay_sinh`, `chieu_cao_cm`, `muc_van_dong`, `muc_tieu`. `ObesityDataSet`
**không có** bốn trường đó, nên bốn phép quy đổi dưới đây là phần phải tự
quyết — và hai dòng cuối là hai bậc mà **thang đo nguồn không với tới**:

| nguồn | đích | phép quy đổi |
|---|---|---|
| `Age` thập phân (31/50 không nguyên) | `date_of_birth` | làm tròn tuổi, đặt ngày sinh 1–300 ngày trước mốc sinh nhật, lệch theo chỉ số người |
| `Height` mét | `height_cm` | ×100, kẹp 100–250 cm |
| `FAF` 0–3 liên tục | `activity_level` | làm tròn về câu trả lời nguyên gốc: 0/1/2/3 → `sedentary`/`light`/`moderate`/`active` |
| `NObeyesdad` 7 nhãn | `goal` | thiếu cân → `gain_weight`; bình thường → `maintain`; 2 bậc thừa cân + 3 bậc béo → `lose_weight` |
| — | `very_active` | **không bao giờ xuất hiện**: bậc cao nhất của `FAF` là "4–5 ngày mỗi tuần", còn `very_active` là "lao động nặng hoặc tập hai buổi mỗi ngày" |
| — | `healthy_eating` | **không bao giờ xuất hiện**: nó là lựa chọn người dùng **tự khai**, không suy ra được từ một nhãn phân loại cân nặng |

Gán `very_active` cho `FAF = 3` sẽ nhân hạn mức năng lượng với 1,900 thay vì
1,725 — bơm thêm ~10% calo cho một nhóm người mà dữ liệu không nói gì về họ.
Suy ra `healthy_eating` thì là bịa một ý định không ai phát biểu.

Phép quy đổi tuổi **tự kiểm**: `tuoi(ngay_sinh, ngay_nap) == round(Age)` được
`assert` cho cả 50 dòng. Không có nó thì một lỗi lệch-một đi thẳng vào BMR của
cả 50 người và không gì báo ra. Bước 1 (BMR, TDEE, hạn mức) lấy từ
`tools/data/gen_step1_cases.py` — bản tham chiếu Python đã được `check_be_parity`
đối chiếu với C# và Dart — chứ không viết lại, vì viết lại là tạo bản thứ tư
của cùng một công thức.

**`users.id` sinh bằng UUID v5, không phải `uuid4()`.** `build_dataset` gán
fold bằng `sorted(nguoi, key=sha256(f"{seed}:{user_id}"))` và bốc mẫu
`random_neg` bằng `random.Random(f"{seed}:{user_id}")`. Khóa của cả hai là
`user_id`, nên với `uuid4()` thì mỗi lần nạp lại cho ra một cách chia fold
khác và một tập mẫu âm khác — **mọi con số trong bảng Chương 3 đổi sau mỗi
lần chạy mà không ai sửa gì cả.** UUID v5 là băm của (không gian tên, tên)
nên `U001` luôn cho đúng một `user_id`, và cả chuỗi `--delete` → `--apply` →
`build_dataset` → `train` → `evaluate` tái lập được từng chữ số. Đã kiểm bằng
hai lần chạy toàn chuỗi cho ra bảng giống nhau hoàn toàn.

Kết quả lần nạp hiện tại:

```
users 50 · health_profiles 50 · user_conditions 52 (21 người có ràng buộc cứng)
interactions 1991   (2250 lượt vuốt − 259 lượt F1 gỡ ra — xem §11.7)
user_preference_profiles 50   hybrid 41 · content 9
ml_training_samples 2642      swipe 1762 + random_neg 880 (tỉ lệ 0,5×n)
ml_models 3 · ml_evaluations 825
tuổi 17–46 · BMI 16,2–44,1 (trung vị 30,0) · hạn mức 1341–3124 kcal
```

`n_signals` không đếm lượt `unknown` ("chưa từng ăn", §5.1) và cũng không
đếm lượt mà F1 đã gỡ — nên 9 người tụt xuống giai đoạn `content`.

**`alpha` được ghi đúng `alpha(n_signals)`, không ghi 0.** `import_swipes.py`
và `check_ml_e2e.py` trước đây ghi cứng 0 vào cột đó. `ml/steps/serve.py` tính lại α
lúc phục vụ nên không có gì vỡ khi chạy, nhưng cột này là thứ các truy vấn
thống kê của Chương 3 đọc tới — để 0 thì bảng α trong báo cáo toàn số 0 trong
khi hệ thống thì không chạy bằng 0. Đã sửa ở cả ba chỗ.

### 11.6 Bảng so sánh Chương 3 — và hai tạo tác đã phải bỏ trước khi tin vào nó

Lần chạy đầu có dữ liệu cho ra một bảng **sai theo hướng tốt**: hàng `ml`
đứng đầu (nDCG@5 = 0,883) nhờ một đặc trưng không liên quan gì tới khẩu vị.
Hai lần sửa dưới đây mới cho bảng dùng được, và cả hai đều đổi kết luận.

#### Tạo tác 1 — số mẫu âm cố định mỗi người

`tu_am_ngau_nhien` lấy 20 mẫu âm cho mọi người, bất kể người đó vuốt bao
nhiêu món. Tỉ lệ mẫu nhãn 0 vì vậy là `20/(20+n)` — **giảm đơn điệu** theo số
tín hiệu, chạy từ 0,370 ở `n = 34` xuống 0,318 ở `n = 43` — nên `n` tự nó dự
đoán được nhãn trung bình.

Đã sửa: số mẫu âm lấy **theo tỉ lệ** `0,5 × n`, nên tỉ lệ pha trộn bằng
`0,5/1,5` cho mọi người. Sau khi sửa, `corr(n_signals, tỉ lệ random_neg)` còn
−0,003 và `corr(n_signals, nhãn trung bình)` còn +0,018 (t = 0,12 trên 50
người). Cờ `--random-neg <số>` giữ đường số cố định cho `check_ml_e2e.py`,
vốn cần một tập mẫu đếm trước được.

Tạo tác này nhỏ hơn tôi tưởng lúc phát hiện: bỏ nó chỉ hạ hàng `ml` từ 0,883
xuống 0,878. Nó **không** phải nguyên nhân chính.

#### Tạo tác 2 — `nguoi.n_tin_hieu` là mã định danh của nguồn mẫu

Đây mới là nguyên nhân chính. `build_dataset` đóng dấu mỗi mẫu `random_neg`
bằng thời điểm tín hiệu **cuối cùng** của người đó, nên ảnh chụp hồ sơ của nó
luôn là hồ sơ đã đủ tín hiệu; mẫu `swipe` thì mang số đếm đang chạy dần:

| nguồn | `n_signals` min / tb / max | nhãn |
|---|---|---|
| `random_neg` | 34 / 39,1 / 43 | 0,100 (hằng) |
| `swipe` | 0 / 19,1 / 42 | 0,535 |

Ở `n_signals ≥ 38` thì 85–100% mẫu là `random_neg`; ở `≤ 22` thì 0%. Mô hình
học cách **nhận ra mẫu âm nhân tạo** rồi đoán 0,1 cho nó — không học khẩu vị.

Và điều quyết định: **lúc chấm điểm, mọi món ứng viên của cùng một người mang
cùng một `n_signals`.** Một đặc trưng hằng trên cả tập ứng viên cộng cùng một
lượng vào mọi điểm nên không đổi thứ tự — nó **không thể** ảnh hưởng tới gợi
ý, dù hệ số lớn tới đâu. Nó chỉ giúp được trong lúc huấn luyện, và chỉ giúp
bằng cách đọc ra nguồn mẫu.

Đã sửa: bỏ `nguoi.n_tin_hieu` khỏi ma trận (53 → 52 cột). `n_signals` vẫn
làm đúng việc của nó ở chỗ khác — `ml/core/scoring.py` dùng nó làm hệ số trộn α.

Các đặc trưng `nguoi.*` còn lại cũng hằng theo người nhưng được giữ: chúng ở
đó để **tương tác** với đặc trưng món, và biến thiên của chúng là biến thiên
thật giữa người với người. `n_tin_hieu` biến thiên **trong cùng một người**,
và biến thiên đó do cách dựng tập sinh ra.

#### Và một chỗ nữa: thứ tự bộ món phải khác nhau theo từng người

Với thứ tự cố định cho mọi người, lượt thứ i luôn là cùng một món, nên số đếm
tín hiệu trở thành mã định danh của món: **42/43 mức `n_tin_hieu` chỉ ứng với
1–4 món trong 45**, và nhãn trung bình theo từng mức chạy từ 0,25 tới 0,73.
`gen_taste_vectors.py` giờ xáo thứ tự riêng cho từng người. Đây cũng là thực hành
chuẩn của khảo sát (xáo thứ tự để tránh hiệu ứng thứ tự), nên **phiếu giấy
cho người thật cũng nên in mỗi người một thứ tự** — `make_survey_deck.py`
hiện vẫn in một thứ tự duy nhất.

#### Bảng dùng được

`python -m ml.training.evaluate --dataset v1 --model gb-v1-1`, 5 fold chia theo người,
2927 mẫu · 52 đặc trưng · 50 người:

| phương án | nDCG@5 | nDCG@10 | P@5 | MAP | AUC | F1 |
|---|---|---|---|---|---|---|
| `popularity` | 0,710 ± 0,027 | 0,726 | 0,848 | 0,842 | 0,647 | 0,758 |
| `rule_based` | 0,731 ± 0,035 | 0,714 | 0,876 | 0,844 | 0,649 | 0,781 |
| `content_based` | **0,880 ± 0,026** | 0,835 | 0,948 | 0,871 | 0,708 | 0,799 |
| `hybrid` | **0,880 ± 0,026** | 0,838 | 0,948 | 0,871 | 0,709 | 0,801 |
| `ml` | 0,866 ± 0,039 | 0,827 | 0,932 | 0,877 | **0,724** | **0,839** |

Ba kết luận, và kết luận thứ hai là kết luận mà bảng trước đã che mất.

**1. Câu hỏi nghiên cứu cốt lõi có câu trả lời rõ:** `content_based` 0,880 đối
lại `popularity` 0,710 — **hơn 0,171 nDCG@5**, và hơn `rule_based` 0,149.
Khuyến nghị theo nội dung thắng cả hai mốc đối chứng không cá nhân hóa.

**2. `ml` KHÔNG thắng `content_based` về xếp hạng** (0,866 đối lại 0,880).
Toàn bộ lợi thế của `ml` trong bảng cũ là tạo tác 2. Nhưng nó thắng về **phân
lớp**: AUC 0,724 đối lại 0,708 và F1 0,839 đối lại 0,799 — nó phân biệt
thích/không thích tốt hơn, mà **xếp hạng** top-5 thì kém hơn. Hai việc khác
nhau, và đồ án cần việc thứ hai.

Đây là kết quả hợp lý, không phải thất bại: Giai đoạn 2 học một mô hình toàn
cục từ 2927 mẫu của 50 người, trong khi `content_based` là một công thức
**đúng theo thiết kế** cho dữ liệu mô phỏng (vector ẩn được sinh ra chính
trong không gian mà cosine đo). Cần nhiều dữ liệu hơn mức một lần khảo sát
mới mong `ml` vượt — và đó đúng là điều §6.3 đã dự liệu bằng hệ số α.

**3. `hybrid` trùng `content_based` tới chữ số thứ ba**, đúng như §11.4 báo
trước: α = 0,129 nên công thức trộn gần như chỉ còn nhánh nội dung. Hạn chế
của **một lần khảo sát**, không của công thức.

Độ quan trọng đặc trưng sau khi sửa đọc ra đúng thứ phải đọc được: `cheo.cos`
đứng đầu ở cả hai mô hình cây (0,091 và 0,130) — tức độ gần giữa vector sở
thích và vector món — rồi tới `mon.Vị mặn`, `mon.Tỷ lệ bột đường` và các tích
chéo.

**Bảng này là bảng của tập CHƯA có ràng buộc sức khỏe.** Nó được giữ lại vì
nó là chỗ hai tạo tác ở trên đo được. Bảng đi vào báo cáo là bảng ở §11.7.

### 11.7 Ràng buộc sức khỏe mô phỏng — và phép đo biện minh cho Bộ lọc F1

`ObesityDataSet` không có cột bệnh lý nào, nên nếu không gán gì thì F1 loại
0/2250 lượt và **tầng an toàn của cả hệ thống không có một dòng bằng chứng
nào** trong Chương 3.

#### Phép lấy mẫu phân tầng, và nó phải được ghi ra

Tỉ lệ bệnh thật ở Việt Nam cho 50 người sẽ ra 1–2 người có ràng buộc cứng, và
với 1–2 người thì không đo được gì. Tập này **cố ý giàu ràng buộc**: 21/50
người bị F1 loại ít nhất một món.

Điều này làm tập mẫu **không còn đại diện cho dân số về tỉ lệ bệnh**, nên mọi
con số kiểu "x% người dùng bị loại y món" đọc từ tập này đều vô nghĩa. Thứ
đo được là **cơ chế**: khi một người có ràng buộc, F1 có gỡ đúng phần ràng
buộc ra khỏi khẩu vị hay không.

| điều kiện | người | món bị loại khỏi bộ 45 (riêng điều kiện đó) |
|---|---|---|
| Tăng huyết áp | 12 | 0 |
| Rối loạn mỡ máu | 8 | 0 |
| Đái tháo đường | 7 | 0 |
| Gút | 5 | 11 |
| Dị ứng hải sản | 5 | 11 |
| Ăn chay | 4 | 24 |
| Dị ứng đậu nành | 3 | 5 |
| Dị ứng trứng | 2 | 3 |
| Dị ứng đậu phộng | 2 | 2 |
| Không dung nạp gluten | 2 | 2 |
| Ăn thuần chay | 2 | 24 |

**Ba dòng đầu loại 0 món**, cùng với `Bệnh thận`: quy tắc của chúng là ngưỡng
mềm theo ngày (`scope = 'per_day'`), do Bước 4 pha 5 thi hành chứ không phải
F1. Chúng vẫn được gán — chúng là nhóm phổ biến nhất và chúng chạy tầng quy
tắc mềm — nhưng phép so F1 chỉ dựa trên **tám điều kiện còn lại**.

Bốn điều kiện chuyển hóa (và `Gút`) được gán cho những người có **điểm nguy
cơ cao nhất** tính từ BMI, tuổi và giới, cộng một lượng nhiễu. Tương quan
BMI → đái tháo đường là tương quan **thật**, và đưa nó vào làm phần hồ sơ sức
khỏe của tập này có nghĩa thay vì chỉ để trang trí — nhưng nó là tương quan
**được tiêm vào**, nên không ai được đọc tập này rồi báo cáo nó như một phát
hiện. Nhiễu là cần: không có nó thì tập người tăng huyết áp chính là 12 người
BMI cao nhất, một quan hệ hàm số mà mô hình nào cũng học hoàn hảo.

Ràng buộc **độc lập hoàn toàn với `t_u`** — điểm nguy cơ chỉ đọc hồ sơ sức
khỏe. Đây là điều kiện bắt buộc của phép đo bên dưới: ràng buộc tương quan
với khẩu vị thì không tách được phần F1 gỡ ra khỏi phần khẩu vị thật.

#### Nhiễu lẫn được sinh ra có chủ ý

Với mỗi món F1 không cho người đó ăn, lựa chọn bị **ghi đè thành
`khong_thich`** (xác suất 0,85; phần còn lại là `chua_biet`, không bao giờ là
`thich`). Phép ghi đè chạy **sau** khi đã rút theo khẩu vị, nên `t_u` không
đổi — chỉ thứ *được ghi vào phiếu* mới mang ràng buộc.

Đó đúng là tình huống phiếu giấy tạo ra: một bộ món cố định cho mọi người,
nên người ăn thuần chay buộc phải đánh giá cả phở bò. Và đó là tình huống
`import_swipes.loc_theo_f1` tồn tại để gỡ.

#### Phép đo

`check_simulation.py` phép kiểm 7, trên 21 người có ràng buộc:

| | `cos(p_u, t_u)` |
|---|---|
| dựng vector từ **toàn bộ** 45 lượt | **0,119** |
| dựng vector **sau khi lọc F1** | **0,666** |
| chênh theo từng người | **+0,546 ± 0,089** · tốt hơn ở **21/21 người** |

So **theo cặp** trên cùng một người, không so hai trung bình độc lập: khác
biệt giữa người với người lớn hơn hẳn khác biệt mà F1 tạo ra và sẽ nhấn chìm
phép so.

Đây là bằng chứng định lượng cho chính thiết kế F1-lúc-nhập, và nó **chỉ làm
được trên dữ liệu mô phỏng**: nó cần `t_u`, thứ không ai biết ở dữ liệu người
thật. Cơ chế đọc ra được từ con số 0,119: hồ sơ Rocchio
`p_u = Σ w·v / Σ|w|` trừ đi vector của 24 món mà người ăn thuần chay **không
được ăn**, nên vector kết quả trỏ ra xa mọi món thịt — đọc như "không thích
thịt" thay vì "ăn thuần chay".

Hệ quả của việc lọc: 259/2250 lượt bị gỡ, `interactions` còn 1991 dòng, và
**9/50 người tụt từ `hybrid` xuống `content`** vì `n_signals` xuống dưới 30.
Đó là cơ chế giai đoạn chạy đúng, không phải mất dữ liệu: người ăn thuần chay
vuốt 45 món nhưng chỉ 21 lượt là khẩu vị.

#### Mẫu âm cũng không được lấy món F1 đã chặn

`ml/steps/serve.py` chạy F1 trước mọi phép chấm điểm, nên món bị chặn không bao giờ
là ứng viên lúc phục vụ. Trước khi sửa, **82/880 mẫu âm (9,3%)** là món mà F1
đã loại cho đúng người đó — mẫu âm *quá dễ*: người ăn thuần chay thì mọi món
thịt đều là nhãn 0, đoán được mà không cần biết gì về khẩu vị. `build_dataset`
giờ loại chúng khỏi bể bốc.

Nó cũng là chuyện phân vai: §4 nói F1 là tầng an toàn đặt **trước** mọi mô
hình. Để mô hình học lại cùng phép loại đó là bắt nó làm việc của tầng khác,
bằng một cơ chế mềm hơn, và đổi lấy một con số đánh giá cao hơn thực chất.

Tập đánh giá thì không cần sửa: ứng viên của nó là **chính các mẫu kiểm tra**,
mà chúng đã do trình nạp lọc F1 từ trước, nên món bị chặn không có mặt.

#### Bảng Chương 3 sau khi có ràng buộc

2642 mẫu (swipe 1762 + random_neg 880) · **51** đặc trưng · 50 người · 5 fold:

| phương án | nDCG@5 | nDCG@10 | P@5 | MAP | AUC | F1 |
|---|---|---|---|---|---|---|
| `popularity` | 0,694 ± 0,072 | 0,688 | 0,828 | 0,812 | 0,589 | 0,774 |
| `rule_based` | 0,652 ± 0,053 | 0,666 | 0,780 | 0,805 | 0,594 | 0,801 |
| `content_based` | 0,862 ± 0,062 | 0,816 | 0,900 | 0,850 | 0,677 | 0,767 |
| `hybrid` | 0,867 ± 0,060 | 0,815 | 0,908 | 0,850 | 0,678 | 0,769 |
| `ml` | **0,901 ± 0,017** | 0,849 | 0,960 | 0,873 | 0,694 | 0,834 |

**Câu hỏi nghiên cứu cốt lõi:** `content_based` 0,862 đối lại `popularity`
0,694 — hơn **0,168** nDCG@5, và hơn `rule_based` 0,210.

**`ml` 0,901 cao hơn `content_based` 0,862, nhưng phải đọc kèm độ lệch.**
`content_based` có độ lệch giữa các fold là ± 0,062 — rộng, vì mỗi fold chỉ
10 người và 9 người trong tập đã tụt xuống `content`. Với 5 fold thì thứ tự
giữa hai phương án này **chưa khẳng định được**; thứ khẳng định được là cả
hai hơn hẳn hai mốc không cá nhân hóa.

So với bảng ở §11.6 (chưa có ràng buộc), `popularity` tụt 0,710 → 0,694 và
`rule_based` tụt 0,731 → 0,652. Hợp lý: sau khi F1 gỡ phần ràng buộc, nhãn
còn lại là khẩu vị thuần, và khẩu vị thuần thì **khó** hơn cho một phương án
không cá nhân hóa — phần "ai cũng không thích mấy món này" đã bị gỡ đi, mà
đó chính là phần mà độ phổ biến bắt được.

---

### 11.8 `food.popularity` bị bỏ khỏi đầu vào mô hình — phiên bản `v3`

Mục này ghi lại một phép sửa **làm mọi con số xấu đi và vẫn đúng**, nên nó là
ví dụ rõ nhất trong tài liệu về việc tại sao không được tin vào `mae` một mình.

**Bối cảnh.** Cột `foods.popularity_score` bằng 0 cho cả 771 món suốt từ khi
có lược đồ (mục 12.2). Ngày 2026-12-04 nó được tính lần đầu bằng
`tools/data/update_popularity.py`: **45 món có tín hiệu**, cao nhất `Bắp cải tím
luộc` 0,5215 trên 33/50 lượt thích. 726 món còn lại vẫn 0.

**Mọi chỉ số đều tốt lên.** Huấn luyện lại ngay sau đó, `gradient_boosting`
có `mae` rơi từ **0,2807 xuống 0,2585**, và `food.popularity` lên thành đặc
trưng mạnh nhất của `logistic_regression` (+0,363).

**Và hệ thống hỏng hẳn.** Đo qua `POST /plan` trên 50 người mô phỏng, tỷ lệ
món mới (432 món thêm tháng 12) trong top-20 theo điểm mô hình:

| cấu hình | món mới trong top-20 |
|---|---|
| trước khi tính popularity | 13,9 % |
| **sau khi tính popularity** | **0,0 %** |
| mẫu âm rút từ vùng đã hỏi (`--neg-pool shown`) | 30,6 % |
| **khẩu vị thật `t_u`** | **65,6 %** |
| mức trung tính (432/771) | 56,0 % |

Không một món mới nào vào được top-20 của bất kỳ ai.

**Cơ chế.** Với độ phủ 45/771, cột đó không phải tín hiệu độ phổ biến. Nó là
**chỉ báo cho "đã có ai từng được hỏi về món này chưa"** — khác 0 đúng ở 45
món của bộ phiếu, bằng 0 ở 726 món còn lại. Mô hình dùng nó đúng như vậy và
xếp mọi món chưa ai được hỏi xuống cuối.

Phần `mae` tốt lên là mô hình học "món từng được hỏi là món được thích". Câu
đó **đúng với tập dữ liệu này** và không nói gì về khẩu vị. Nó vô hình trong
số đo giữ lại, vì tập giữ lại cũng rút từ chính 45 món đó.

**Phép sửa.** Bỏ `food.popularity` khỏi hàng đầu vào mô hình
(`ml.dataset.build_feature_row`), nâng phiên bản đầu vào lên `v3`. Cột vẫn
được tính và vẫn dùng: Giai đoạn 0 chấm điểm bằng `w·popularity +
(1−w)·macro_fit` cho người chưa có tín hiệu nào, và phương án đối chứng
`popularity` mà §10.1 đòi vẫn dựng từ cột đó theo fold. Chỉ **đầu vào mô
hình** mất nó — tức giai đoạn không có thông tin nào khác thì được dùng, còn
giai đoạn có thì không được dựa vào.

Sau khi sửa: `mae` của `gradient_boosting` về **0,2806** (gần đúng mức 0,2807
trước khi tính popularity — cột toàn 0 không mang tin gì, nên bỏ nó không mất
gì), và món mới về **14,1 %**.

**Một hệ quả phải tách hai hằng số.** Lần nâng đầu tiên dùng chung
`FEATURE_VERSION` cho cả vector món và hàng đầu vào mô hình. Hậu quả tức thì:
`serve.load_preference_profile` từ chối mọi hồ sơ đóng dấu `v2`, và **cả 50
người rơi từ `hybrid`/`content` về `cold`** trong một bước. Vector món không
đổi một chiều nào — chỉ thứ đưa vào mô hình đổi.

Trong môi trường thật, điều đó sẽ **xóa khẩu vị đã học của mọi người dùng**,
im lặng, như tác dụng phụ của một thay đổi ở đầu vào mô hình. Nên hai khái
niệm được tách: `FEATURE_VERSION` (vector món, vẫn `v2`) và
`MODEL_INPUT_VERSION` (hàng đầu vào, `v3`). Hồ sơ sở thích đóng dấu theo cái
thứ nhất, `ml_models.feature_version` theo cái thứ hai, và
`tools/check/check_ml.py` có ba phép kiểm buộc chúng được phép khác nhau.

**Khoảng hở còn mở.** 14,1 % vẫn còn rất xa 65,6 % mà khẩu vị thật đòi. Phép
sửa này chặn được cách hỏng tệ nhất, không chữa được gốc: với tín hiệu phủ
45/771 món, mô hình học rằng **vùng đặc trưng chưa ai được hỏi là vùng bị
chối**, vì mẫu âm ngẫu nhiên rút từ cả danh mục còn mẫu dương chỉ có ở bộ
phiếu. `ml/training/build_dataset.py` có cờ `--neg-pool shown` đưa con số lên 30,6 %
nhưng chỉ còn 221 mẫu âm thay vì 880, làm vỡ tính tỷ lệ mà mục 9 dựng ra để
bảo vệ. Đó là đánh đổi chưa chốt, và mặc định vẫn là `catalogue`.

## 12. Danh sách việc cần làm

| # | Việc | Trạng thái |
|---|---|---|
| 1 | Bộ lọc F1 đối chiếu `condition_rules` | **Xong** — `ml/steps/f1_filter.py` |
| 2 | Trích xuất đặc trưng phía server (Python) | **Xong** — `ml/core/features.py`, có kiểm chứng chéo |
| 3 | Bộ dựng tập dữ liệu: 7 nguồn → `ml_training_samples` | **Xong** — `ml/training/build_dataset.py` |
| 4 | Huấn luyện 3 thuật toán, ghi `ml_models` | **Xong** — `ml/training/train.py` |
| 5 | So sánh 4 phương án đối chứng → `ml_evaluations` | **Xong** — `ml/training/evaluate.py` |
| 6 | Phục vụ mô hình `is_active = 1` | **Xong** — `ml/steps/serve.py` |
| 7 | Rocchio + cái túi đa chiều **5 pha** | **Xong** trong app Flutter |
| 8 | Cơ chế 70-30 cấp ngày | **Xong**, có test |
| 9 | Tính `foods.popularity_score` từ tín hiệu thật | **Xong** — `tools/data/update_popularity.py`, chờ dữ liệu |
| 10 | Thu dữ liệu từ người dùng thật | Bộ công cụ **xong**; **dữ liệu thật chờ thu**. Tập **mô phỏng** đã nạp vào CSDL và cả đường ống đã chạy hết — xem §11.4–11.7 |
| 11 | Hạn mức theo ngày từ nhật ký + thực đơn | **Xong** — `ml/steps/daily_limits.py` |
| 12 | Lý do bị F1 loại, ba bậc | **Xong** — `f1_filter.ly_do_loai` |
| 13 | Thi hành ràng buộc mềm | **Xong** — `scoring.hinh_phat`; phạm vi `per_meal` **chưa có tầng nhận** |
| 14 | Giải thích gợi ý bằng câu | **Xong** — `serve.dong_gop`, `serve.cau_giai_thich` |
| 15 | Bốn màn giải thích trong Flutter | **Xong** — `mobile/lib/features/plan/`, `mobile/lib/data/rules/` |

**Mục 1–9 và 11–15 đã xong về mã. Mục 10 là thứ duy nhất còn chặn**, và nó
không phải việc lập trình: đường ống chạy đầy đủ nhưng trên 0 người dùng, nên
mọi con số nó sinh ra hiện giờ là của dữ liệu giả. Chạy
`python -m ml.training.build_dataset --version v1` lúc này trả về:

```
tổng                0
Chưa có tín hiệu nào trong CSDL — không có gì để dựng.
```

Đoạn trên là trạng thái của CSDL **trống**. Với tập mô phỏng đã nạp (§11.5)
thì cùng câu lệnh đó trả về 2642 mẫu, `train.py` ghi 3 mô hình và
`evaluate.py` ghi 825 dòng `ml_evaluations` — bảng so sánh của Chương 3 ở
§11.6. Dữ liệu người thật khi có sẽ đi đúng đường đó qua
`tools/data/import_swipes.py`.

Toàn bộ phần Python nằm ở thư mục `ml/`, chạy theo thứ tự:

```
ml/core/features.py  →  ml/training/build_dataset.py  →  ml/training/train.py  →  ml/training/evaluate.py
  (vector)          (ml_training_samples)   (ml_models)     (ml_evaluations)
                                                 │
                                                 ▼
                                            ml/steps/serve.py
                                      (chấm điểm cho người dùng)

ml/steps/f1_filter.py  — tầng an toàn, chạy TRƯỚC mọi phép chấm điểm
ml/core/rocchio.py    — hồ sơ Rocchio: dựng tập, đánh giá và phục vụ đều dùng
ml/core/scoring.py    — công thức chấm điểm bốn giai đoạn, **một chỗ duy nhất**
ml/core/dataset.py    — ghép ba khối đặc trưng thành ma trận đầu vào
```

Hai công cụ dựng và kiểm dữ liệu mô phỏng nằm ngoài `ml/` vì chúng là công cụ
chuẩn bị dữ liệu, không phải một tầng của đường ống:

```
tools/data/gen_taste_vectors.py    sinh lượt vuốt từ vector khẩu vị ẩn — §11.4
tools/check/check_simulation.py  8 phép kiểm tín hiệu + 1 phép thử phủ định
tools/data/import_simulation.py nạp 50 hồ sơ + lượt vuốt vào CSDL — §11.5, §11.7
```

Và tầng HTTP, thứ biến `ml/` từ một thư viện thành một **dịch vụ**:

```
ml/api.py               10 endpoint nội bộ — đặc tả mục 8
ml/core/time_vn.py            một đồng hồ duy nhất cho Python: Asia/Ho_Chi_Minh
tools/run/run_ml_service.py  nối .env, sinh ML_INTERNAL_KEY, chạy uvicorn
tools/smoke/smoke_ml_api.py   227 phép kiểm qua HTTP thật trên CSDL thật
```

Trước `ml/api.py`, `ml/steps/serve.py` chạy được từ dòng lệnh nhưng Backend viết
bằng C# **không có đường nào gọi tới**. Đó là một trong hai mối nối còn thiếu
giữa ba tầng, và nó chặn các đợt 4, 5, 6 của Backend — khảo sát khẩu vị, sinh
thực đơn, gợi ý — chứ không phải việc thiếu endpoint công khai.

Phụ thuộc Python nay ghi ở `requirements.txt`. Trước đó repo không ghi phụ
thuộc ở đâu cả.

### 12.0 Hai bộ kiểm, và vì sao cần cả hai

```
tools/check/check_ml.py       287 mục · hàm thuần   · KHÔNG cần CSDL
tools/check/check_ml_e2e.py   213 mục · cả đường ống · tự dựng CSDL riêng rồi tự xóa
tools/check/check_step4.py    178 mục · 6 pha dựng thực đơn · KHÔNG cần CSDL
tools/check/check_contrast.py  20 cặp · tương phản bảng màu theo WCAG 2.1 AA
tools/check_flowchart.py  4 phép · sơ đồ ↔ đặc tả API ↔ lược đồ CSDL
tools/data/gen_entities.py          · 25 bảng · 231 cột, C# ↔ db/schema.sql
tools/check/check_be_parity.py       · Bước 1: Python ↔ C# ↔ Dart (gọi hai bộ dưới)
tools/smoke/smoke_ml_api.py   227 mục · 10 endpoint nội bộ của ML Service
tools/smoke/smoke_backend.py  702 mục · 47 endpoint trên MySQL thật
tools/check/check_energy_cohort.py   · cam kết ±10 % trên 50 người × 10 lượt rút
cd backend && dotnet test 267 mục, Bước 1 phía C#, KHÔNG cần CSDL
cd mobile && flutter test 313 mục, gồm 6 mục đối chiếu vector Dart ↔ Python
                                  và 5 mục đối chiếu Bước 4 Dart ↔ Python
                                  (3 mục bị bỏ qua: `Gender` của Dart không có
                                  `other`, bản C# xử lý bằng trung điểm hai
                                  hằng số Mifflin)
tools/data/measure_pipeline_figures.py · đo lại mọi con số phụ thuộc danh mục
                                    mà tệp này trích dẫn; nó in, không ghi
```

`check_be_parity.py` tồn tại vì **Bước 1 được hiện thực ba lần** — máy chủ
(C#), ứng dụng (Dart) và bản tham chiếu (Python). Ba bản chạy ở ba tầng và
không bao giờ gặp nhau, nên khi chúng lệch thì không gì báo ra: ứng dụng hiện
một hạn mức năng lượng, máy chủ sinh thực đơn theo một hạn mức khác, và cả
hai con số đều trông hợp lý. Lần chạy đầu bắt được ba chỗ lệch có thật — xem
`backend/README.md`.

`check_ml.py` kiểm **ca biên** mà dữ liệu thật không có: cả tập chỉ một mức
năng lượng, người dùng vuốt toàn `neutral`, một người không có món nào đáng
gợi ý, `k` lớn hơn số món. Các chỉ số xếp hạng được đối chiếu với **giá trị
tính bằng tay**, không đối chiếu với kết quả của chính đoạn mã đang kiểm —
một bài kiểm so mã với chính nó chỉ phát hiện được thay đổi, không phát hiện
được sai.

`check_ml_e2e.py` chạy cả bốn script nối tiếp trên một CSDL riêng: sao dữ
liệu món thật sang để vector vẫn là vector thật, dựng người dùng giả phủ cả
bốn giai đoạn, chạy hết rồi xóa CSDL. Nó **không bao giờ ghi vào
`nutrition_rec`**.

Nhãn của dữ liệu giả được gắn **ngẫu nhiên**, và đó là chủ ý: nó tạo ra một
**chốt canh rò rỉ dữ liệu**. Nếu đường ống không rò rỉ thì mô hình buộc phải
cho kết quả quanh mức tình cờ — một AUC đẹp ở đây là *bằng chứng có rò rỉ*,
không phải tin tốt. Đây cũng là lý do không sinh hồ sơ giả với khẩu vị đã
biết: làm vậy thì mô hình học lại đúng quy luật mình vừa bịa ra, và chốt canh
mất tác dụng (§11.2).

### 12.0.1 Bốn chỗ hai bản cài đặt có thể lệch nhau trong im lặng

Phần học máy có bốn chỗ mà **cùng một công thức bị cài ở hai nơi**. Lệch nhau
ở bất kỳ chỗ nào trong bốn chỗ này đều không báo lỗi: cả hai bên vẫn chạy,
vẫn trả về số trong [0, 1], chỉ là chúng mô tả hai hệ thống khác nhau. Mỗi
chỗ được khóa lại bằng một cơ chế riêng:

| Hai bản | Rủi ro nếu lệch | Khóa bằng |
|---|---|---|
| Vector món: Dart ↔ Python | Huấn luyện trên một không gian, suy luận trên một không gian khác | `food_vector_parity_test.dart` — đối chiếu từng chiều |
| Chấm điểm: đánh giá ↔ phục vụ | Con số báo cáo không nói về hệ thống đang chạy | Cả hai gọi `ml/core/scoring.py`, không bên nào tự cài |
| Ghép hàng đặc trưng: huấn luyện ↔ suy luận | Mô hình nhận sai thứ tự cột | Cả hai gọi `dataset.dung_hang_dac_trung` |
| Phiên bản đặc trưng: mô hình ↔ mã | Mô hình cũ được nạp với vector mới | `feature_version` kiểm ở 3 chỗ trong `ml/steps/serve.py` |

### 12.0.2 Tầng phục vụ hạ cấp **có công bố**

`ml/steps/serve.py` chọn giai đoạn theo `n_signals`, không theo mô hình nào đang
có. Khi giai đoạn đòi mô hình mà không dùng được, nó lùi về giai đoạn thấp
hơn và **nói ra lý do** trong `KetQuaGoiY.canh_bao`:

- không có mô hình nào `is_active = 1`;
- có **nhiều hơn một** mô hình `is_active = 1` — từ chối chọn bừa, vì chọn
  bừa là một quyết định không tái lập được (`is_active` không có ràng buộc
  duy nhất ở mức lược đồ);
- `feature_version` của mô hình khác của mã hiện tại;
- `ten_dac_trung` lưu trong tệp mô hình không khớp không gian hiện tại — tức
  là danh mục món đã đổi và phải huấn luyện lại;
- vector trong `user_preference_profiles` sai phiên bản hoặc thiếu chiều.

Âm thầm trả về điểm trung tính thì thực đơn vẫn sinh ra được, trông vẫn bình
thường, và không ai biết phần học máy đã ngừng hoạt động từ bao giờ.

### 12.1 Nút cổ chai hóa ra không phải mã

Việc **2** từng được xem là nút cổ chai, và phần kỹ thuật của nó đúng là khó:
hai bản trích đặc trưng **phải cho ra cùng một vector**, vì lệch nhau là mô
hình huấn luyện trên một không gian và suy luận trên một không gian khác — một
lỗi không bao giờ báo ra, vì mô hình vẫn chạy và vẫn trả về số.

Đã xử lý bằng kiểm chứng chéo: `tools/check/check_feature_parity.py` sinh tệp mẫu từ
CSDL (đầu vào + vector mong đợi), và `mobile/test/food_vector_parity_test.dart`
đối chiếu danh sách nhóm món, sáu tham số min–max và **từng chiều của từng
món**. Đã thử phủ định bằng cách làm lệch một chiều đi `1e-6`: bài kiểm đổ và
chỉ ra đúng món nào, chiều nào.

Ba cái bẫy gặp khi dịch, ghi ở đầu `ml/core/features.py`: `kcal` làm tròn khác nhau
giữa Dart và Python; ba chiều macro là tỷ lệ **năng lượng** chứ không phải tỷ
lệ gam; thứ tự sắp xếp tên nhóm món.

Việc **6** đã xong ở `ml/steps/serve.py` — xem §12.0.2. `ml/training/train.py --activate`
đặt `is_active = 1` và hạ cờ của mọi mô hình khác **trong cùng giao dịch**,
còn `scaler_params` lưu đủ tham số để nạp lại mà không tính lại gì: tính lại
trung bình và độ lệch trên dữ liệu mới là một lỗi âm thầm làm điểm số lệch
dần theo thời gian.

Nhưng **nút cổ chai thật là việc 10**. Năm việc mã đã xong và chạy được;
chúng chỉ chưa cho ra con số nào, vì bảy nguồn tín hiệu đều trống. Việc 10 là
việc duy nhất có độ trễ tính theo tuần, nên nó phải chạy song song với mã, chứ
không chờ mã xong.

### 12.2 `popularity_score` — mốc so sánh từng suy biến

Phát hiện khi chạy `ml/training/evaluate.py` lần đầu: **cả 318 món đều có
`popularity_score = 0`**, vì cột này mới chỉ có `DEFAULT 0` mà chưa ai tính.
Đo lại ngày 2026-12-02, ở danh mục 771 món: **vẫn là 771/771 món bằng 0** —
việc thêm 453 món không chạm tới cột này.

**Đã tính, ngày 2026-12-04.** `tools/data/update_popularity.py` chạy được trên tín
hiệu mô phỏng: **45/771 món có điểm**, cao nhất `Bắp cải tím luộc` 0,5215.
Nhưng độ phủ 45/771 làm cột này trở nên **nguy hiểm khi dùng làm đặc trưng
mô hình** — nó thành chỉ báo "đã có ai được hỏi về món này chưa". Vì vậy nó
đã bị bỏ khỏi đầu vào mô hình ở phiên bản `v3`; mục 11.8 có cả phép đo. Cột
vẫn phục vụ Giai đoạn 0 và phương án đối chứng, nên vấn đề mà mục này nêu —
một mốc so sánh suy biến — đã đóng.

Hậu quả nghiêm trọng hơn vẻ ngoài của nó. §10.1 đặt `popularity` làm phương án
**bắt buộc phải vượt qua**, nên nếu nó bằng nhau ở mọi món thì nó không sắp
được thứ tự nào: mọi món hòa điểm, và `precision@5` thu được chỉ phản ánh
**cách phá hòa**. Con số vẫn in ra bình thường — đó mới là chỗ nguy hiểm, vì
nó biến câu hỏi nghiên cứu cốt lõi thành một phép so với nhiễu.
`ml/training/evaluate.py` giờ phát hiện và ghi rõ *"phép so này CHƯA có hiệu lực"* thay
vì in một con số trông có vẻ dùng được.

`ml/steps/popularity.py` tính nó bằng **chặn dưới khoảng tin cậy Wilson** trên tỷ
lệ người thích, đếm **người dùng phân biệt** chứ không đếm lượt:

    n_thấy(món)  = số người có bất kỳ tín hiệu nào về món
    n_thích(món) = số người có ít nhất một tín hiệu dương

Đếm người vì một người ăn cùng một món hai mươi lần sẽ một mình đẩy món đó
lên đầu bảng nếu đếm lượt, trong khi "phổ biến" phải nghĩa là *nhiều người*
thích. Dùng Wilson vì tỷ lệ thuần cho kết luận sai với cỡ mẫu nhỏ: món 2/2 ra
1,00 và đứng trên món 90/100. Wilson trả lời đúng câu cần hỏi — *tỷ lệ thật
sự ít nhất là bao nhiêu* — nên 2/2 → 0,3424 còn 90/100 → 0,8256, và món ít
dữ liệu bị kéo về 0 một cách tự nhiên mà không cần đặt tay ngưỡng "tối thiểu
N người".

Món chưa có tín hiệu nhận 0. Đó là một lựa chọn, không phải sự thật: 0 ở đây
nghĩa là "chưa chứng minh được là phổ biến". Lấy trung bình danh mục cho
chúng thì sẽ **bịa ra** một độ phổ biến mà không ai từng thể hiện.

Mã đã xong, nhưng **giá trị vẫn là 0 cho tới khi có dữ liệu thật** — nó là
đại lượng suy ra từ hành vi, nên phụ thuộc việc 10.

### 12.3 Giao thức đánh giá ngoại tuyến — hai lần rò rỉ đã tìm ra

Hai lỗi dưới đây do **chốt canh rò rỉ** của `tools/check/check_ml_e2e.py` phát hiện
(§12.0). Cả hai đều không gây lỗi, không làm sai số chiều, và đều làm kết quả
**đẹp hơn thực tế** — tức là đúng loại lỗi mà một bài kiểm thông thường không
bắt được.

**Rò rỉ 1 — độ phổ biến tính trên cả fold kiểm tra.** Với nhãn ngẫu nhiên
hoàn toàn, `popularity` đạt nDCG@5 = 0,796 và AUC của mô hình nhảy từ 0,48
lên 0,67. Nguyên nhân: `foods.popularity_score` tính từ **mọi** tín hiệu, nên
một món mà chính người bị kiểm đã thích đã góp phần đẩy điểm phổ biến của nó
lên — "độ phổ biến" khi đó mang sẵn thông tin về nhãn của tập kiểm tra. Rò rỉ
vào cả phương án đối chứng *và* đặc trưng `mon.do_pho_bien` của mô hình.

Khi **phục vụ** thì không có rò rỉ: độ phổ biến tính từ quá khứ, dùng cho
tương lai. Rò rỉ chỉ xuất hiện trong đánh giá ngoại tuyến, nơi "quá khứ" và
"tương lai" bị cắt theo *người dùng* chứ không theo *thời gian*. Nên
`ml/training/evaluate.py` **dựng lại độ phổ biến từ riêng các fold huấn luyện** cho
từng fold.

Từ phiên bản đầu vào mô hình `v3`, nó **không còn phải ghi đè cột đặc trưng**,
vì cột đó đã bị bỏ khỏi hàng đầu vào — xem mục 11.8. Phép dựng lại vẫn giữ,
cho phương án đối chứng `popularity` và cho `rule_based`.

**Rò rỉ 2 — mẫu âm ngẫu nhiên nằm trong tập đánh giá.** Sau khi sửa rò rỉ 1,
`popularity` vẫn đạt nDCG@5 = 0,549 trên nhãn ngẫu nhiên. Nguyên nhân:
`random_neg` là món **chưa từng hiển thị** cho người đó, nên độ phổ biến của
nó bằng 0, và *bất cứ* phương án nào dùng độ phổ biến đều tách được mẫu âm
ngẫu nhiên khỏi tín hiệu thật mà **không cần biết gì về khẩu vị**.

Nên `random_neg` chỉ dùng để **huấn luyện**, không dùng để **đánh giá**. Nó
vốn không phải sở thích đã quan sát được mà là một phỏng đoán — §9 cho nó
trọng số 0,200, thấp nhất trong bảy nguồn, đúng vì vậy. Nhưng nó vẫn phải ở
trong tập huấn luyện: không có mẫu âm, mô hình chỉ thấy những món hệ thống đã
chọn để hiển thị và sẽ học cách tái tạo lại chính bộ lọc của hệ thống thay vì
học khẩu vị.

**Kiểm bằng AUC, không kiểm bằng nDCG.** Sau hai lần sửa, cả năm phương án
đều về AUC 0,46–0,50 trên nhãn ngẫu nhiên. nDCG@5 của chúng vẫn trải từ 0,35
đến 0,61 — và đó **không** phải dấu hiệu còn rò rỉ: nDCG@5 không có mức tình
cờ xác định, nó phụ thuộc độ dài danh sách của từng người và số món hòa điểm.
AUC thì có mức tình cờ là 0,5 bất kể phân bố nhãn. Đây là điều phải nhớ khi
đọc bảng kết quả thật: **chênh lệch nDCG giữa hai phương án chỉ có nghĩa khi
đọc cùng với AUC.**

---

## 13. Những gì KHÔNG làm, và vì sao

| Không làm | Lý do |
|---|---|
| Lọc cộng tác (collaborative filtering) | Cần nhiều người dùng. Đề cương xếp vào hướng phát triển |
| Phân cụm nhóm khẩu vị | Hướng phát triển — rút ngắn khởi đầu nguội khi đã có dữ liệu |
| Mạng nơ-ron | Dữ liệu bảng cỡ nhỏ; cây tăng cường gradient tốt hơn và giải thích được |
| Mô hình riêng từng người ở Giai đoạn 2 | Quá khớp, và vận hành hàng trăm mô hình không khả thi |
| Nhận diện món ăn từ ảnh | Hướng phát triển đã nêu trong đề cương |

Ghi rõ danh sách này trong báo cáo có ích: nó cho thấy các lựa chọn là **có
chủ ý**, không phải do thiếu sót.
