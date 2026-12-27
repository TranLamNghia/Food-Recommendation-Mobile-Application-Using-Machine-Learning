# -*- coding: utf-8 -*-
"""Cho mỗi usecase trong mục "Kịch bản và sơ đồ hoạt động" một mục con.

Hiện mười tám usecase nằm nối đuôi nhau không có gì ngăn cách:

    Heading7  Kịch bản usecase Đăng ký      ← tên bảng
    [BẢNG]
    Hnhnh     [ảnh]
    Heading6  Sơ đồ hoạt động Đăng ký       ← tên hình
    Heading7  Kịch bản usecase Đăng nhập    ← tên bảng của usecase SAU
    ...

Tên hình của usecase này và tên bảng của usecase sau dính liền nhau, hai
dòng cùng cỡ chữ cùng căn giữa, nên đọc lướt không thấy đâu là ranh giới.

Thêm một `Heading4` mang tên usecase trước mỗi cụm thì Word tự đánh số
2.2.3.1, 2.2.3.2 … (numId 14, ilvl 3, lvlText "%1.%2.%3.%4.") và mục lục
tự có thêm bốn cấp. Tên lấy từ chính chú thích, bỏ phần dẫn.

Cùng cách đó áp cho mục "Sơ đồ tuần tự": mười tám hình nối đuôi nhau,
chỉ khác là ở đó không có bảng nên mốc chèn là đoạn chứa hình.

`Heading4` chưa dùng ở đâu trong tài liệu nên script đặt luôn cho nó đậm
— cùng cỡ 13 như mọi tiểu mục, chỉ đậm để mắt bắt được ranh giới.

LƯU Ý: `build_chapter2.py` sinh ra vùng này. Chạy lại script đó sẽ xóa
các mục con vừa thêm, cũng như xóa việc chuyển tên bảng lên trên bảng.
Hai thay đổi đó hiện nằm ngoài trình sinh.

    python tools/baocao/add_scenario_headings.py          # soát
    python tools/baocao/add_scenario_headings.py --ghi
"""

from __future__ import annotations

import argparse
import copy
import pathlib
import re
import shutil
import sys

from docx import Document
from docx.oxml.ns import qn

ROOT = pathlib.Path(__file__).resolve().parent.parent.parent
DOC = ROOT / "BAOCAO" / "BAOCAO_DATN_TranLamNghia.docx"
SAO_LUU = (ROOT / "BAOCAO" / "bak"
           / "BAOCAO_DATN_TranLamNghia.docx.bak_truoc_muc_kich_ban")

# (tên mục, biểu thức lấy tên usecase từ chú thích, mốc chèn)
#
#   "truoc_ten_bang" — mục có bảng: chèn trước tên bảng (Heading7), tức
#                      trước cả cụm bảng + ảnh.
#   "truoc_anh"      — mục chỉ có ảnh: chèn trước đoạn Hnhnh đứng ngay
#                      trên chú thích.
MUC_XU_LY = [
    ("Kịch bản và sơ đồ hoạt động",
     re.compile(r"^Kịch bản usecase\s+(.+)$", re.S), "truoc_ten_bang"),
    ("Sơ đồ tuần tự",
     re.compile(r"^Sơ đồ tuần tự usecase\s+(.+)$", re.S), "truoc_anh"),
]


def khoa_word(doc: pathlib.Path) -> pathlib.Path:
    return doc.with_name("~$" + doc.name[2:])


def _chu(e) -> str:
    return "".join(x.text or "" for x in e.findall(".//" + qn("w:t"))).strip()


def _style(e) -> str:
    st = e.find(qn("w:pPr") + "/" + qn("w:pStyle"))
    return st.get(qn("w:val")) if st is not None else "Normal"


def _mau_heading4(p_mau, ten: str):
    """Một đoạn Heading4 mới, nhân từ đoạn sẵn có để thừa rPr của tài liệu."""
    moi = copy.deepcopy(p_mau)
    # Bản sao không được mang theo paraId hay bookmark của bản gốc.
    for thuoc in (qn("w14:paraId"), qn("w14:textId")):
        if thuoc in moi.attrib:
            del moi.attrib[thuoc]
    for the in moi.findall(qn("w:bookmarkStart")) + moi.findall(qn("w:bookmarkEnd")):
        moi.remove(the)
    for r in moi.findall(qn("w:r"))[1:]:
        moi.remove(r)
    ppr = moi.find(qn("w:pPr"))
    st = ppr.find(qn("w:pStyle"))
    st.set(qn("w:val"), "Heading4")
    # keepNext: tiêu đề phải đi cùng tên bảng ngay dưới nó.
    if ppr.find(qn("w:keepNext")) is None:
        st.addnext(ppr.makeelement(qn("w:keepNext"), {}))
    r = moi.find(qn("w:r"))
    for t in r.findall(qn("w:t")):
        r.remove(t)
    t = r.makeelement(qn("w:t"), {})
    t.text = ten
    t.set(qn("xml:space"), "preserve")
    r.append(t)
    return moi


