# -*- coding: utf-8 -*-
"""Sửa báo cáo cho khớp `word-report-rules.md`.

Ba việc, đều là những chỗ tài liệu đang lệch khỏi quy tắc đã viết ra:

    §2.3  Tên bảng đặt TRÊN bảng — hiện 42/42 đang nằm dưới.
          Chuyển mỗi đoạn Heading7 lên ngay trước bảng của nó, và bật
          keepNext để chú thích không bị bỏ lại cuối trang khi bảng sang
          trang sau.

    §2.1  Chữ thường có thụt lề thì thụt 0,95 cm (540 twip) — style
          Normal đang để 0,87 cm (493 twip).

    §2.1  Xóa chữ hướng dẫn của mẫu còn sót: hai ghi chú `{Trang trắng
          này dùng để dán …}`. Trang vẫn để trống như mẫu muốn, chỉ bỏ
          dòng hướng dẫn.

Quy trình theo §1.1: script này KHÔNG tự sao lưu và KHÔNG chạy khi file
đang mở trong Word. Nó kiểm hai điều đó rồi mới sửa, và mặc định chỉ soát.

    python tools/baocao/apply_report_rules.py          # soát
    python tools/baocao/apply_report_rules.py --ghi
"""

from __future__ import annotations

import argparse
import pathlib
import re
import sys

from docx import Document
from docx.oxml.ns import qn
from docx.shared import Twips

ROOT = pathlib.Path(__file__).resolve().parent.parent.parent
DOC = ROOT / "BAOCAO" / "BAOCAO_DATN_TranLamNghia.docx"

THUT_TWIP = 540  # 0,95 cm — §2.1
GHI_CHU_MAU = re.compile(r"^\{.*\}$", re.S)


def khoa_word(doc: pathlib.Path) -> pathlib.Path:
    """Tệp khóa Word của riêng tệp này: `~$` + tên bỏ hai ký tự đầu."""
    return doc.with_name("~$" + doc.name[2:])


def ten_bang_len_tren(d: Document) -> list[str]:
    """Chuyển mỗi Heading7 đứng ngay sau một bảng lên trước bảng đó."""
    doi = []
    body = d.element.body
    for p in list(body.iterchildren(qn("w:p"))):
        st = p.find(qn("w:pPr") + "/" + qn("w:pStyle"))
        if st is None or st.get(qn("w:val")) != "Heading7":
            continue
        truoc = p.getprevious()
        while truoc is not None and truoc.tag not in (qn("w:p"), qn("w:tbl")):
            truoc = truoc.getprevious()
        if truoc is None or truoc.tag != qn("w:tbl"):
            continue
        chu = "".join(t.text or "" for t in p.findall(".//" + qn("w:t")))
        truoc.addprevious(p)
        doi.append(chu[:60])
    return doi


def bat_keepnext(d: Document, style: str) -> int:
    """`keepNext` cho mọi đoạn của một style — §2.3, §3."""
    n = 0
    for p in d.element.body.iterchildren(qn("w:p")):
        ppr = p.find(qn("w:pPr"))
        if ppr is None:
            continue
        st = ppr.find(qn("w:pStyle"))
        if st is None or st.get(qn("w:val")) != style:
            continue
        if ppr.find(qn("w:keepNext")) is not None:
            continue
        kn = ppr.makeelement(qn("w:keepNext"), {})
        # Thứ tự trong pPr theo lược đồ: pStyle rồi mới keepNext (§3).
        st.addnext(kn)
        n += 1
    return n


def sua_thut_le(d: Document) -> tuple[float | None, float]:
    """Thụt đầu dòng của style Normal về 540 twip."""
    pf = d.styles["Normal"].paragraph_format
    cu = pf.first_line_indent
    cu_cm = round(cu.cm, 3) if cu is not None else None
    pf.first_line_indent = Twips(THUT_TWIP)
    return cu_cm, round(Twips(THUT_TWIP).cm, 3)


def xoa_ghi_chu_mau(d: Document) -> list[str]:
    """Xóa đoạn chỉ chứa một ghi chú `{…}` của biểu mẫu."""
    xoa = []
    for p in list(d.paragraphs):
        t = p.text.strip()
        if t and GHI_CHU_MAU.match(t):
            xoa.append(t[:60])
            p._p.getparent().remove(p._p)
    return xoa


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8")
    bo = argparse.ArgumentParser(description=__doc__)
    bo.add_argument("--ghi", action="store_true", help="ghi vào .docx")
    t = bo.parse_args()

    if not DOC.exists():
        sys.exit(f"Không thấy {DOC}")
    khoa = khoa_word(DOC)
    if khoa.exists():
        sys.exit(
            f"{DOC.name} đang mở trong Word ({khoa.name}).\n"
            "Lưu và đóng file rồi chạy lại."
        )

    d = Document(DOC)
    bang = ten_bang_len_tren(d)
    keep = bat_keepnext(d, "Heading7")
    cu, moi = sua_thut_le(d)
    ghi_chu = xoa_ghi_chu_mau(d)

    print(f"Sửa {DOC.name} theo word-report-rules.md")
    print(f"  §2.3 tên bảng chuyển lên trên bảng : {len(bang)}")
    print(f"  §2.3 keepNext cho tên bảng         : {keep}")
    print(f"  §2.1 thụt đầu dòng Normal          : {cu} cm → {moi} cm")
    print(f"  §2.1 ghi chú biểu mẫu đã xóa       : {len(ghi_chu)}")
    for x in ghi_chu:
        print(f"        {x}")

    if not t.ghi:
        print("\nChỉ soát. Thêm --ghi để ghi vào .docx.")
        return 0

    d.save(DOC)
    print(f"\nĐã ghi {DOC.name}.")
    print("Mở trong Word để Mục lục và Danh mục bảng cập nhật lại số trang.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
