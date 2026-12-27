# -*- coding: utf-8 -*-
"""Chuẩn hóa chữ "use case" trong tên bảng và tên hình, và căn giữa tên bảng.

Ba việc người dùng yêu cầu:

  1. Tên BẢNG: mọi cách viết "use case" / "Use case" / "Use Case" thành
     một từ, chữ thường — "usecase". Giữ hoa chữ đầu khi cụm đó mở đầu câu.

  2. Tên HÌNH dạng "Sơ đồ hoạt động use case X": bỏ hẳn hai chữ đó, còn
     "Sơ đồ hoạt động X". Mọi tên hình còn lại ("Sơ đồ tuần tự use case
     …", "Sơ đồ Use case của hệ thống") viết liền thành "usecase" như
     tên bảng, để cả tài liệu chỉ có một cách viết.

  3. Tên bảng và tên hình căn giữa, không in đậm, không in nghiêng —
     §2.3 của word-report-rules.md. Heading6 vốn đã căn giữa; Heading7
     đang căn đều hai bên.

Cụm chữ nằm gọn trong MỘT run ở cả 56 caption, nên sửa ngay trong `w:t`
và không chạm tới định dạng hay bookmark của đoạn.

    python tools/baocao/fix_usecase_captions.py          # soát
    python tools/baocao/fix_usecase_captions.py --ghi
"""

from __future__ import annotations

import argparse
import pathlib
import re
import sys

from docx import Document
from docx.enum.text import WD_ALIGN_PARAGRAPH
from docx.oxml.ns import qn

ROOT = pathlib.Path(__file__).resolve().parent.parent.parent
DOC = ROOT / "BAOCAO" / "BAOCAO_DATN_TranLamNghia.docx"

# Thay: nhận cả "use case" và "usecase", nên chạy lại không đổi thêm gì.
CUM = re.compile(r"(?i)\buse\s*case\b")
# Đếm sót: bắt buộc có khoảng trắng, nếu không thì "usecase" vừa sửa xong
# cũng bị đếm là chưa sửa.
CON_SOT = re.compile(r"(?i)\buse\s+case\b")
HOAT_DONG = re.compile(r"(?i)(Sơ đồ hoạt động)\s+use\s*case\s+")


def khoa_word(doc: pathlib.Path) -> pathlib.Path:
    return doc.with_name("~$" + doc.name[2:])


def _thay(p, moi: str) -> None:
    """Đặt lại chữ của đoạn một-run, giữ nguyên thẻ `w:t` đang có."""
    ts = p._p.findall(".//" + qn("w:t"))
    ts[0].text = moi
    for t in ts[1:]:
        t.text = ""


def sua(d: Document) -> tuple[list, list, int]:
    bang, hinh = [], []
    for p in d.paragraphs:
        st = p.style.name.replace(" ", "")
        cu = p.text
        if st == "Heading7" and CUM.search(cu):
            # "Use case" đầu câu giữ hoa chữ U; còn lại viết thường.
            moi = CUM.sub(
                lambda m: "Usecase" if m.group(0)[0].isupper() else "usecase",
                cu,
            )
            if moi != cu:
                _thay(p, moi)
                bang.append((cu.strip(), moi.strip()))
        elif st == "Heading6" and CUM.search(cu):
            # "Sơ đồ hoạt động use case X" bỏ hẳn cụm; những tên hình
            # khác chỉ viết liền lại.
            moi = HOAT_DONG.sub(r"\1 ", cu)
            if moi == cu:
                moi = CUM.sub(
                    lambda m: "Usecase" if m.group(0)[0].isupper()
                    else "usecase",
                    cu,
                )
            if moi != cu:
                _thay(p, moi)
                hinh.append((cu.strip(), moi.strip()))

    # §2.3: tên bảng căn giữa như tên hình, và không đậm không nghiêng.
    st7 = d.styles["Heading 7"]
    st7.paragraph_format.alignment = WD_ALIGN_PARAGRAPH.CENTER
    st7.font.bold = False
    st7.font.italic = False
    rieng = 0
    for p in d.paragraphs:
        if p.style.name.replace(" ", "") not in ("Heading6", "Heading7"):
            continue
        if p.paragraph_format.alignment not in (None, WD_ALIGN_PARAGRAPH.CENTER):
            p.paragraph_format.alignment = WD_ALIGN_PARAGRAPH.CENTER
            rieng += 1
        for r in p.runs:
            if r.font.bold:
                r.font.bold = False
            if r.font.italic:
                r.font.italic = False
    return bang, hinh, rieng


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8")
    bo = argparse.ArgumentParser(description=__doc__)
    bo.add_argument("--ghi", action="store_true", help="ghi vào .docx")
    t = bo.parse_args()

    # Soát thì đọc được dù Word đang mở; chỉ lúc ghi mới phải đóng.
    if t.ghi and khoa_word(DOC).exists():
        sys.exit(f"{DOC.name} đang mở trong Word. Lưu và đóng rồi chạy lại.")

    d = Document(DOC)
    bang, hinh, rieng = sua(d)

    print(f"Chuẩn hóa tên bảng và tên hình trong {DOC.name}")
    print(f"  tên bảng: 'use case' → 'usecase'        : {len(bang)}")
    for a, b in bang[:3]:
        print(f"      {a[:58]}\n        → {b[:58]}")
    print(f"  tên hình: sửa cụm 'use case'            : {len(hinh)}")
    for a, b in hinh[:3]:
        print(f"      {a[:58]}\n        → {b[:58]}")
    print(f"  Heading7 căn giữa, bỏ đậm/nghiêng       : style + {rieng} đoạn")

    con = [p.text.strip() for p in d.paragraphs
           if p.style.name.replace(" ", "") in ("Heading6", "Heading7")
           and CON_SOT.search(p.text)]
    print(f"  còn viết tách 'use case'                : {len(con)}")

    if not t.ghi:
        print("\nChỉ soát. Thêm --ghi để ghi vào .docx.")
        return 0
    d.save(DOC)
    print(f"\nĐã ghi {DOC.name}.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
