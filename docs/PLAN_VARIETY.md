# Thực đơn lặp lại giữa các ngày

Bản nháp để chốt hướng sửa. Trả lời bằng cách viết `->` sau mỗi câu hỏi,
như `VOICE_AGENT_FUNCTIONS.md`.

---

## A · Hiện trạng, đo thật

Hai môi trường, cùng kho 771 món.

| | cục bộ, 7 ngày | production, 39 ngày |
|---|---|---|
| Tổ hợp bữa sáng khác nhau | 3 | 5 |
| Suất đã sinh | 68 | 431 |
| Món khác nhau từng xuất hiện | 26 (3,4% kho) | **52 (6,8% kho)** |
| Bữa phụ | *Bò bía* 7/7 ngày | *Bánh cống* **39/39 ngày** |

Trên production, bữa tối *Bánh xu xê + Cá lòng tong kho + Cải ngồng luộc +
Cháo trai* giữ nguyên 6 trong 7 ngày đầu. Ba ngày liên tiếp của tài khoản
thử cục bộ giống hệt nhau cả bốn bữa.

`docs/SYSTEM_ARCHITECTURE.md` đã lường trước đúng chuyện này và gọi tên nó
là **bong bóng lọc**, kèm phép đo *"số món khác nhau đã xuất hiện sau N
ngày"*. Giờ có con số: **52 sau 39 ngày**.

## B · Nguyên nhân

Hai dòng mã nói hết.

Trong `ml/steps/menu_builder.py`, mỗi suất chọn hồ sơ khẩu vị theo việc nó
là suất thăm dò hay không:

```python
active = explore_profile if slot.explore else self.profile
```

và `_greedy_pick` là **argmax thuần** — không bốc thăm, không nhiễu:

```python
value = density * (0.35 + 0.65 * fit)
if value > best_value: ...
```

Nên với cùng một hồ sơ, cùng kho món, cùng mục tiêu năng lượng, suất khai
thác cho ra **đúng cùng một món, mọi ngày**. Chỉ 30% suất thăm dò là xoay
vector khẩu vị nên khác đi.

Thực nghiệm: dựng **cùng một ngày ba lần** cho một tài khoản.

| | giống cả ba lần | từng xuất hiện |
|---|---|---|
| Suất khai thác | **6 món** | 9 |
| Suất thăm dò | 0 món | 5 |

Bữa sáng ra y hệt cả ba lần. Bữa phụ cũng vậy.

Và không có ký ức nào giữa các ngày: thứ duy nhất bị loại khỏi lượt chọn là
`exclude_food_ids`, mà chú thích trong `ml/steps/plan.py` nói rõ nó là
*"những món người dùng đã ăn **hôm nay**"*. Mỗi ngày được dựng độc lập.

**Cơ chế thăm dò không hỏng.** Đo trên tài khoản thử: 14/68 suất là suất
thăm dò, `exploration_ratio` = 0,30 đúng cấu hình. Vấn đề là 70% còn lại
tất định, và 30% kia cũng bốc độc lập từng ngày nên chỉ rải quanh cùng một
vùng điểm cao.

## C · Một ràng buộc chi phối mọi phương án

Step 4 có **hai bản**: `ml/steps/menu_builder.py` và
`mobile/lib/data/recommender/menu_builder.dart`, được `tools/check/check_step4_parity.py`
so từng con số qua `mobile/test/fixtures/step4_parity.json`. Chú thích trong
bản Python còn ghi một chỗ cố tình giữ nguyên cái sai *"vì bộ kiểm đối chiếu
so hai bản, sửa một bên sẽ làm lệch mọi con số của Chương 3"*.

Nghĩa là: **đụng vào bên trong `MenuBuilder` là phải sửa cả hai bản và dựng
lại fixture.** Phương án nào làm được mà không đụng vào đó thì rẻ hơn hẳn.

## D · Ba hướng

### D1 · Loại món vừa phục vụ gần đây — *khuyến nghị*

Mở rộng danh sách `exclude_food_ids` mà backend đã gửi sẵn: ngoài món đã ăn
hôm nay, thêm món đã **xuất hiện trong thực đơn N ngày gần nhất**.

