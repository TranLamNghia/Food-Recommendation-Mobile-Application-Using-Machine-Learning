# -*- coding: utf-8 -*-
"""Nhúng sơ đồ usecase và sơ đồ ERD vào Chương 2.

`build_chapter2.py` cố ý để hai sơ đồ này dưới dạng `[Chèn ảnh: …]` để tự
kéo vào Word. Nhưng tệp có thật, nên không có lý do gì để chúng nằm chờ.

Ảnh xuất lại từ `BAOCAO/Diagram.mdj` chứ không dùng PNG cũ trong
`BAOCAO/png/`: những tệp đó từ 21/10, còn model sửa lần cuối 26/12 — hai
tháng chênh nhau, đủ để một sơ đồ đã đổi mà ảnh thì chưa.

Quy trình xuất, chạy một lần trước script này:

    "C:/Program Files/StarUML/StarUML.exe" image BAOCAO/Diagram.mdj \
        -f svg -s "@UMLUseCaseDiagram" -o "<tạm>/usecase.svg"
    "C:/Program Files/StarUML/StarUML.exe" image BAOCAO/Diagram.mdj \
        -f svg -s "@ERDDiagram" -o "<tạm>/erd_<%=element.name%>.svg"

rồi `render_uml_images.ve()` để Edge vẽ ở ba lần cỡ gốc, và chép kết quả vào
`BAOCAO/png/chuong2/`.

ERD nằm ngang và rất rộng (3573×1624), nên nó lấy trọn 16 cm bề ngang
vùng chữ; sơ đồ usecase gần vuông nên chỉ lấy 13 cm.

    python tools/baocao/embed_chapter2_images.py          # soát
    python tools/baocao/embed_chapter2_images.py --ghi
"""

from __future__ import annotations

import argparse
import pathlib
import re
import shutil
import struct
import sys
import zipfile
from xml.sax.saxutils import escape

ROOT = pathlib.Path(__file__).resolve().parent.parent.parent
DOC = ROOT / "BAOCAO" / "BAOCAO_DATN_TranLamNghia.docx"
ANH = ROOT / "BAOCAO" / "png" / "chuong2"
SAO_LUU = (ROOT / "BAOCAO" / "bak"
           / "BAOCAO_DATN_TranLamNghia.docx.bak_truoc_anh_chuong2")

NS_A = "http://schemas.openxmlformats.org/drawingml/2006/main"
NS_PIC = "http://schemas.openxmlformats.org/drawingml/2006/picture"
LOAI_ANH = (
    "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image"
)
TEP_QUAN_HE = "word/_rels/document.xml.rels"
EMU_MOI_CM = 360000

# (chuỗi nhận ra chỗ chờ, tên tệp trong png/chuong2, bề ngang cm)
CAN_NHUNG = [
    ("UseCaseDiagram1_2.png", "usecase", 13.0),
    ("ERDDiagram1_vi_3.png", "erd", 16.0),
]


def khoa_word(doc: pathlib.Path) -> pathlib.Path:
    return doc.with_name("~$" + doc.name[2:])


def co_png(tep: pathlib.Path) -> tuple[int, int]:
    dau = tep.read_bytes()[:24]
    if dau[:8] != b"\x89PNG\r\n\x1a\n":
        sys.exit(f"{tep} không phải tệp PNG")
    return struct.unpack(">II", dau[16:24])


