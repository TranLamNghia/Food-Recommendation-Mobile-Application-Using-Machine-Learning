# -*- coding: utf-8 -*-
"""Chèn nội dung Chương 3 vào BAOCAO_DATN_TranLamNghia.docx.

Nội dung lấy từ `chapter3_data.py`. Phiên bản thư viện ở đó không chép tay mà
đọc thẳng từ `*.csproj`, `pubspec.yaml` và `requirements.txt`, nên báo cáo
không giữ lại con số đã cũ sau một lần nâng cấp gói.

## Mặc định là SOÁT, không phải ghi

Cùng lý do với `build_chapter2.py`: tác giả soạn tiếp trong Word, nên một
script ghi thẳng vào `.docx` là một script có thể xóa mất phần soạn tay.
Chạy không cờ thì chỉ so và báo; `--ghi` mới ghi.

Vùng Chương 3 nhận một trong ba trạng thái, và phép nhận biết là đo được:

    · còn nguyên BIỂU MẪU   → nhận ra bằng chuỗi "….chú thích hình"
    · đã do script này sinh → nhận ra bằng câu mở của mục 3.1
    · không phải hai cái trên → đã có người sửa tay → DỪNG, trừ khi thêm
                              `--chap-nhan-ghi-de`

## Ranh giới vùng

Bắt đầu ngay sau đoạn Heading1 "XÂY DỰNG CHƯƠNG TRÌNH". Kết thúc ngay TRƯỚC
đoạn mang bookmark `_Toc470857737` — đoạn rỗng mở đầu chuỗi bookmark của
phần KẾT LUẬN. Chọn mốc đó vì `<w:sectPr>` khép chương và các bookmark mục
lục của phần sau đều nằm sau nó, nên chúng không bị động tới.

## Style, lấy đúng của biểu mẫu

    Heading2 / Heading3   mục 3.x và 3.x.y — Word tự đánh số
    Heading6              chú thích hình — Word tự đánh số "Hình 3.n:"
    Hnhnh                 đoạn chứa ảnh
    NormalBullet          danh sách gạch đầu dòng

## Ảnh

Chương này KHÔNG nhúng ảnh. Mỗi chỗ cần ảnh là một đoạn `[Chèn ảnh: …]` để
chụp rồi kéo vào — ảnh giao diện phải chụp từ chương trình đang chạy, và một
script không nên giả vờ rằng nó có sẵn.

Chạy
────
    python tools/baocao/build_chapter3.py           # soát
    python tools/baocao/build_chapter3.py --ghi
    python tools/baocao/chapter3_data.py            # đọc toàn văn trước khi ghi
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

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import chapter3_data as c3  # noqa: E402
from build_us import _in_utf8, para  # noqa: E402

ROOT = pathlib.Path(__file__).resolve().parent.parent.parent
DOC = ROOT / "BAOCAO" / "BAOCAO_DATN_TranLamNghia.docx"
SAO_LUU = DOC.with_suffix(".docx.bak_truoc_chuong3")

TEN_CHUONG3 = "XÂY DỰNG CHƯƠNG TRÌNH"
MOC_KET_LUAN = '_Toc470857737'

DAU_BIEU_MAU = "….chú thích hình"
DAU_DA_SINH = "Hệ thống gồm ba khối chạy độc lập"


NS_A = "http://schemas.openxmlformats.org/drawingml/2006/main"
NS_PIC = "http://schemas.openxmlformats.org/drawingml/2006/picture"
LOAI_ANH = (
    "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image"
)
TEP_QUAN_HE = "word/_rels/document.xml.rels"
ANH = ROOT / "BAOCAO" / "png" / "giaodien"

EMU_MOI_CM = 360000


class BoAnhGiaoDien:
    """Ảnh giao diện sẽ nhúng: tệp, mã quan hệ và thẻ `<w:drawing>`.

    Tiền tố `gd_`/`rIdGd` riêng, không đụng `uml_`/`rIdUml` của Chương 2:
    mỗi script chỉ dọn ảnh của chính nó, nên chạy lại script này không xóa
    mất 36 sơ đồ mà `build_chapter2.py` đã nhúng.
    """

    def __init__(self) -> None:
        self.tep: dict[str, bytes] = {}

    @staticmethod
    def co(duong_dan: pathlib.Path) -> tuple[int, int]:
        """Cỡ gốc, đọc từ khối IHDR của tệp PNG."""
        dau = duong_dan.read_bytes()[:24]
        if dau[:8] != b"\x89PNG\r\n\x1a\n":
            sys.exit(f"{duong_dan} không phải tệp PNG")
        return struct.unpack(">II", dau[16:24])

    def nhung(self, ma: str, mo_ta: str, rong_cm: float) -> str:
        """Đoạn `Hnhnh` chứa ảnh, dính liền với chú thích ngay sau nó.

        Bề ngang do nơi gọi đặt; chiều cao suy ra từ tỉ lệ ảnh, nên một ảnh
        ghép không bao giờ bị kéo méo.
        """
        duong_dan = ANH / f"{ma}.png"
        if not duong_dan.exists():
            sys.exit(f"Không thấy ảnh {duong_dan}")
        self.tep[ma] = duong_dan.read_bytes()
        w, h = self.co(duong_dan)
        cx = int(rong_cm * EMU_MOI_CM)
        cy = int(cx * h / w)
        so = 6000 + len(self.tep)
        ve = (
            f'<w:drawing><wp:inline distT="0" distB="0" distL="0" distR="0">'
            f'<wp:extent cx="{cx}" cy="{cy}"/>'
            f'<wp:docPr id="{so}" name="{ma}" descr="{escape(mo_ta)}"/>'
            f'<a:graphic xmlns:a="{NS_A}"><a:graphicData uri="{NS_PIC}">'
            f'<pic:pic xmlns:pic="{NS_PIC}"><pic:nvPicPr>'
            f'<pic:cNvPr id="{so}" name="{ma}.png"/><pic:cNvPicPr/>'
            f'</pic:nvPicPr><pic:blipFill><a:blip r:embed="rIdGd{ma}"/>'
            f'<a:stretch><a:fillRect/></a:stretch></pic:blipFill><pic:spPr>'
            f'<a:xfrm><a:off x="0" y="0"/><a:ext cx="{cx}" cy="{cy}"/></a:xfrm>'
            f'<a:prstGeom prst="rect"><a:avLst/></a:prstGeom></pic:spPr>'
            f"</pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing>"
        )
        return (
            '<w:p><w:pPr><w:pStyle w:val="Hnhnh"/><w:keepNext/></w:pPr>'
            f"<w:r>{ve}</w:r></w:p>"
        )

    def ghi_vao(self, tep: dict[str, bytes]) -> None:
        """Dọn ảnh của lần chạy trước rồi ghi ảnh và quan hệ mới."""
        for n in [n for n in tep if n.startswith("word/media/gd_")]:
            del tep[n]
        qh = tep[TEP_QUAN_HE].decode("utf-8")
        qh = re.sub(r'<Relationship Id="rIdGd[^>]*/>', "", qh)
        them = ""
        for ma, du_lieu in self.tep.items():
            tep[f"word/media/gd_{ma}.png"] = du_lieu
            them += (
                f'<Relationship Id="rIdGd{ma}" Type="{LOAI_ANH}" '
                f'Target="media/gd_{ma}.png"/>'
            )
        tep[TEP_QUAN_HE] = qh.replace(
            "</Relationships>", them + "</Relationships>"
        ).encode("utf-8")


def _bullet(chu: str) -> str:
    return para(chu, style="NormalBullet")


def _goi(ten: str, ver: str, mo_ta: str) -> str:
    """Một dòng thư viện: tên, phiên bản, rồi mô tả — như đồ án mẫu."""
    v = ver.lstrip("^")
    if ver.startswith(">="):
        cach = f"phiên bản {ver[2:]} trở lên"
    elif ver.startswith("^"):
        cach = f"phiên bản {v}"
    else:
        cach = f"phiên bản {ver}"
    return _bullet(f"{ten} {cach}: {mo_ta}")


def _cho_anh(mo_ta: str) -> str:
    return para(f"[Chèn ảnh: {mo_ta}]", style="Hnhnh")


def build(bo: BoAnhGiaoDien) -> str:
    r: list[str] = []

    # ── 3.1 ────────────────────────────────────────────────────────────
    r.append(para("Công cụ xây dựng chương trình", style="Heading2"))
    r.append(para(c3.MO_DAU_31))

    r.append(para("Công cụ phát triển máy chủ nghiệp vụ", style="Heading3"))
    r.append(para(c3.MO_DAU_BACKEND))
    r.append(_bullet(
        ".NET SDK phiên bản 10.0: nền biên dịch và chạy toàn bộ mã C# của "
        "năm project máy chủ."
    ))
    for ten, ver in sorted(c3.goi_backend().items()):
        r.append(_goi(ten, ver, c3.MO_TA_BACKEND[ten]))

    r.append(para("Công cụ phát triển ứng dụng di động", style="Heading3"))
    r.append(para(c3.MO_DAU_MOBILE))
    r.append(_bullet(
        "Flutter phiên bản 3.47.2 và Dart phiên bản 3.13.2: bộ công cụ và "
        "ngôn ngữ xây dựng giao diện, biên dịch ra mã máy cho Android."
    ))
    for ten, ver in sorted(c3.goi_mobile().items()):
        r.append(_goi(ten, ver, c3.MO_TA_MOBILE[ten]))

    r.append(para("Công cụ phát triển dịch vụ học máy", style="Heading3"))
    r.append(para(c3.MO_DAU_ML))
    r.append(_bullet(
        "Python phiên bản 3.11: ngôn ngữ của dịch vụ học máy và của bộ công "
        "cụ chuẩn bị dữ liệu."
    ))
    for ten, ver in sorted(c3.goi_ml().items()):
        r.append(_goi(ten, ver, c3.MO_TA_ML[ten]))

    r.append(para("Công cụ triển khai và kiểm thử tự động", style="Heading3"))
    r.append(para(c3.MO_DAU_HA_TANG))
    for ten, mo_ta in c3.HA_TANG:
        r.append(_bullet(f"{ten}: {mo_ta}"))
    r.append(para(c3.QUY_TRINH_TRIEN_KHAI))
    r.append(para(c3.KIEM_THU))

    # ── 3.2 ────────────────────────────────────────────────────────────
    r.append(para(
        "Cơ sở dữ liệu đã cài đặt trong hệ quản trị CSDL", style="Heading2"))
    r.append(para(c3.CSDL))
    r.append(_cho_anh(
        "danh sách 25 bảng của nutrition_rec trong MySQL Workbench"))
    r.append(para(
        "Cơ sở dữ liệu nutrition_rec đã cài đặt", style="Heading6"))
    r.append(para(c3.CSDL_GHI_CHU))

    # ── 3.3 ────────────────────────────────────────────────────────────
    r.append(para("Giao diện chương trình", style="Heading2"))
    r.append(para(c3.MO_DAU_33))
    for tieu_de, chu_thich, ma, rong in c3.MAN_HINH:
        r.append(para(tieu_de, style="Heading3"))
        if ma:
            r.append(bo.nhung(ma, chu_thich, rong))
        else:
            r.append(_cho_anh(chu_thich.lower()))
        r.append(para(chu_thich, style="Heading6"))

    return "".join(r)


def _cac_heading1(xml: str) -> list[tuple[int, int, str]]:
    ra = []
    for m in re.finditer(
        r"<w:p [^>]*>(?:(?!</w:p>).)*?Heading1(?:(?!</w:p>).)*?</w:p>",
        xml, re.S,
    ):
        chu = "".join(re.findall(r"<w:t[^>]*>(.*?)</w:t>", m.group(0), re.S))
        ra.append((m.start(), m.end(), chu))
    return ra


def vung_chuong3(xml: str) -> tuple[int, int]:
    """Khoảng chữ của nội dung Chương 3, không gồm tiêu đề chương."""
    h1 = _cac_heading1(xml)
    ten = [t for _s, _e, t in h1]
    if TEN_CHUONG3 not in ten:
        sys.exit(f"Không thấy tiêu đề {TEN_CHUONG3!r} — biểu mẫu đã đổi?")
    dau = h1[ten.index(TEN_CHUONG3)][1]

    moc = xml.find(MOC_KET_LUAN, dau)
    if moc < 0:
        sys.exit(
            f"Không thấy bookmark {MOC_KET_LUAN} của phần Kết luận — "
            "biểu mẫu đã đổi?"
        )
    # Lùi về đầu đoạn <w:p ...> chứa bookmark đó.
    cuoi = xml.rfind("<w:p ", dau, moc)
    if cuoi < 0:
        sys.exit("Không tìm được đầu đoạn mang bookmark Kết luận.")
    return dau, cuoi


def trang_thai_vung(cu: str) -> str:
    if DAU_BIEU_MAU in cu:
        return "bieu_mau"
    if DAU_DA_SINH in cu:
        return "da_sinh"
    return "sua_tay"


def main() -> int:
    _in_utf8()
    bo = argparse.ArgumentParser(description=__doc__)
    bo.add_argument("--ghi", action="store_true", help="ghi vào .docx")
    bo.add_argument(
        "--chap-nhan-ghi-de", action="store_true", dest="ghi_de",
        help="ghi dù vùng Chương 3 đã bị sửa tay",
    )
    t = bo.parse_args()

    if not DOC.exists():
        sys.exit(f"Không thấy {DOC}")

    loi = c3.kiem_mo_ta()
    if loi:
        print("Danh sách thư viện và phần mô tả đang lệch nhau — dừng:",
              file=sys.stderr)
        for x in loi:
            print("  -", x, file=sys.stderr)
        return 1

    with zipfile.ZipFile(DOC) as z:
        tep = {n: z.read(n) for n in z.namelist()}
    xml = tep["word/document.xml"].decode("utf-8")

    dau, cuoi = vung_chuong3(xml)
    cu = xml[dau:cuoi]
    bo_anh = BoAnhGiaoDien()
    moi = build(bo_anh)
    tt = trang_thai_vung(cu)

    n_anh = moi.count("[Chèn ảnh:")
    print(f"Chương 3 trong {DOC.name}")
    print(f"  vùng nội dung hiện tại: {len(cu)} ký tự · trạng thái: {tt}")
    print(f"  nội dung sẽ chèn:       {len(moi)} ký tự")
    print(f"  thư viện: {len(c3.goi_backend())} máy chủ · "
          f"{len(c3.goi_mobile())} di động · {len(c3.goi_ml())} học máy")
    print(f"  mục giao diện: {len(c3.MAN_HINH)} · ảnh nhúng: "
          f"{len(bo_anh.tep)} · chỗ chờ ảnh: {n_anh}")

    if tt == "sua_tay" and not t.ghi_de:
        print(
            "\nVùng Chương 3 không còn là biểu mẫu gốc và cũng không do "
            "script này\nsinh ra — tức đã có người soạn tay trong đó. Ghi "
            "bây giờ là xóa mất\nphần đó.\n\nĐọc lại đã rồi thêm "
            "--chap-nhan-ghi-de nếu thật sự muốn thay.",
            file=sys.stderr,
        )
        return 1

    if not t.ghi:
        print("\nChỉ soát. Thêm --ghi để ghi vào .docx.")
        print("Đọc toàn văn trước khi ghi: python tools/baocao/chapter3_data.py")
        return 0

    if not SAO_LUU.exists():
        shutil.copy2(DOC, SAO_LUU)
        print(f"\nĐã sao lưu → {SAO_LUU.name}")

    tep["word/document.xml"] = (xml[:dau] + moi + xml[cuoi:]).encode("utf-8")
    bo_anh.ghi_vao(tep)

    cai_dat = tep["word/settings.xml"].decode("utf-8")
    if "w:updateFields" not in cai_dat:
        m = re.search(r"(<w:settings[^>]*>)", cai_dat)
        cai_dat = (cai_dat[: m.end()]
                   + '<w:updateFields w:val="true"/>'
                   + cai_dat[m.end():])
        tep["word/settings.xml"] = cai_dat.encode("utf-8")
        print("settings.xml: bật cập nhật trường khi mở tài liệu")

    with zipfile.ZipFile(DOC, "w", zipfile.ZIP_DEFLATED) as z:
        for n, du_lieu in tep.items():
            z.writestr(n, du_lieu)

    print(f"Đã ghi Chương 3 vào {DOC.name}.")
    print(f"Mở trong Word và bấm Có khi nó hỏi cập nhật trường.")
    if n_anh:
        print(f"Còn {n_anh} đoạn [Chèn ảnh: …] chờ ảnh chụp.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