- Chạm: `MealPlanUseCases.AskAsync` và một truy vấn `meal_plan_items` mới.
- **Không đụng `MenuBuilder`** → bộ kiểm đối chiếu không lay chuyển.
- Giải thích được trong báo cáo bằng một câu.
- Rủi ro: loại cứng có thể vét cạn một vai món. Vai mỏng nhất là `drink` 54
  món; N = 7 thì nhiều nhất bỏ 7, vẫn thừa. Nhưng người khai nhiều dị ứng có
  kho an toàn nhỏ hơn nhiều, và khi vai cạn thì `build` **lặng lẽ bỏ suất
  đó** — bữa thiếu món mà không ai báo. Nên cần van an toàn.

### D2 · Phạt theo độ mới thay vì loại

Nhân điểm với một hệ số suy giảm theo số ngày kể từ lần phục vụ gần nhất.

- Mềm hơn, không bao giờ làm cạn vai món.
- Nhưng nằm **bên trong** `_greedy_pick` → kéo theo bản Dart và fixture
  Chương 3. Đắt gấp nhiều lần D1.

### D3 · Gieo ngẫu nhiên theo ngày

Cho cả suất khai thác một chút nhiễu, gieo theo `(user, ngày)`.

- Rẻ, nhưng xoá ranh giới khai thác / thăm dò — tức xoá luôn phép đo 70-30
  mà báo cáo đang dựa vào. Tôi không khuyến nghị.

## E · Cần bạn chốt

1. Chọn hướng nào? -> Hướng D1, tuy nhiên cần "1 vòng loop" để khi hết món thì nó mới được phép lặp lại trong số ngày quy định ở vấn đề 2

2. **N bằng mấy ngày?** 3 thì thực đơn tuần vẫn lặp hai lần; 7 thì mỗi tuần
   không món nào lặp, nhưng với người kén ăn có thể phải lôi lên những món
   họ ít thích. -> 5 - tôi lấy trung bình cộng

3. **Van an toàn khi một vai món sắp cạn**: bỏ bớt quy tắc cho riêng vai đó
   (ưu tiên giữ đủ món trong bữa), hay cứ để bữa thiếu món? -> Như đã nói ở vấn đề 1, tôi nghĩ cần 1 vòng loop

4. Loại theo **món đã phục vụ** hay chỉ **món đã ăn thật**? Phục vụ thì
   tránh lặp triệt để hơn; đã-ăn thì tôn trọng việc người dùng bỏ qua món
   họ không đụng tới, nhưng món bị bỏ qua sẽ cứ hiện lại mỗi ngày. -> dùng món đã phục vụ

5. Chế độ **ngoại tuyến** dùng bản Dart và sẽ vẫn lặp. Sửa luôn cho khớp,
   hay chấp nhận lệch và ghi vào tài liệu? -> Sửa luôn

---

## F · Chốt, và một phát hiện làm đổi phạm vi

### Quy tắc đã chốt

> Một món đã **xuất hiện trong thực đơn** 7 ngày gần nhất thì không được
> đề xuất lại — trừ khi tôn trọng điều đó sẽ làm một vai món không còn đủ
> lựa chọn, khi ấy những món phục vụ **lâu nhất được nhả ra trước**, nên
> vòng quay khép lại thay vì bữa ăn mất suất.

Mục E chốt N = 5. Sau khi đo thật trên 21 ngày, con số được nâng lên **7** —
lý do ở mục G.

Câu "nhả lâu nhất trước" chính là vòng loop ở câu 1 và van an toàn ở câu 3:
chúng là một thứ. Loại trừ là **mềm và có thứ tự**, không phải bật/tắt.

### Phát hiện: ngoại tuyến đang tốt hơn trực tuyến

`mobile/lib/data/session.dart:267` đã có sẵn quy tắc này, kèm chú thích nói
đúng chẩn đoán ở mục B:

> *"Keep yesterday's dishes out so consecutive days differ. Without this the
> builder, fed the same profile and targets, returns the same top-scoring
> menu for every day of the week."*

Nhưng nó chỉ lùi **một ngày**, và van an toàn là toàn-bộ-hoặc-không:
`_minPoolForVariety = 16` — kho đã lọc còn dưới 16 món thì bỏ hẳn quy tắc
cho cả ngày, mọi vai món.

