# -*- coding: utf-8 -*-
"""Bỏ tập giá trị ENUM khỏi hai sơ đồ ERD và thu hẹp hộp, GIỮ NGUYÊN bố cục.

    ENUM('disease', 'allergy', 'intolerance', 'diet')  ->  ENUM

VÌ SAO BỎ
---------
Một cột ENUM in kèm cả tập giá trị kéo hộp rộng ra rất nhanh, mà bề rộng hộp
là thứ quyết định sơ đồ có đọc được trên một trang A4 hay không.
`condition_rules` rộng 1277 px chỉ vì một cột như vậy, trong khi chính nó
chỉ cần 315 px để chứa hết tên cột. Sơ đồ nói HÌNH DẠNG dữ liệu — bảng nào,
cột nào, nối với ai. Tập giá trị hợp lệ là MIỀN GIÁ TRỊ, thuộc về
`db/schema.sql` và phần thuyết minh, nơi còn ghi được ý nghĩa từng giá trị
chứ không chỉ liệt kê. Hai chỗ đó vẫn đầy đủ; chỉ sơ đồ là bỏ.

VÌ SAO SỬA TẠI CHỖ CHỨ KHÔNG CHẠY `build_erd.py`
------------------------------------------------
`build_erd.py` xếp lại toàn bộ sơ đồ, nên xóa bố cục người dùng đã kéo tay
trong StarUML — cùng lý do `add_erd_tables.py` tồn tại. Và đo thật thì xếp
lại KHÔNG lợi gì: bố cục tay rộng 3600 px, bản xếp lại 3922 px, tức chữ in
ra còn nhỏ hơn 8%. Ép hằng số `PHAT_RONG` xuống 5 cũng chỉ hẹp được 2%
nhưng số chỗ đường cắt nhau nhảy từ 46 lên 86. Bố cục tay đang tốt hơn cái
máy xếp ra, nên giữ.

ĐƯỜNG NỐI
---------
Hộp hẹp lại thì mép phải chạy sang trái, kéo theo hai nhóm đầu nối:

    * đầu bám MÉP PHẢI — dời x về mép phải mới. Cả 17 đầu loại này đều có
      đoạn kề nằm ngang, nên chỉ co ngắn đoạn đó, không vỡ góc vuông.
    * đầu bám MÉP TRÊN / DƯỚI mà x rơi ra ngoài hộp mới — kéo vào trong,
      kèm theo điểm liền kề để đoạn dọc vẫn thẳng đứng.

Bề cao hộp không đổi (số cột không đổi) nên mép trên, mép dưới, mép trái
đứng yên — đầu nối bám ba mép đó không phải đụng tới.

Chạy:
    python tools/baocao/shrink_erd_enums.py --dry-run
    python tools/baocao/shrink_erd_enums.py
"""

from __future__ import annotations

import argparse
import json
import re
import shutil
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
MDJ = ROOT / "BAOCAO" / "Diagram.mdj"

#: Giống hệt `build_erd.py` — hai bộ số phải khớp, nếu không hộp do hai
#: script sinh ra sẽ rộng khác nhau cho cùng một nội dung.
DEM_CHU = 70
RONG_TOI_THIEU = 120
FONT_FILE = r"C:\Windows\Fonts\arial.ttf"
FONT_BOLD = r"C:\Windows\Fonts\arialbd.ttf"
FONT_SIZE = 13

#: Đầu nối coi là "bám mép" khi cách mép dưới ngần này pixel.
TOL = 2.0
#: Đầu nối bám mép trên/dưới được kéo vào cách mép phải mới ngần này.
LE_TRONG = 12


class Thuoc:
    """Đo bề rộng chữ bằng chính phông StarUML dùng (Arial 13)."""

    def __init__(self) -> None:
        from PIL import Image, ImageDraw, ImageFont

        self.thuong = ImageFont.truetype(FONT_FILE, FONT_SIZE)
        self.dam = ImageFont.truetype(FONT_BOLD, FONT_SIZE)
        self.ve = ImageDraw.Draw(Image.new("RGB", (8, 8)))

    def rong(self, text: str, dam: bool = False) -> float:
        return self.ve.textlength(text, font=self.dam if dam else self.thuong)


def bo_gia_tri(raw: str) -> str:
    """`ENUM('a', 'b')` -> `ENUM`. Mọi kiểu khác giữ nguyên từng ký tự."""
    m = re.match(r"(\w+)(?:\((.*)\))?(.*)$", raw or "", re.S)
    if not m:
        return raw
    tu_khoa, tham_so, duoi = m.group(1), m.group(2), (m.group(3) or "").strip()
    if tu_khoa.upper() not in ("ENUM", "SET"):
        return raw
    return (tu_khoa + (f" {duoi}" if duoi else "")).strip()