def _co_heading4(con, bat_dau: int, ket: int) -> int:
    return sum(1 for e in con[bat_dau:ket]
               if e.tag == qn("w:p") and _style(e) == "Heading4")


def them_mot_muc(d: Document, ten_muc: str, got, moc: str) -> tuple[list, int]:
    body = d.element.body
    con = list(body.iterchildren())
    try:
        bat_dau = next(i for i, e in enumerate(con)
                       if e.tag == qn("w:p") and _chu(e) == ten_muc
                       and _style(e).startswith("Heading"))
    except StopIteration:
        sys.exit(f"Không thấy mục {ten_muc!r} — biểu mẫu đã đổi?")
    ket = next((i for i, e in enumerate(con[bat_dau + 1:], bat_dau + 1)
                if e.tag == qn("w:p")
                and _style(e) in ("Heading2", "Heading3")), len(con))
    da_co = _co_heading4(con, bat_dau, ket)
    # Dừng TRƯỚC khi chèn. Kiểm sau khi chèn thì phép "bỏ qua" vô nghĩa:
    # các đoạn đã nằm trong cây rồi, và `continue` không gỡ chúng ra.
    if da_co:
        return [], da_co

    them_vao = []
    if moc == "truoc_ten_bang":
        for e in con[bat_dau:ket]:
            if e.tag != qn("w:p") or _style(e) != "Heading7":
                continue
            m = got.match(_chu(e))
            if m:
                e.addprevious(_mau_heading4(e, m.group(1).strip()))
                them_vao.append(m.group(1).strip())
    else:
        # Chú thích đứng DƯỚI hình, nên mốc là đoạn Hnhnh ngay trên nó.
        # Đoạn đó có thể mang <w:sectPr> khép một section trang ngang;
        # chèn vào trước nó thì tiêu đề nằm cùng section với hình, đúng
        # chỗ nó phải ở.
        for i, e in enumerate(con[bat_dau:ket], bat_dau):
            if e.tag != qn("w:p") or _style(e) != "Heading6":
                continue
            m = got.match(_chu(e))
            if not m:
                continue
            anh = next((con[j] for j in range(i - 1, bat_dau, -1)
                        if con[j].tag == qn("w:p")
                        and _style(con[j]) == "Hnhnh"), None)
            if anh is None:
                continue
            anh.addprevious(_mau_heading4(e, m.group(1).strip()))
            them_vao.append(m.group(1).strip())
    return them_vao, da_co


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8")
    bo = argparse.ArgumentParser(description=__doc__)
    bo.add_argument("--ghi", action="store_true", help="ghi vào .docx")
    t = bo.parse_args()

    if t.ghi and khoa_word(DOC).exists():
        sys.exit(f"{DOC.name} đang mở trong Word. Lưu và đóng rồi chạy lại.")

    d = Document(DOC)
    d.styles["Heading 4"].font.bold = True

    tong = 0
    bo_qua = []
    for ten_muc, got, moc in MUC_XU_LY:
        ds, da_co = them_mot_muc(d, ten_muc, got, moc)
        print(f"Mục “{ten_muc}”")
        if da_co:
            print(f"  đã có {da_co} mục con — bỏ qua, không thêm nữa")
            bo_qua.append(ten_muc)
            for e in ds:
                pass
            continue
        print(f"  mục con sẽ thêm: {len(ds)}")
        for x in ds[:3]:
            print(f"      {x[:62]}")
        if len(ds) > 3:
            print(f"      … và {len(ds)-3} mục nữa")
        tong += len(ds)

    print(f"\nTổng mục con thêm mới: {tong} · Heading4 đặt đậm")
    if bo_qua and not tong:
        print("Không có gì để thêm.", file=sys.stderr)
        return 0
    if not t.ghi:
        print("\nChỉ soát. Thêm --ghi để ghi vào .docx.")
        return 0

    if not SAO_LUU.exists():
        SAO_LUU.parent.mkdir(exist_ok=True)
        shutil.copy2(DOC, SAO_LUU)
        print(f"\nĐã sao lưu → bak/{SAO_LUU.name}")
    d.save(DOC)
    print(f"Đã ghi {DOC.name}. Mở Word và cập nhật trường để mục lục có "
          "bốn cấp.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
