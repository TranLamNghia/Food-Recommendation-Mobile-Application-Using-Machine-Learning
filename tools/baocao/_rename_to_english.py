# -*- coding: utf-8 -*-
"""Đổi tên 37 script trong tools/baocao sang tiếng Anh, và sửa mọi nơi gọi.

Thư mục này là chỗ duy nhất trong kho còn đặt tên tệp bằng tiếng Việt.
Lẫn hai ngôn ngữ trong một danh sách tệp khiến người đọc phải đoán, nên
tất cả về một mối.

Tên mới mô tả việc script làm, không dịch máy móc từng chữ:
`ve_anh_uml` không thành `draw_uml_image` mà thành `render_uml_images`,
vì nó vẽ cả bộ chứ không vẽ một ảnh.

Thay tên trong tệp dùng ranh giới từ và đi từ tên DÀI tới tên NGẮN:
không thế thì `erd_vi` sẽ nuốt mất phần đuôi của `build_erd_vi`.

    python tools/baocao/_rename_to_english.py          # soát
    python tools/baocao/_rename_to_english.py --ghi
"""

from __future__ import annotations

import argparse
import pathlib
import re
import subprocess
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent.parent
BAOCAO = ROOT / "tools" / "baocao"

MAP = {
    "build_chuong2": "build_chapter2",
    "build_chuong3": "build_chapter3",
    "build_ketluan": "build_conclusion",
    "build_noidung": "build_body",
    "chuong2_data": "chapter2_data",
    "chuong3_data": "chapter3_data",
    "ketluan_data": "conclusion_data",
    "noidung_data": "body_data",
    "doi_ten_erd_vi": "rename_erd_vi",
    "fix_bia": "fix_cover",
    "hoat_dong_data": "activity_data",
    "tuan_tu_data": "sequence_data",
    "tuan_tu_lib": "sequence_lib",
    "nhung_anh_chuong2": "embed_chapter2_images",
    "sua_muc_tuan_tu": "fix_sequence_section",
    "sua_ten_usecase": "fix_usecase_captions",
    "sua_theo_quy_tac": "apply_report_rules",
    "tao_erd_zh": "make_erd_zh",
    "them_flowchart": "add_flowcharts",
    "them_muc_kich_ban": "add_scenario_headings",
    "them_so_do_uml": "add_uml_diagrams",
    "ve_anh_uml": "render_uml_images",
    "ve_erd": "render_erd",
    "ve_flowchart": "render_flowchart",
    "ve_usecase": "render_usecase",
    "xuat_sql_tu_erd": "export_sql_from_erd",
}

# Quét cả kho, trừ những chỗ không phải mã nguồn.
DUOI = (".py", ".md", ".yml", ".yaml", ".json", ".txt")
BO_QUA = {".git", "BAOCAO", "node_modules", "bin", "obj", "build",
          ".dart_tool", "__pycache__", "_image_audit"}


def cac_tep():
    for p in ROOT.rglob("*"):
        if p.is_dir() or p.suffix not in DUOI:
            continue
        if any(x in BO_QUA for x in p.relative_to(ROOT).parts):
            continue
        # Chính script này mang bảng tên cũ trong mã; thay trong đó sẽ
        # biến bảng thành {mới: mới} và phá luôn phép đổi.
        if p.name == pathlib.Path(__file__).name:
            continue
        yield p


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8")
    bo = argparse.ArgumentParser(description=__doc__)
    bo.add_argument("--ghi", action="store_true")
    t = bo.parse_args()

    con = sorted(p.stem for p in BAOCAO.glob("*.py"))
    giu = [n for n in con if n not in MAP and not n.startswith("_")]
    print(f"Đổi tên {len(MAP)} script · giữ nguyên {len(giu)} (vốn đã tiếng Anh)")
    print("  giữ:", ", ".join(giu))
    print()
    for cu, moi in sorted(MAP.items()):
        co = (BAOCAO / f"{cu}.py").exists()
        print(f"  {'✓' if co else '✗ KHÔNG THẤY'} {cu}.py → {moi}.py")
    thieu = [c for c in MAP if not (BAOCAO / f"{c}.py").exists()]
    if thieu:
        print(f"\nKhông thấy: {thieu}", file=sys.stderr)
        return 1

    # Dài trước, ngắn sau.
    thu_tu = sorted(MAP, key=len, reverse=True)
    dong_sua = {}
    for p in cac_tep():
        s = goc = p.read_text(encoding="utf-8")
        for cu in thu_tu:
            s = re.sub(rf"\b{re.escape(cu)}\b", MAP[cu], s)
        if s != goc:
            dong_sua[p] = s
    print(f"\nTệp có tham chiếu cần sửa: {len(dong_sua)}")
    for p in sorted(dong_sua)[:12]:
        print(f"  {p.relative_to(ROOT)}")
    if len(dong_sua) > 12:
        print(f"  … và {len(dong_sua)-12} tệp nữa")

    if not t.ghi:
        print("\nChỉ soát. Thêm --ghi để đổi thật.")
        return 0

    for cu, moi in MAP.items():
        a, b = BAOCAO / f"{cu}.py", BAOCAO / f"{moi}.py"
        r = subprocess.run(["git", "mv", str(a), str(b)],
                           cwd=ROOT, capture_output=True, text=True)
        if r.returncode:  # tệp chưa được git theo dõi
            a.rename(b)
    for p, s in dong_sua.items():
        # Tệp vừa đổi tên thì ghi vào tên mới.
        if p.parent == BAOCAO and p.stem in MAP:
            p = BAOCAO / f"{MAP[p.stem]}.py"
        p.write_text(s, encoding="utf-8")
    print(f"\nĐã đổi {len(MAP)} tên tệp và sửa {len(dong_sua)} tệp tham chiếu.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
