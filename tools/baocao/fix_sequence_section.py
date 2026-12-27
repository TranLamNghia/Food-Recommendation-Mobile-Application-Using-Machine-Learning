# -*- coding: utf-8 -*-
"""Chữa mục "Sơ đồ tuần tự" và đưa toàn mục về khổ A4 dọc.

Ba việc:

  1. Hai đoạn Heading4 bị lẫn ảnh. Khi chèn tiêu đề mục con, bản sao đoạn
     mẫu mang theo cả phần chạy chứa hình ở hai chỗ, còn đoạn `Hnhnh` thì
     trống lại. Script trả hình về đúng đoạn của nó.

  2. Caption "Sơ đồ tuần tự usecase Đăng ký" mất theo. Dựng lại, đặt ngay
     DƯỚI hình như mọi tên hình khác, với style Heading6 để Word đánh số
     tiếp cho đúng thứ tự.

  3. Toàn bộ section trong mục chuyển về A4 dọc. Năm section đang nằm
     ngang cho vừa sơ đồ rộng; tác giả sẽ tự thu hình lại, nên hướng giấy
     phải thống nhất trước.

Đổi hướng giấy là đổi `w:pgSz`: bỏ thuộc tính `w:orient` và hoán lại
chiều rộng với chiều cao. Lề cũng phải hoán theo, nếu không trang dọc sẽ
thừa lề hai bên và hụt lề trên dưới.

    python tools/baocao/fix_sequence_section.py          # soát
    python tools/baocao/fix_sequence_section.py --ghi
"""

from __future__ import annotations

import argparse
import copy
import pathlib
import shutil
import sys

from docx import Document
from docx.oxml.ns import qn

ROOT = pathlib.Path(__file__).resolve().parent.parent.parent
DOC = ROOT / "BAOCAO" / "BAOCAO_DATN_TranLamNghia.docx"
SAO_LUU = (ROOT / "BAOCAO" / "bak"
           / "BAOCAO_DATN_TranLamNghia.docx.bak_truoc_sua_tuan_tu")

MUC = "Sơ đồ tuần tự"
DAN = "Sơ đồ tuần tự usecase "


def khoa_word(doc: pathlib.Path) -> pathlib.Path:
    return doc.with_name("~$" + doc.name[2:])


def _chu(e) -> str:
    return "".join(x.text or "" for x in e.findall(".//" + qn("w:t"))).strip()


def _style(e) -> str:
    st = e.find(qn("w:pPr") + "/" + qn("w:pStyle"))
    return st.get(qn("w:val")) if st is not None else "Normal"


def _vung(con) -> tuple[int, int]:
    dau = next(i for i, e in enumerate(con)
               if e.tag == qn("w:p") and _chu(e) == MUC
               and _style(e).startswith("Heading"))
    ket = next(i for i, e in enumerate(con[dau + 1:], dau + 1)
               if e.tag == qn("w:p") and _style(e) in ("Heading2", "Heading3"))
    return dau, ket


def _caption(mau, ten: str):
    """Đoạn Heading6 mới, nhân khung từ một caption sẵn có của chính mục."""
    moi = copy.deepcopy(mau)
    for thuoc in (qn("w14:paraId"), qn("w14:textId")):
        moi.attrib.pop(thuoc, None)
    for the in (moi.findall(qn("w:bookmarkStart"))
                + moi.findall(qn("w:bookmarkEnd"))):
        moi.remove(the)
    # Giữ đúng một phần chạy, và chỉ chữ trong đó.
    runs = moi.findall(qn("w:r"))
    for r in runs[1:]:
        moi.remove(r)
    r = runs[0]
    for con in list(r):
        if con.tag != qn("w:rPr"):
            r.remove(con)
    t = r.makeelement(qn("w:t"), {})
    t.text = DAN + ten
    t.set(qn("xml:space"), "preserve")
    r.append(t)
    # sectPr của đoạn mẫu không được mang sang.
    ppr = moi.find(qn("w:pPr"))
    if ppr is not None:
        sp = ppr.find(qn("w:sectPr"))
        if sp is not None:
            ppr.remove(sp)
    return moi