Nên phạm vi không phải "thêm quy tắc mới ở hai nơi" mà là:

| | hiện tại | sau khi sửa |
|---|---|---|
| Ngoại tuyến (Dart) | lùi 1 ngày, van toàn-hoặc-không | lùi 7 ngày, nhả lâu nhất trước, **theo từng vai** |
| Trực tuyến (ML) | **không có gì** | như trên |

Điều này cũng giải thích vì sao lỗi không ai thấy sớm: người phát triển thử
ngoại tuyến thì thực đơn có đổi.

### Van an toàn — cỡ bao nhiêu

Số suất mỗi vai cần trong một ngày, đọc từ `MEAL_STRUCTURE`:

| vai | suất/ngày | kho đầy đủ | loại sau 7 ngày |
|---|---|---|---|
| `main` | 3 | 174 | 15 |
| `side_protein` | 1–2 | 236 | ≤10 |
| `snack` | 1–2 | 65 | ≤10 |
| `dessert` | 0–2 | 79 | ≤10 |
| `side_veg` | 1 | 95 | 5 |
| `soup` | 0–1 | 68 | ≤5 |
| `drink` | 0–1 | 54 | ≤5 |

Với kho đầy đủ thì **không vai nào cạn** — van chỉ bật sau khi lọc F1 cho
người khai nhiều dị ứng hoặc bệnh lý. Ngưỡng giữ lại: **gấp đôi số suất vai
đó cần trong ngày, tối thiểu 3**, để phép tìm kiếm cục bộ ở phase 3 còn thứ
để hoán đổi.

### Nơi đặt mã

Loại trừ xảy ra **trước** khi `MenuBuilder` nhận danh sách ứng viên, ở cả
hai bản. Bên trong `MenuBuilder` không đổi một dòng nào, nên
`check_step4_parity` và các con số Chương 3 không lay chuyển — đó là lý do
mục D chọn D1 thay vì D2.

---

## G · Đo sau khi sửa, và vì sao N thành 7

Tài khoản thử, **21 ngày liên tiếp qua API thật**, 191 suất.

| phép đo | N = 5 |
|---|---|
| Trùng món trong cùng một ngày | 0 |
| Lặp lại trong cửa sổ | **0** |
| Van an toàn phải nhả món | 0 lần |
| Món khác nhau | 100 |

Quy tắc được tôn trọng tuyệt đối. Nhưng phân bố khoảng cách giữa hai lần một
món xuất hiện lại nói thêm một điều:

```
 6 ngày  █████████████████████████████████████████████████████  (53)
 7 ngày  ███████████  (11)
 8 ngày  ███  (3)
 9–18    █████████████████████████  (24)
```

**53 trong 91 lần là đúng 6 ngày** — món quay lại ngay ngày đầu tiên nó được
phép. Đó là chữ ký của argmax: loại hết món gần đây xong, món điểm cao nhất
*còn lại* vẫn thắng. Nên thực đơn không ngẫu nhiên hoá; nó **xoay vòng với
chu kỳ N + 1 ngày**.

Thấy rõ nhất ở bữa phụ, nơi chỉ có một suất và một vai món:

| bữa | tổ hợp khác nhau / 21 ngày (N = 5) |
|---|---|
| trưa | 17 |
| tối | 17 |
| sáng | 9 |
| **phụ** | **6** |

Sáu món phụ xoay vòng suốt ba tuần, dù kho có 65 món vai đó.

**Nên N được nâng lên 7**, cho chu kỳ 8 ngày: không tuần nào lặp lại chính
nó. Kho đầy đủ chịu được N lớn hơn nhiều — vai mỏng nhất `drink` có 54 món
và cần 1 suất/ngày, tới N = 50 vẫn chưa chạm van.

Đây là giới hạn còn lại của hướng D1, và nó đáng ghi ra: D1 **không** làm
thực đơn đa dạng theo nghĩa ngẫu nhiên, nó chỉ đẩy chu kỳ lặp ra xa. Muốn
phá hẳn khuôn thì phải chạm vào cách chấm điểm — tức D2, với cái giá đã nói
ở mục C.
