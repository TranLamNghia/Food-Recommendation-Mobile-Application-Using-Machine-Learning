# -*- coding: utf-8 -*-
"""Chèn phần KẾT LUẬN & HƯỚNG PHÁT TRIỂN vào báo cáo.

Nội dung lấy từ `conclusion_data.py`. §2.4 của `word-report-rules.md` yêu
cầu phần này "nêu kết luận chung, khẳng định kết quả đạt được, đóng góp,
đề xuất và kiến nghị", và cho phép trình bày theo Bullets — nên bốn mục
giữ đúng khung sẵn có của biểu mẫu:

    Mu    Kết luận            → văn xuôi, năm đoạn
    Mca   Ưu điểm             → gạch đầu dòng
    Mca   Nhược điểm          → gạch đầu dòng
    Mu    Hướng phát triển    → gạch đầu dòng

## Mặc định là SOÁT

Như `build_chapter2.py` và `build_chapter3.py`, và vì cùng một lý do: tác
giả soạn tiếp trong Word. Vùng này nhận một trong ba trạng thái:

    · còn nguyên BIỂU MẪU   → bốn tiêu đề, không có đoạn nội dung nào
    · đã do script này sinh → nhận ra bằng câu mở của mục Kết luận
    · không phải hai cái trên → DỪNG, trừ khi thêm --chap-nhan-ghi-de

## Ranh giới

Từ sau đoạn "KẾT LUẬN & HƯỚNG PHÁT TRIỂN" (style ML-M-KLHPT) tới ngay
trước đoạn "TÀI LIỆU THAM KHẢO" cùng style. Mọi thứ ngoài hai mốc đó —
kể cả `<w:sectPr>` khép phần — không bị động tới.

    python tools/baocao/build_conclusion.py          # soát
    python tools/baocao/build_conclusion.py --ghi
"""

from __future__ import annotations

import argparse
import pathlib
import re
import shutil
import sys
import zipfile

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import conclusion_data as kl  # noqa: E402
from build_us import _in_utf8, para  # noqa: E402

ROOT = pathlib.Path(__file__).resolve().parent.parent.parent
DOC = ROOT / "BAOCAO" / "BAOCAO_DATN_TranLamNghia.docx"
SAO_LUU = ROOT / "BAOCAO" / "bak" / "BAOCAO_DATN_TranLamNghia.docx.bak_truoc_ketluan"

TEN_PHAN = "KẾT LUẬN &amp; HƯỚNG PHÁT TRIỂN"
TEN_TLTK = "TÀI LIỆU THAM KHẢO"
DAU_DA_SINH = "Đồ án đã xây dựng hoàn chỉnh"


def khoa_word(doc: pathlib.Path) -> pathlib.Path:
    return doc.with_name("~$" + doc.name[2:])


def build() -> str:
    r: list[str] = []
    r.append(para("Kết luận", style="Mu"))
    for doan in kl.KET_LUAN:
        r.append(para(doan))

    r.append(para("Ưu điểm", style="Mca"))
    for y in kl.UU_DIEM:
        r.append(para(y, style="NormalBullet"))

    r.append(para("Nhược điểm", style="Mca"))
    for y in kl.NHUOC_DIEM:
        r.append(para(y, style="NormalBullet"))

    r.append(para("Hướng phát triển", style="Mu"))
    for y in kl.HUONG_PHAT_TRIEN:
        r.append(para(y, style="NormalBullet"))
    return "".join(r)


def _doan_co_chu(xml: str, chu: str) -> tuple[int, int]:
    """(đầu, cuối) của đoạn `w:p` chứa đúng chuỗi này."""
    for m in re.finditer(r"<w:p[ >](?:(?!</w:p>).)*?</w:p>", xml, re.S):
        noi = "".join(re.findall(r"<w:t[^>]*>(.*?)</w:t>", m.group(0), re.S))
        if noi.strip() == chu:
            return m.start(), m.end()
    sys.exit(f"Không thấy đoạn {chu!r} — biểu mẫu đã đổi?")