def doan_anh(ma: str, mo_ta: str, rong_cm: float, so: int) -> str:
    w, h = co_png(ANH / f"{ma}.png")
    cx = int(rong_cm * EMU_MOI_CM)
    cy = int(cx * h / w)
    ve = (
        f'<w:drawing><wp:inline distT="0" distB="0" distL="0" distR="0">'
        f'<wp:extent cx="{cx}" cy="{cy}"/>'
        f'<wp:docPr id="{so}" name="{ma}" descr="{escape(mo_ta)}"/>'
        f'<a:graphic xmlns:a="{NS_A}"><a:graphicData uri="{NS_PIC}">'
        f'<pic:pic xmlns:pic="{NS_PIC}"><pic:nvPicPr>'
        f'<pic:cNvPr id="{so}" name="{ma}.png"/><pic:cNvPicPr/>'
        f'</pic:nvPicPr><pic:blipFill><a:blip r:embed="rIdC2{ma}"/>'
        f'<a:stretch><a:fillRect/></a:stretch></pic:blipFill><pic:spPr>'
        f'<a:xfrm><a:off x="0" y="0"/><a:ext cx="{cx}" cy="{cy}"/></a:xfrm>'
        f'<a:prstGeom prst="rect"><a:avLst/></a:prstGeom></pic:spPr>'
        f"</pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing>"
    )
    return (
        '<w:p><w:pPr><w:pStyle w:val="Hnhnh"/><w:keepNext/></w:pPr>'
        f"<w:r>{ve}</w:r></w:p>"
    )


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8")
    bo = argparse.ArgumentParser(description=__doc__)
    bo.add_argument("--ghi", action="store_true")
    t = bo.parse_args()

    if t.ghi and khoa_word(DOC).exists():
        sys.exit(f"{DOC.name} đang mở trong Word. Lưu và đóng rồi chạy lại.")

    thieu = [m for _, m, _ in CAN_NHUNG if not (ANH / f"{m}.png").exists()]
    if thieu:
        sys.exit(f"Chưa có ảnh: {', '.join(thieu)} trong {ANH}")

    with zipfile.ZipFile(DOC) as z:
        tep = {n: z.read(n) for n in z.namelist()}
    xml = tep["word/document.xml"].decode("utf-8")

    print(f"Nhúng sơ đồ Chương 2 vào {DOC.name}")
    da_nhung = []
    for dau_hieu, ma, rong in CAN_NHUNG:
        m = re.search(
            r"<w:p[ >](?:(?!</w:p>).)*?" + re.escape(dau_hieu)
            + r"(?:(?!</w:p>).)*?</w:p>", xml, re.S)
        if not m:
            print(f"  {ma}: không thấy chỗ chờ {dau_hieu!r} — bỏ qua")
            continue
        w, h = co_png(ANH / f"{ma}.png")
        print(f"  {ma}: {w}x{h} px → {rong} cm "
              f"(cao {round(rong*h/w, 1)} cm)")
        xml = xml[:m.start()] + doan_anh(ma, ma, rong, 7000 + len(da_nhung)) \
            + xml[m.end():]
        da_nhung.append(ma)

    if not t.ghi:
        print(f"\nSẽ nhúng {len(da_nhung)} ảnh. Thêm --ghi để ghi vào .docx.")
        return 0

    if not SAO_LUU.exists():
        SAO_LUU.parent.mkdir(exist_ok=True)
        shutil.copy2(DOC, SAO_LUU)
        print(f"\nĐã sao lưu → bak/{SAO_LUU.name}")

    tep["word/document.xml"] = xml.encode("utf-8")
    for n in [n for n in tep if n.startswith("word/media/c2_")]:
        del tep[n]
    qh = tep[TEP_QUAN_HE].decode("utf-8")
    qh = re.sub(r'<Relationship Id="rIdC2[^>]*/>', "", qh)
    them = ""
    for ma in da_nhung:
        tep[f"word/media/c2_{ma}.png"] = (ANH / f"{ma}.png").read_bytes()
        them += (f'<Relationship Id="rIdC2{ma}" Type="{LOAI_ANH}" '
                 f'Target="media/c2_{ma}.png"/>')
    tep[TEP_QUAN_HE] = qh.replace(
        "</Relationships>", them + "</Relationships>").encode("utf-8")

    with zipfile.ZipFile(DOC, "w", zipfile.ZIP_DEFLATED) as z:
        for n, du_lieu in tep.items():
            z.writestr(n, du_lieu)
    print(f"Đã nhúng {len(da_nhung)} sơ đồ vào {DOC.name}.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
