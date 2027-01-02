# -*- coding: utf-8 -*-
"""Vẽ lại 36 ảnh PNG nét cao của sơ đồ hoạt động và sơ đồ tuần tự từ SVG.

StarUML chỉ xuất PNG ở cỡ màn hình, in ra bị nhòe. SVG thì nét nhưng Word cũ
không đọc được. Script này để Edge vẽ từng SVG ở `TI_LE` lần rồi lưu PNG xám
nền trắng cạnh tệp SVG.

Xuất SVG trước (đường dẫn StarUML tùy máy):

    StarUML image BAOCAO/Diagram.mdj -f svg -s "@UMLActivityDiagram"
        -o "BAOCAO/png/hoat_dong/<%=element.name%>.svg"
    StarUML image BAOCAO/Diagram.mdj -f svg -s "@UMLSequenceDiagram"
        -o "BAOCAO/png/tuan_tu/<%=element.name%>.svg"

rồi chạy:  python tools/baocao/render_uml_images.py
"""

from __future__ import annotations

import html
import re
import subprocess
import sys
import tempfile
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

from PIL import Image, ImageFont

PNG = Path(__file__).resolve().parents[2] / "BAOCAO" / "png"
EDGE = Path(r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe")
TI_LE = 3


def co_svg(tep: Path) -> tuple[int, int]:
    """Bề rộng và bề cao ghi trong thẻ `<svg>`, tính bằng điểm ảnh."""
    dau = tep.read_text(encoding="utf-8")[:600]
    m = re.search(r'width="(\d+)" height="(\d+)"', dau)
    if not m:
        raise ValueError(f"{tep.name}: không đọc được kích thước")
    return int(m[1]), int(m[2])


def chu_hep(svg: str) -> str:
    """Thay Arial Narrow bằng Arial ép ngang.

    Arial Narrow thiếu các chữ như ơ, ệ, ị nên trình duyệt mượn phông khác
    cho riêng những chữ đó. Arial có đủ; ép về đúng bề rộng của bản hẹp.
    """
    phong = {d: ImageFont.truetype(f"C:/Windows/Fonts/{t}", 160)
             for d, t in (("normal", "arial.ttf"), ("bold", "arialbd.ttf"))}

    def thay(m):
        the, chu = m[1], m[2]
        if "Arial Narrow" not in the or not chu.strip():
            return m[0]
        dam = re.search(r'font-weight="(\w+)"', the)[1]
        co = float(re.search(r'font-size="([\d.]+)', the)[1])
        rong = phong[dam].getlength(html.unescape(chu)) / 160 * co * 0.82
        the = the.replace("Arial Narrow", "Arial")
        return (f'<text{the} textLength="{rong:.1f}" '
                f'lengthAdjust="spacingAndGlyphs">{chu}</text>')
    return re.sub(r"<text([^>]*)>([^<]*)</text>", thay, svg)


def ve(tep: Path) -> str:
    w, h = co_svg(tep)
    ra = tep.with_suffix(".png")
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as tam:
        anh = Path(tam) / "a.png"
        nguon = Path(tam) / "a.svg"
        nguon.write_text(chu_hep(tep.read_text(encoding="utf-8")), encoding="utf-8")
        subprocess.run(
            [str(EDGE), "--headless", "--disable-gpu", "--hide-scrollbars",
             f"--user-data-dir={tam}/ho_so",
             f"--force-device-scale-factor={TI_LE}",
             "--default-background-color=FFFFFFFF",
             f"--window-size={w},{h}", f"--screenshot={anh}", nguon.as_uri()],
            check=True, capture_output=True, timeout=60)
        with Image.open(anh) as im:
            if im.size != (w * TI_LE, h * TI_LE):
                raise ValueError(f"{tep.name}: ảnh ra {im.size}")
            im.convert("L").quantize(16).save(ra, optimize=True)
    return ra.name


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8")
    ds = sorted(PNG.glob("hoat_dong/AD*.svg")) + sorted(
        PNG.glob("tuan_tu/SD*.svg"))
    if len(ds) != 36:
        sys.exit(f"Cần 36 tệp SVG, thấy {len(ds)} — xuất lại từ StarUML đã.")
    with ThreadPoolExecutor(4) as nhom:
        xong = list(nhom.map(ve, ds))
    print(f"Đã vẽ {len(xong)} ảnh ở {TI_LE} lần cỡ gốc.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