def tra_hinh_ve(con, dau: int, ket: int) -> list[str]:
    """Chuyển phần chạy chứa hình từ Heading4 sang đoạn Hnhnh ngay dưới."""
    da_sua = []
    for i in range(dau, ket):
        e = con[i]
        if e.tag != qn("w:p") or _style(e) != "Heading4":
            continue
        ve = [r for r in e.findall(qn("w:r"))
              if r.findall(".//" + qn("w:drawing"))]
        if not ve:
            continue
        sau = next((con[j] for j in range(i + 1, ket)
                    if con[j].tag == qn("w:p")
                    and _style(con[j]) == "Hnhnh"), None)
        if sau is None:
            continue
        for r in ve:
            e.remove(r)
            sau.append(r)
        da_sua.append(_chu(e))
    return da_sua


def dung_lai_caption(con, dau: int, ket: int) -> list[str]:
    """Mỗi Heading4 phải có một caption mang đúng tên nó, đặt dưới hình."""
    mau = next(con[j] for j in range(dau, ket)
               if con[j].tag == qn("w:p") and _style(con[j]) == "Heading6")
    them = []
    for i in range(dau, ket):
        e = con[i]
        if e.tag != qn("w:p") or _style(e) != "Heading4":
            continue
        ten = _chu(e)
        # Đoạn hình của mục con này, rồi caption ngay sau nó.
        anh = next((con[j] for j in range(i + 1, ket)
                    if con[j].tag == qn("w:p")
                    and _style(con[j]) == "Hnhnh"), None)
        if anh is None:
            continue
        sau = anh.getnext()
        while sau is not None and sau.tag == qn("w:p") and not _chu(sau) \
                and _style(sau) not in ("Heading6",):
            sau = sau.getnext()
        if sau is not None and sau.tag == qn("w:p") \
                and _style(sau) == "Heading6":
            continue
        anh.addnext(_caption(mau, ten))
        them.append(ten)
    return them


def ve_kho_doc(con, dau: int, ket: int) -> int:
    """Mọi section trong mục về A4 dọc, lề hoán lại cho khớp."""
    n = 0
    for i in range(dau, ket):
        e = con[i]
        if e.tag != qn("w:p"):
            continue
        sp = e.find(qn("w:pPr") + "/" + qn("w:sectPr"))
        if sp is None:
            continue
        pg = sp.find(qn("w:pgSz"))
        if pg is None or pg.get(qn("w:orient")) != "landscape":
            continue
        w, h = pg.get(qn("w:w")), pg.get(qn("w:h"))
        pg.set(qn("w:w"), h)
        pg.set(qn("w:h"), w)
        del pg.attrib[qn("w:orient")]
        mar = sp.find(qn("w:pgMar"))
        if mar is not None:
            tr, du = mar.get(qn("w:top")), mar.get(qn("w:bottom"))
            tra, ph = mar.get(qn("w:left")), mar.get(qn("w:right"))
            mar.set(qn("w:top"), tra)
            mar.set(qn("w:bottom"), ph)
            mar.set(qn("w:left"), tr)
            mar.set(qn("w:right"), du)
        n += 1
    return n


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8")
    bo = argparse.ArgumentParser(description=__doc__)
    bo.add_argument("--ghi", action="store_true")
    t = bo.parse_args()

    if t.ghi and khoa_word(DOC).exists():
        sys.exit(f"{DOC.name} đang mở trong Word. Lưu và đóng rồi chạy lại.")

    d = Document(DOC)
    con = list(d.element.body.iterchildren())
    dau, ket = _vung(con)

    hinh = tra_hinh_ve(con, dau, ket)
    con = list(d.element.body.iterchildren())
    dau, ket = _vung(con)
    cap = dung_lai_caption(con, dau, ket)
    con = list(d.element.body.iterchildren())
    dau, ket = _vung(con)
    doc_lai = ve_kho_doc(con, dau, ket)

    print(f"Mục “{MUC}” trong {DOC.name}")
    print(f"  hình trả về đoạn của nó : {len(hinh)} {hinh}")
    print(f"  caption dựng lại        : {len(cap)} {cap}")
    print(f"  section ngang → dọc     : {doc_lai}")

    if not t.ghi:
        print("\nChỉ soát. Thêm --ghi để ghi vào .docx.")
        return 0
    if not SAO_LUU.exists():
        SAO_LUU.parent.mkdir(exist_ok=True)
        shutil.copy2(DOC, SAO_LUU)
        print(f"\nĐã sao lưu → bak/{SAO_LUU.name}")
    d.save(DOC)
    print(f"Đã ghi {DOC.name}.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