def be_ngang(thuoc: Thuoc, ent: dict) -> float:
    """Bề rộng tối thiểu để chứa hết chữ trong hộp, theo công thức build_erd."""
    r = thuoc.rong(ent["name"], dam=True)
    for c in ent.get("columns", []):
        r = max(r, thuoc.rong(f"{c['name']}: {c['type']}"))
    return max(RONG_TOI_THIEU, int(r + DEM_CHU))


def doc_diem(s: str) -> list[list[float]]:
    return [[float(v) for v in p.split(":")] for p in s.split(";")]


def ghi_diem(pts: list[list[float]]) -> str:
    def so(v: float) -> str:
        return str(int(v)) if float(v).is_integer() else str(v)
    return ";".join(f"{so(x)}:{so(y)}" for x, y in pts)


def sua_mot_nhanh(erd: dict, thuoc: Thuoc, ghi_chu: list[str]) -> dict:
    ten = erd["name"].strip()
    dia = next(x for x in erd["ownedElements"] if x["_type"].endswith("Diagram"))
    ents = {e["_id"]: e for e in erd["ownedElements"] if e["_type"] == "ERDEntity"}

    # ── 1. Bề rộng CŨ phải đo TRƯỚC khi đổi kiểu cột ──
    views = [v for v in dia["ownedViews"] if v["_type"] == "ERDEntityView"]
    rong_cu = {v["_id"]: be_ngang(thuoc, ents[v["model"]["$ref"]]) for v in views}

    # ── 2. Bỏ tập giá trị ──
    doi_kieu = 0
    for e in ents.values():
        for c in e.get("columns", []):
            moi = bo_gia_tri(c.get("type", ""))
            if moi != c.get("type"):
                c["type"] = moi
                doi_kieu += 1

    # ── 3a. Bề rộng hộp KHÔNG được hẹp quá mức đầu nối đòi ──
    #
    # Một đầu nối bám mép TRÊN hay DƯỚI đứng ở một hoành độ cố định trong
    # lòng hộp. Thu hộp hẹp hơn hoành độ đó thì đầu nối lọt ra ngoài, và
    # kéo nó vào sẽ bẻ gãy góc vuông của đoạn nối — đã thử, ba đường hai
    # điểm biến thành đường chéo. Nên thay vì sửa đường, giữ hộp đủ rộng:
    # rẻ hơn nhiều, và vài hộp rộng hơn mức tối thiểu vẫn hẹp hơn hẳn bản
    # có tập ENUM (`condition_rules` 1277 -> 540 thay vì -> 355).
    doi_hoi: dict[str, float] = {}
    for v in dia["ownedViews"]:
        if v["_type"] != "ERDRelationshipView":
            continue
        pts = doc_diem(v["points"])
        for idx, ref in ((0, v["tail"]["$ref"]), (len(pts) - 1, v["head"]["$ref"])):
            ev = next((w for w in views if w["_id"] == ref), None)
            if ev is None:
                continue
            x, y = pts[idx]
            tren_duoi = (abs(y - ev["top"]) < TOL
                         or abs(y - (ev["top"] + ev["height"])) < TOL)
            if tren_duoi and abs(x - (ev["left"] + ev["width"])) >= TOL:
                doi_hoi[ref] = max(doi_hoi.get(ref, 0.0),
                                   x - ev["left"] + LE_TRONG)

    # ── 3b. Thu hẹp hộp, giữ nguyên left/top và giữ nguyên phần dôi mà
    #        StarUML (hoặc người dùng) đã nới thêm so với chữ ──
    hop: dict[str, dict] = {}
    for v in views:
        ent = ents[v["model"]["$ref"]]
        doi = max(0.0, v["width"] - rong_cu[v["_id"]])     # phần dôi, giữ lại
        moi = max(be_ngang(thuoc, ent) + doi, doi_hoi.get(v["_id"], 0.0))
        moi = min(moi, v["width"])                 # chỉ thu, không bao giờ nới
        hop[v["_id"]] = {
            "ten": ent["name"], "left": v["left"], "top": v["top"],
            "cao": v["height"], "cu": v["width"], "moi": moi,
        }
        v["width"] = moi
        for s in v.get("subViews", []):
            if s["_type"] == "LabelView":
                s["width"] = moi
            elif s["_type"] == "ERDColumnCompartmentView":
                s["width"] = moi
                for cv in s.get("subViews", []):
                    cv["width"] = moi - 10

    # ── 4. Đầu nối ──
    doi_phai = doi_tren_duoi = 0
    for v in dia["ownedViews"]:
        if v["_type"] != "ERDRelationshipView":
            continue
        cu = doc_diem(v["points"])
        n = len(cu)
        if n < 2:
            continue
        # Đọc trên bản CŨ, ghi sang bản MỚI. Trên một đường chỉ có hai điểm
        # thì `pts[1]` vừa là điểm kề của đầu này vừa LÀ đầu kia, nên sửa
        # tại chỗ sẽ kéo luôn đầu bên kia ra khỏi hộp của nó. Cùng lý do
        # với đường ba điểm, nơi cả hai đầu chung một điểm giữa.
        moi = [list(p) for p in cu]
        for idx, ref in ((0, v["tail"]["$ref"]), (n - 1, v["head"]["$ref"])):
            b = hop.get(ref)
            if not b:
                continue
            ke_i = 1 if idx == 0 else n - 2
            trong_long = 0 < ke_i < n - 1      # điểm kề có phải điểm GIỮA
            x, y = cu[idx]
            phai_cu, phai_moi = b["left"] + b["cu"], b["left"] + b["moi"]

            if abs(x - phai_cu) < TOL:
                # Bám mép phải: dời vào mép phải mới.
                moi[idx][0] = phai_moi
                if trong_long and abs(cu[ke_i][0] - x) < TOL:
                    moi[ke_i][0] = phai_moi    # đoạn kề dựng đứng, kéo theo
                doi_phai += 1
            elif (abs(y - b["top"]) < TOL or abs(y - (b["top"] + b["cao"])) < TOL) \
                    and x > b["left"] + b["moi"]:
                # Không được xảy ra: bước 3a đã giữ hộp đủ rộng cho đầu nối
                # này. Nếu vẫn tới đây thì phép tính bề rộng sai ở đâu đó,
                # và im lặng kéo đầu nối vào sẽ bẻ gãy góc vuông.
                sys.exit(f"DỪNG — đầu nối x={x:.0f} lọt ra ngoài hộp "
                         f"{b['ten']} (mép phải mới {b['left'] + b['moi']:.0f})")
        v["points"] = ghi_diem(moi)

    x1 = max(b["left"] + b["moi"] for b in hop.values())
    ghi_chu.append(
        f"  {ten:8} {len(ents)} thực thể · {sum(len(e.get('columns', [])) for e in ents.values())} cột · "
        f"{doi_kieu} kiểu ENUM/SET rút gọn · "
        f"tổng bề ngang hộp {sum(b['cu'] for b in hop.values()):.0f} -> {sum(b['moi'] for b in hop.values()):.0f} px · "
        f"đầu nối chỉnh {doi_phai} mép phải · "
        f"mép phải xa nhất {max(b['left'] + b['cu'] for b in hop.values()):.0f} -> {x1:.0f}"
    )
    return {"ents": len(ents), "kieu": doi_kieu}