def vung(xml: str) -> tuple[int, int]:
    _, sau_tieu_de = _doan_co_chu(xml, TEN_PHAN)
    truoc_tltk, _ = _doan_co_chu(xml, TEN_TLTK)
    if truoc_tltk <= sau_tieu_de:
        sys.exit("Tài liệu tham khảo đứng trước Kết luận — dừng.")
    return sau_tieu_de, truoc_tltk


def trang_thai(cu: str) -> str:
    if DAU_DA_SINH in cu:
        return "da_sinh"
    # Biểu mẫu: chỉ có bốn tiêu đề, không đoạn nội dung nào.
    chu = re.findall(r"<w:t[^>]*>(.*?)</w:t>", cu, re.S)
    dai = [c for c in chu if len(c.strip()) > 40]
    return "bieu_mau" if not dai else "sua_tay"


def main() -> int:
    _in_utf8()
    bo = argparse.ArgumentParser(description=__doc__)
    bo.add_argument("--ghi", action="store_true", help="ghi vào .docx")
    bo.add_argument("--chap-nhan-ghi-de", action="store_true", dest="ghi_de")
    t = bo.parse_args()

    if t.ghi and khoa_word(DOC).exists():
        sys.exit(f"{DOC.name} đang mở trong Word. Lưu và đóng rồi chạy lại.")

    with zipfile.ZipFile(DOC) as z:
        tep = {n: z.read(n) for n in z.namelist()}
    xml = tep["word/document.xml"].decode("utf-8")

    dau, cuoi = vung(xml)
    cu = xml[dau:cuoi]
    moi = build()
    tt = trang_thai(cu)

    print(f"Kết luận trong {DOC.name}")
    print(f"  vùng hiện tại: {len(cu)} ký tự · trạng thái: {tt}")
    print(f"  sẽ chèn:       {len(moi)} ký tự")
    print(f"  {len(kl.KET_LUAN)} đoạn kết luận · {len(kl.UU_DIEM)} ưu điểm · "
          f"{len(kl.NHUOC_DIEM)} nhược điểm · "
          f"{len(kl.HUONG_PHAT_TRIEN)} hướng phát triển")

    if tt == "sua_tay" and not t.ghi_de:
        print("\nVùng Kết luận đã có người soạn tay. Ghi bây giờ là xóa mất "
              "phần đó.\nThêm --chap-nhan-ghi-de nếu thật sự muốn thay.",
              file=sys.stderr)
        return 1

    if not t.ghi:
        print("\nChỉ soát. Thêm --ghi để ghi vào .docx.")
        print("Đọc toàn văn: python tools/baocao/conclusion_data.py")
        return 0

    if not SAO_LUU.exists():
        SAO_LUU.parent.mkdir(exist_ok=True)
        shutil.copy2(DOC, SAO_LUU)
        print(f"\nĐã sao lưu → bak/{SAO_LUU.name}")

    tep["word/document.xml"] = (xml[:dau] + moi + xml[cuoi:]).encode("utf-8")
    cai_dat = tep["word/settings.xml"].decode("utf-8")
    if "w:updateFields" not in cai_dat:
        m = re.search(r"(<w:settings[^>]*>)", cai_dat)
        cai_dat = (cai_dat[: m.end()] + '<w:updateFields w:val="true"/>'
                   + cai_dat[m.end():])
        tep["word/settings.xml"] = cai_dat.encode("utf-8")
        print("settings.xml: bật cập nhật trường khi mở tài liệu")

    with zipfile.ZipFile(DOC, "w", zipfile.ZIP_DEFLATED) as z:
        for n, du_lieu in tep.items():
            z.writestr(n, du_lieu)
    print(f"Đã ghi phần Kết luận vào {DOC.name}.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
