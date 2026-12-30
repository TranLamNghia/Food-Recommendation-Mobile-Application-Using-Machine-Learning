"""Kiểm quy tắc tránh lặp thực đơn — `ml.steps.plan.thin_out_recent`.

Quy tắc, viết trong `docs/PLAN_VARIETY.md`:

> Một món đã xuất hiện trong thực đơn 5 ngày gần nhất thì không được đề
> xuất lại — trừ khi tôn trọng điều đó làm một vai món không còn đủ lựa
> chọn, khi ấy những món phục vụ **lâu nhất được nhả ra trước**, nên vòng
> quay khép lại thay vì bữa ăn mất suất.

Vế thứ hai là vế dễ sai và khó thấy. Nó chỉ bật khi kho an toàn của một
người bị dị ứng cắt xuống còn vài món — nghĩa là nó sẽ **không bao giờ**
chạy trong lúc thử tay trên kho đầy đủ 771 món, và nếu nó sai thì cái sai
chỉ lộ ra ở đúng người dùng ít có khả năng mô tả lại lỗi nhất.

Bộ kiểm này dựng món giả, không cần cơ sở dữ liệu, nên chạy được ở mọi nơi:

    python tools/check/check_plan_variety.py
"""

from __future__ import annotations

import os
import sys

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))

from tools import _env  # noqa: E402

_env.use_utf8()

from ml.core.features import Food  # noqa: E402
from ml.steps.plan import _floor_for, servings_needed, thin_out_recent  # noqa: E402


def mon(food_id: str, role: str) -> Food:
    """Một món giả, chỉ đúng hai trường mà quy tắc nhìn tới."""
    return Food(
        id=food_id, name=food_id, category="thử", dish_role=role,
        spice_level=0, kcal=300, protein=10.0, carb=30.0, fat=5.0,
        sugar=1.0, sodium=100.0, fiber=2.0,
    )


def ids(foods) -> set[str]:
    return {f.id for f in foods}


class Ket:
    """Gom kết quả, để một phép sai không che mất những phép sau."""

    def __init__(self) -> None:
        self.hong: list[str] = []
        self.chay = 0

    def la(self, ten: str, thuc_te, mong_doi) -> None:
        self.chay += 1
        if thuc_te == mong_doi:
            print(f"  ✓ {ten}")
        else:
            print(f"  ✗ {ten}")
            print(f"      mong đợi : {mong_doi}")
            print(f"      thực tế  : {thuc_te}")
            self.hong.append(ten)


def main() -> int:
    k = Ket()

    print("\n1. Số suất mỗi vai cần trong một ngày")
    # Đọc thẳng từ MEAL_STRUCTURE, nên nếu cấu trúc bữa đổi thì con số này
    # đổi theo — và ngưỡng an toàn đổi theo cùng.
    k.la("main: sáng + trưa + tối", servings_needed("main"), 3)
    k.la("drink: chỉ bữa sáng, tuỳ chọn", servings_needed("drink"), 1)
    k.la("snack: bữa phụ + tuỳ chọn bữa sáng", servings_needed("snack"), 2)
    k.la("ngưỡng giữ lại của main = số suất một ngày", _floor_for("main"), 3)
    k.la("ngưỡng của drink", _floor_for("drink"), 1)

    print("\n2. Không có món nào gần đây thì không bỏ gì")
    pool = [mon(f"m{i}", "main") for i in range(10)]
    giu, canh = thin_out_recent(pool, [])
    k.la("giữ nguyên cả kho", ids(giu), ids(pool))
    k.la("không cảnh báo", canh, [])

    print("\n3. Kho rộng rãi thì bỏ hết món gần đây")
    # 10 món main, ngưỡng 3, nên bỏ được tối đa 7.
    giu, canh = thin_out_recent(pool, ["m0", "m1", "m2"])
    k.la("bỏ đúng ba món", ids(giu), {f"m{i}" for i in range(3, 10)})
    k.la("không cảnh báo", canh, [])

    print("\n4. Chạm ngưỡng thì nhả món phục vụ LÂU NHẤT trước")
    # Danh sách tới theo thứ tự mới nhất trước. 10 món, ngưỡng 3, chỉ bỏ
    # được 7 — nên m0..m6 (mới nhất) bị bỏ, m7..m9 (cũ nhất) được dùng lại.
    moi_nhat = [f"m{i}" for i in range(9)]
    giu, canh = thin_out_recent(pool, moi_nhat)
    k.la("còn đúng ngưỡng", len(giu), 3)
    k.la("bảy món mới nhất bị loại", ids(giu) & set(moi_nhat[:7]), set())
    k.la("ba món cũ nhất được nhả lại", ids(giu), {"m7", "m8", "m9"})
    k.la("có cảnh báo", len(canh), 1)
    k.la("cảnh báo nói đúng vai", "role main" in canh[0], True)

    print("\n5. Mỗi vai tính riêng — vai rộng không cứu được vai hẹp")
    # 40 món main thừa thãi, 2 món drink sát ngưỡng 1.
    hon_hop = (
        [mon(f"m{i}", "main") for i in range(40)]
        + [mon(f"d{i}", "drink") for i in range(2)]
    )
    giu, canh = thin_out_recent(hon_hop, ["d0", "d1", "m0"])
    con_drink = {f.id for f in giu if f.dish_role == "drink"}
    k.la("drink giữ lại đúng ngưỡng 1", len(con_drink), 1)
    k.la("món drink cũ nhất được nhả lại", con_drink, {"d1"})
    k.la("main vẫn bị loại bình thường", "m0" in ids(giu), False)
    k.la("cảnh báo chỉ về drink", len(canh), 1)
    k.la("và nói đúng vai", "role drink" in canh[0], True)

    print("\n6. Vai đã dưới ngưỡng thì không bỏ món nào cả")
    # Một món drink duy nhất, ngưỡng 1: không còn chỗ để bỏ.
    hep = [mon("d0", "drink")]
    giu, canh = thin_out_recent(hep, ["d0"])
    k.la("giữ lại món duy nhất", ids(giu), {"d0"})
    k.la("và nói ra điều đó", len(canh), 1)

    print("\n7. Món không nằm trong danh sách gần đây thì không bao giờ bị bỏ")
    giu, _ = thin_out_recent(pool, ["khong-ton-tai"])
    k.la("kho nguyên vẹn", ids(giu), ids(pool))

    print("\n" + "=" * 62)
    if k.hong:
        print(f"{len(k.hong)} PHÉP KIỂM HỎNG trên {k.chay}:")
        for ten in k.hong:
            print(f"  - {ten}")
        print("=" * 62)
        return 1
    print(f"QUY TẮC TRÁNH LẶP ĐÚNG — {k.chay} phép kiểm.")
    print("=" * 62)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