def _in_utf8() -> None:
    """Bắt stdout nhận tiếng Việt trên Windows (mặc định cp1252).

    Bản sao của `tools/_env.use_utf8`, để ở đây vì `tools/baocao/` không
    chắc có `tools/` trên `sys.path` — y như `build_erd.py` làm.
    """
    for luong in (sys.stdout, sys.stderr):
        try:
            luong.reconfigure(encoding="utf-8")  # type: ignore[union-attr]
        except Exception:  # pragma: no cover
            pass


def main() -> int:
    _in_utf8()
    ap = argparse.ArgumentParser()
    ap.add_argument("--dry-run", action="store_true",
                    help="in những gì sẽ đổi, không ghi tệp")
    args = ap.parse_args()

    if not MDJ.exists():
        sys.exit(f"Không thấy {MDJ}")
    goc = json.loads(MDJ.read_text(encoding="utf-8"))

    nhanh = [e for e in goc["ownedElements"] if e["_type"] == "ERDDataModel"]
    if len(nhanh) != 2:
        sys.exit(f"Cần đúng 2 nhánh ERD, thấy {len(nhanh)}")
    khac = [e.get("name") for e in goc["ownedElements"]
            if e["_type"] != "ERDDataModel"]
    print(f"Nhánh KHÔNG đụng tới: {', '.join(khac)}")

    thuoc, ghi_chu = Thuoc(), []
    for e in nhanh:
        kq = sua_mot_nhanh(e, thuoc, ghi_chu)
        if kq["ents"] != 25:
            sys.exit(f"DỪNG — {e['name']} có {kq['ents']} thực thể, cần 25")
    print("\n".join(ghi_chu))

    if args.dry_run:
        print("\n--dry-run: không ghi gì.")
        return 0

    sao = MDJ.with_suffix(".mdj.bak_enum")
    shutil.copy2(MDJ, sao)
    MDJ.write_text(json.dumps(goc, ensure_ascii=False, indent="\t"),
                   encoding="utf-8")
    print(f"\nĐã ghi {MDJ.relative_to(ROOT)} (sao lưu: {sao.name})")
    return 0


if __name__ == "__main__":
    sys.exit(main())
