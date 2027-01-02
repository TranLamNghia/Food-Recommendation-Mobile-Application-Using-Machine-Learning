# -*- coding: utf-8 -*-
"""Sửa báo cáo theo góp ý của giảng viên hướng dẫn (31/12/2026).

Đọc bản Word trước khi sửa, dựng bản mới vào tệp khác; không ghi đè bản gốc.
Nội dung nằm ở gop_y_data, kich_ban_data, us_data; tệp này chỉ lo hình thức.

    python tools/baocao/apply_gop_y.py <gốc.docx> <ra.docx> <cỡ ảnh.json> <cột.json> <khóa ngoại.json>

Tệp cỡ ảnh ghi chiều rộng (cm) theo tên ảnh, do bước đo trang trên PDF sinh ra,
để mỗi trang được lấp vừa đủ.
"""
from __future__ import annotations

import copy
import json
import re
import sys
from pathlib import Path

import docx
from docx.oxml import OxmlElement, parse_xml
from docx.oxml.ns import nsdecls, qn
from docx.shared import Cm
from PIL import Image

import gop_y_data as g
import kich_ban_data as kb
import us_data
from sequence_data import TUAN_TU

ROOT = Path(__file__).resolve().parents[2]
PNG = ROOT / "BAOCAO" / "png"
RONG = 9072
CHU_THUONG = {1, 4, 9, 10, 12, 16, 17}   # kịch bản ngắn, giữ cỡ chữ bảng 13
TEN_US = {"Khai báo thông tin cá nhân và tình trạng sức khỏe":
          "Điền hoặc Chọn thông tin cá nhân phù hợp với sức khỏe cá nhân",
          "Lựa chọn món ăn yêu thích":
          "Lựa chọn món ăn yêu thích dựa vào tình trạng sức khỏe"}
NOW = 'xmlns:m="http://schemas.openxmlformats.org/officeDocument/2006/math"'


def main() -> None:
    goc, ra, tep_co, tep_cot, tep_fk = sys.argv[1:6]
    d = docx.Document(goc)
    co = json.loads(Path(tep_co).read_text()) if Path(tep_co).exists() else {}
    cot = json.loads(Path(tep_cot).read_text(encoding="utf-8"))
    fk = {(b, c) for b, c, _ in json.loads(Path(tep_fk).read_text(encoding="utf-8"))}
    body = d.element.body
    P = [p._p for p in d.paragraphs]
    T = [t._tbl for t in d.tables]
    dem = [9000]

    # ── viên gạch ──
    def run(chu, dam=False, o=False, nghieng=False):
        r = OxmlElement("w:r")
        if dam or o or nghieng:
            rp = OxmlElement("w:rPr")
            if o:
                f = OxmlElement("w:rFonts")
                f.set(qn("w:ascii"), "Times New Roman")
                f.set(qn("w:hAnsi"), "Times New Roman")
                rp.append(f)
            if dam:
                rp.append(OxmlElement("w:b"))
            if nghieng:
                rp.append(OxmlElement("w:i"))
            r.append(rp)
        t = OxmlElement("w:t")
        t.text = chu
        t.set(qn("xml:space"), "preserve")
        r.append(t)
        return r

    def p(chu="", kieu=None, giu=False, ngat=False, jc=None, dam=False, o=False):
        e = OxmlElement("w:p")
        pr = OxmlElement("w:pPr")
        if kieu:
            s = OxmlElement("w:pStyle"); s.set(qn("w:val"), kieu); pr.append(s)
        if giu:
            pr.append(OxmlElement("w:keepNext"))
        if ngat:
            pr.append(OxmlElement("w:pageBreakBefore"))
        if jc:
            j = OxmlElement("w:jc"); j.set(qn("w:val"), jc); pr.append(j)
        if len(pr):
            e.append(pr)
        if chu:
            e.append(run(chu, dam, o))
        return e

    h2 = lambda c, **k: p(c, "Heading2", **k)
    h3 = lambda c, **k: p(c, "Heading3", **k)
    h4 = lambda c, **k: p(c, "Heading4", **k)
    gach = lambda c: p(c, "NormalBullet")
    ten_bang = lambda c: p(c, "Heading7", giu=True)
    ten_hinh = lambda c: p(c, "Heading6")

    def anh(khoa, rong, mo_ta=""):
        tep = PNG / (khoa + ".png")
        rong = co.get(khoa, rong)
        w, h = Image.open(tep).size
        inl = d.part.new_pic_inline(str(tep), Cm(rong), Cm(rong * h / w))
        dem[0] += 1
        inl.docPr.set("id", str(dem[0])); inl.docPr.set("name", khoa)
        inl.docPr.set("descr", mo_ta or khoa)
        e = p(kieu="Hnhnh", giu=True)
        r = OxmlElement("w:r"); dr = OxmlElement("w:drawing")
        dr.append(inl); r.append(dr); e.append(r)
        return e

    def bang(dong, rong, giua=(), mau=False, dau=True, dam_cot=()):
        t = parse_xml(f'<w:tbl {nsdecls("w")}><w:tblPr><w:tblStyle w:val="TableGrid"/>'
                      f'<w:tblW w:w="{sum(rong)}" w:type="dxa"/><w:tblLayout w:type="fixed"/>'
                      '</w:tblPr><w:tblGrid>' + "".join(
                          f'<w:gridCol w:w="{x}"/>' for x in rong) + "</w:tblGrid></w:tbl>")
        if mau:
            vien = "".join(f'<w:{c} w:val="single" w:sz="4" w:space="0" w:color="70AD47"/>'
                           for c in ("top", "left", "bottom", "right", "insideH", "insideV"))
            lay = t.tblPr.find(qn("w:tblLayout"))
            lay.addprevious(parse_xml(f'<w:tblBorders {nsdecls("w")}>{vien}</w:tblBorders>'))
        for i, hang in enumerate(dong):
            la_dau = dau and i == 0
            tr = OxmlElement("w:tr")
            for k, (o_, w) in enumerate(zip(hang, rong)):
                tc = parse_xml(f'<w:tc {nsdecls("w")}><w:tcPr><w:tcW w:w="{w}" w:type="dxa"/>'
                               + ('<w:shd w:val="clear" w:color="auto" w:fill="C5E0B3"/>'
                                  if mau and la_dau else "")
                               + '<w:vAlign w:val="center"/></w:tcPr></w:tc>')
                for c in (o_ if isinstance(o_, (list, tuple)) else [o_]):
                    tc.append(p(c, "BngNidung", jc="center" if la_dau or k in giua else "left",
                                dam=la_dau or k in dam_cot, o=True))
                tr.append(tc)
            t.append(tr)
        return t

    def nen(t, dong=252, tren=20):
        """Bảng kịch bản: chữ 12, dòng đơn, để sơ đồ cùng trang còn đủ lớn."""
        for e in t.iter(qn("w:p")):
            e.pPr.find(qn("w:jc")).addprevious(parse_xml(
                f'<w:spacing {nsdecls("w")} w:before="{tren}" w:after="10" w:line="{dong}" w:lineRule="auto"/>'))
        for rp in t.iter(qn("w:rPr")):
            rp.append(parse_xml(f'<w:sz {nsdecls("w")} w:val="24"/>'))
        return t

    def cong_thuc(ten):
        r = lambda s: ('<m:r><w:rPr><w:rFonts w:ascii="Cambria Math" w:hAnsi="Cambria Math"/></w:rPr>'
                       f'<m:t xml:space="preserve">{s}</m:t></m:r>')
        sub = lambda a, b: f'<m:sSub><m:e>{a}</m:e><m:sub>{b}</m:sub></m:sSub>'
        frac = lambda a, b: f'<m:f><m:num>{a}</m:num><m:den>{b}</m:den></m:f>'
        tong = lambda i, e: ('<m:nary><m:naryPr><m:chr m:val="∑"/><m:limLoc m:val="undOvr"/>'
                             '<m:supHide m:val="1"/></m:naryPr>'
                             f'<m:sub>{r(i)}</m:sub><m:sup/><m:e>{e}</m:e></m:nary>')
        wui, vi, pu = sub(r("w"), r("ui")), sub(r("v"), r("i")), sub(r("p"), r("u"))
        abs_ = lambda x: r("|") + x + r("|")
        if ten == "rocchio":
            x = pu + r(" = ") + frac(tong("i", wui + r(" ") + vi), tong("i", abs_(wui)))
        elif ten == "cos":
            cs = frac(pu + r(" · ") + vi, r("‖") + pu + r("‖ ‖") + vi + r("‖"))
            x = r("điểm(u, i) = ") + frac(r("1 + cos(") + pu + r(", ") + vi + r(")"), r("2")) \
                + r(" ,   cos(") + pu + r(", ") + vi + r(") = ") + cs
        else:
            x = r("F(S) = ") + tong("i∈S", r("điểm(u, i)")) + r(" − λ ") \
                + frac(r("|kcal(S) − E|"), r("E")) + r(" − μ ") \
                + tong("m", frac(abs_(sub(r("q"), r("m")) + r("(S) − ") + sub(r("T"), r("m"))),
                                 sub(r("T"), r("m"))))
        e = p()
        e.insert(0, parse_xml(f'<w:pPr {nsdecls("w")}><w:spacing w:before="60" w:after="60"/>'
                              '<w:ind w:firstLine="0"/><w:jc w:val="center"/></w:pPr>'))
        for con in list(e)[1:]:
            e.remove(con)
        e.append(parse_xml(f'<m:oMathPara {NOW} {nsdecls("w")}><m:oMath>{x}</m:oMath></m:oMathPara>'))
        return e

    def khoi(ds):
        kq = []
        for k in ds:
            if k[0] == "n":
                kq.append(p(k[1]))
            elif k[0] == "b":
                kq.append(gach(k[1]))
            elif k[0] in ("h2", "h3"):
                kq.append(p(k[1], "Heading" + k[0][1]))
            elif k[0] == "img":
                kq += [anh(k[1], k[2], k[3]), ten_hinh(k[3])]
            elif k[0] == "ct":
                kq.append(cong_thuc(k[1]))
            elif k[0] == "tb":
                rong = [round(c * 567) for c in k[2]]
                rong[0] += RONG - sum(rong)
                b = bang(k[3], rong, k[4])
                if len(k[3]) <= 8:      # bảng ngắn thì không để đứt sang trang
                    for h in b.findall(qn("w:tr"))[:-1]:
                        for e in h.iter(qn("w:p")):
                            e.pPr.find(qn("w:pStyle")).addnext(OxmlElement("w:keepNext"))
                kq += [ten_bang(k[1]), b]
        # đoạn dẫn vào gạch đầu dòng, công thức, bảng thì đi liền với chúng
        for a, b in zip(kq, kq[1:]):
            chu = "".join(t.text or "" for t in a.iter(qn("w:t")))
            if a.tag == qn("w:p") and chu.endswith(":") and a.find(qn("w:pPr")) is None:
                pr = OxmlElement("w:pPr"); pr.append(OxmlElement("w:keepNext")); a.insert(0, pr)
        return kq

    def dat_chu(e, chu):
        rs = e.findall(qn("w:r"))
        giu = next(r for r in rs if r.find(qn("w:t")) is not None)
        for r in rs:
            if r is not giu and r.find(qn("w:t")) is not None:
                e.remove(r)
        ts = giu.findall(qn("w:t"))
        for t in ts[1:]:
            giu.remove(t)
        ts[0].text = chu
        ts[0].set(qn("xml:space"), "preserve")

    chu_cua = lambda e: "".join(t.text or "" for t in e.iter(qn("w:t")))
    i_ = lambda n: list(body).index(n)

    # ── 1. Câu chữ ──
    for i, cu, moi in g.SUA:
        s = chu_cua(P[i])
        if cu and cu not in s:
            raise SystemExit(f"đoạn {i} không có: {cu[:70]}")
        dat_chu(P[i], s.replace(cu, moi) if cu else moi)
    for i in g.XOA:
        body.remove(P[i])
    for i, c in g.THEM_CONG_CU:
        P[i].addnext(gach(c))

    # mục a riêng của phần phương pháp: đánh lại từ a
    num0 = d.part.numbering_part.element
    n0 = max(int(x.get(qn("w:numId"))) for x in num0.findall(qn("w:num"))) + 1
    num0.findall(qn("w:num"))[-1].addnext(parse_xml(
        f'<w:num {nsdecls("w")} w:numId="{n0}"><w:abstractNumId w:val="{a_cua(d, num0)}"/>'
        '<w:lvlOverride w:ilvl="0"><w:startOverride w:val="1"/></w:lvlOverride></w:num>'))
    P[220].get_or_add_pPr().find(qn("w:pStyle")).addnext(parse_xml(
        f'<w:numPr {nsdecls("w")}><w:ilvl w:val="0"/><w:numId w:val="{n0}"/></w:numPr>'))

    # ── 2. Chữ viết tắt ──
    T[0].addprevious(b0 := bang([("STT", "Chữ viết tắt", "Giải nghĩa")] + [
        (str(i), *x) for i, x in enumerate(g.VT_VIET, 1)], [800, 2400, 5872], (0,)))
    T[1].addprevious(b1 := bang([("STT", "Chữ viết tắt", "Giải nghĩa", "Nghĩa tiếng Việt")] + [
        (str(i), *x) for i, x in enumerate(g.VT_ANH, 1)], [800, 1500, 3386, 3386], (0,)))
    body.remove(T[0]); body.remove(T[1])
    for i in (186, 188, 189):
        body.remove(P[i])

    # ── 3. Chương 1 ──
    T[2].remove(T[2].findall(qn("w:tr"))[3])
    for e in list(body)[i_(P[355]) + 1:i_(P[363])]:
        body.remove(e)
    ds = khoi(g.SO_SANH_LOI) + [ten_bang("So sánh chức năng của đề tài với các ứng dụng khác"),
        bang([g.SO_SANH_DAU] + g.SO_SANH, [3472, 1700, 1950, 1950], (1, 2, 3), mau=True)] \
        + khoi(g.SO_SANH_SAU)
    for e in ds:
        P[363].addprevious(e)
    CH = {s[0]: s for s in us_data.STORIES}

    def viet_o(tc, dong):
        for x in tc.findall(qn("w:p")):
            tc.remove(x)
        for c, dam in dong:
            tc.append(e := p(c, "BngNidung", jc="left", dam=dam, o=True))
            e.pPr.find(qn("w:jc")).addprevious(parse_xml(
                f'<w:spacing {nsdecls("w")} w:before="20" w:after="10" w:line="276" w:lineRule="auto"/>'))
    for t in T[5:23]:
        hang = t.findall(qn("w:tr"))
        ten = chu_cua(hang[1].findall(qn("w:tc"))[0])
        s = CH[TEN_US.get(ten, ten)]
        viet_o(hang[0].find(qn("w:tc")), [(f"Với tư cách là {s[3]}", False),
               (f"Tôi muốn {s[4]}", False), (f"Để {s[5]}", False)])
        o1, o2 = hang[2].findall(qn("w:tc"))
        # nhãn cột đứng riêng một hàng, dính với hàng nội dung ở dưới
        nhan = copy.deepcopy(hang[2])
        n1, n2 = nhan.findall(qn("w:tc"))
        viet_o(n1, [("Yêu cầu người dùng", True)])
        viet_o(n2, [("Tiêu chuẩn chấp nhận", True)])
        hang[2].addprevious(nhan)
        hang.insert(2, nhan)
        for h in hang[2:3]:
            for e in h.iter(qn("w:p")):
                if e.pPr.find(qn("w:keepNext")) is None:
                    e.pPr.find(qn("w:pStyle")).addnext(OxmlElement("w:keepNext"))
        viet_o(o1, [(s[6], False)])
        viet_o(o2, [("– " + x, False) for x in s[7]]
               + [("Ràng buộc dữ liệu", True)] + [("– " + x, False) for x in s[8]])
        # cột tiêu chuẩn dài gấp nhiều lần cột yêu cầu: chia lại bề rộng
        gs = t.tblGrid.findall(qn("w:gridCol"))
        for x, w in zip(gs, (3000, 6072)):
            x.set(qn("w:w"), str(w))
        for h in hang[1:]:
            for tc, w in zip(h.findall(qn("w:tc")), (3000, 6072)):
                tc.tcPr.find(qn("w:tcW")).set(qn("w:w"), str(w))

    # ── 4. Bảng 2.1–2.3 ──
    def o_chu(tc, chu):
        dat_chu(tc.find(qn("w:p")), chu)
        for x in tc.findall(qn("w:p"))[1:]:
            tc.remove(x)
    for h in T[23].findall(qn("w:tr"))[1:]:
        c = h.findall(qn("w:tc"))
        v, r_ = g.VAO_RA[chu_cua(c[1])]
        o_chu(c[2], v); o_chu(c[3], r_)
    for c, chu in zip(T[23].find(qn("w:tr")).findall(qn("w:tc")),
                      ("STT", "Hoạt động", "Dữ liệu vào", "Dữ liệu ra", "Người thực hiện")):
        o_chu(c, chu)
    for t, vi in ((T[24], 6), (T[25], 4)):
        for h in t.findall(qn("w:tr"))[1:]:
            c = h.findall(qn("w:tc"))
            o_chu(c[2], CH[chu_cua(c[1])][vi])
    dat_chu(P[415], g.NGHIEP_VU[0])
    body.remove(P[416]); body.remove(P[417])

    # ── 5. Dựng lại phần còn lại của Chương 2 ──
    lay = {i: P[i] for i in (426, 428, 429, 430, 503, 504, 505, 506, 507, 508, 509, 514)}
    ket = P[570]
    vung = list(body)[i_(P[426]):i_(ket)]
    ten_uc = [chu_cua(x) for x in vung[:i_(P[503]) - i_(P[426])]
              if x.tag == qn("w:p") and x.pPr is not None and x.pPr.pStyle is not None
              and x.pPr.pStyle.val == "Heading4"]
    assert len(ten_uc) == 18, len(ten_uc)
    for e in vung:
        body.remove(e)
    moi = [lay[426], anh("chuong2/usecase", 16.0, "Sơ đồ Usecase"), lay[428], lay[429], lay[430]]
    for n, ten in enumerate(ten_uc, 1):
        chinh, phu = kb.KICH_BAN[f"FC{n:02d}"]
        s = CH[ten]
        dong = [("Use case", ten), ("Tác nhân", s[1]),
                ("Mô tả", s[4][0].upper() + s[4][1:]),
                ("Luồng chính", [f"{i}. {x}" for i, x in enumerate(chinh, 1)]),
                ("Luồng thay thế và ngoại lệ", phu)]
        moi += [h4(ten, ngat=True), ten_bang(f"Kịch bản usecase {ten}"),
                (nen if n not in CHU_THUONG else (lambda x: x))(
                    bang(dong, [1700, 7372], dau=False, dam_cot=(0,))),
                anh(f"hoat_dong/AD{n:02d}", 7.0, f"Sơ đồ hoạt động use case {ten}"),
                ten_hinh(f"Sơ đồ hoạt động {ten}")]
    lay[514].pPr.find(qn("w:pStyle")).addnext(OxmlElement("w:pageBreakBefore"))
    moi += [lay[514]]
    bang_csdl = [t for t, _ in g.BANG_CSDL]
    for n, sd in enumerate(TUAN_TU, 1):
        ma, chuoi = sd[0], json.dumps(sd, ensure_ascii=False, default=str)
        ten = ten_uc[n - 1]
        moi += [h4(ten, ngat=n > 1), p(kb.TUAN_TU_MO_TA[ma]),
                anh(f"tuan_tu/{ma}", 10.0, f"Sơ đồ tuần tự use case {ten}"),
                ten_hinh(f"Sơ đồ tuần tự usecase {ten}")]
        dan = p("Các thành phần tham gia:", giu=True)
        dan.pPr.append(parse_xml(f'<w:spacing {nsdecls("w")} w:before="60"/>'))
        moi.append(dan)
        for _, lop in sd[2]:
            if lop in g.VAI_TRO:
                moi.append(gach(f"{lop}: {g.VAI_TRO[lop]}."))
            elif lop == "CSDL":
                bs = [b for b in bang_csdl if re.search(rf"\b{b}\b", chuoi)]
                moi.append(gach("Cơ sở dữ liệu: " + (", ".join(bs) or "các bảng liên quan") + "."))
            elif lop:
                moi.append(gach(f"{lop}: nhận thao tác của {'quản trị viên' if s_qt(n) else 'người dùng'} và hiển thị kết quả."))
    lay[505].pPr.find(qn("w:pStyle")).addnext(OxmlElement("w:pageBreakBefore"))
    moi += [lay[505], lay[506]] + khoi(g.LOP)
    # CSDL
    moi += [h2("Thiết kế cơ sở dữ liệu"), h3("Tổng quan lược đồ"), p(g.CSDL_MO), lay[508]] \
        + khoi(g.CSDL_NGUYEN_TAC) \
        + [ten_bang("Các bảng của cơ sở dữ liệu"),
           nen(bang([("STT", "Tên bảng", "Nội dung lưu trữ")] + [
               (str(i), *x) for i, x in enumerate(g.BANG_CSDL, 1)], [800, 2700, 5572], (0,)), 312, 30),
           h3("Ràng buộc toàn vẹn")] + khoi(g.RANG_BUOC) \
        + [h3("Sơ đồ thực thể – liên kết"),
           p("Sơ đồ dưới đây thể hiện 25 bảng cùng khóa chính, khóa ngoại và quan hệ giữa chúng. "
             "Bảng người dùng và bảng món ăn là hai trung tâm: phần lớn quan hệ xuất phát từ hai bảng này. "
             "Có thể đọc sơ đồ theo bốn nhóm:"),
           gach("Người dùng và sức khỏe: tài khoản, phiên đăng nhập, hồ sơ sức khỏe, cân nặng, bệnh lý đã khai."),
           gach("Món ăn và quy tắc: món, nhóm món, dinh dưỡng, nhãn, bệnh lý và quy tắc của từng bệnh lý."),
           gach("Thực đơn và phản hồi: thực đơn ngày, món trong thực đơn, nhật ký, đánh giá, lượt vuốt."),
           gach("Học máy: hồ sơ sở thích, mẫu huấn luyện, mô hình và kết quả đánh giá."),
           lay[509]]
    # trang ngang cho ERD
    sect_goc = ket.pPr.find(qn("w:sectPr"))

    def ngat_phan(ngang):
        s = copy.deepcopy(sect_goc)
        if ngang:
            sz = s.find(qn("w:pgSz"))
            sz.set(qn("w:w"), "16834"); sz.set(qn("w:h"), "11909"); sz.set(qn("w:orient"), "landscape")
            m = s.find(qn("w:pgMar"))
            for k, v in (("top", 1418), ("bottom", 1134), ("left", 1418), ("right", 1418)):
                m.set(qn("w:" + k), str(v))
        return s
    moi[-1].get_or_add_pPr().append(ngat_phan(False))
    hinh_erd = ten_hinh("Sơ đồ thực thể – liên kết của hệ thống")
    hinh_erd.pPr.append(ngat_phan(True))
    moi += [anh("chuong2/erd", 24.4, "Sơ đồ thực thể – liên kết"), hinh_erd]
    moi += [h3("Cấu trúc các bảng chính"),
            p("Phần này mô tả tám bảng cốt lõi, đủ để theo dõi một lượt sinh thực đơn từ hồ sơ người dùng tới "
              "món ăn. Ký hiệu PK là khóa chính, FK là khóa ngoại, UQ là khóa duy nhất.")]
    theo = {}
    for x in cot:
        theo.setdefault(x[0], []).append(x)
    for b, y in g.COT.items():
        dong = [("Cột", "Kiểu dữ liệu", "Khóa", "Trống", "Ý nghĩa")]
        for _, c, kieu, null, khoa, *_r in theo[b]:
            dong.append((c, doi_kieu(kieu), khoa_vn(khoa, (b, c) in fk), "Có" if doi_null(null) else "Không", y[c]))
        moi += [ten_bang(f"Cấu trúc bảng {b} ({g.TEN_BANG[b]})"),
                nen(bang(dong, [2750, 1920, 800, 920, 2682], (2, 3)))]
    gd = h2("Phác thảo giao diện")
    moi += [gd, lay[504]] + khoi(g.ML)
    for e in moi:
        ket.addprevious(e)

    # ── 6. Chương 3 ──
    MAN = ["tai_khoan", "khao_sat_ho_so", "han_muc", "khao_sat_khau_vi", "thuc_don",
           "chi_tiet_mon", "nhat_ky", "ho_so", "tien_trinh"]
    MD = {"tai_khoan": 12, "khao_sat_ho_so": 14, "han_muc": 12, "khao_sat_khau_vi": 15}
    for n, m in enumerate(MAN):
        tieu, hinh, cap = P[618 + 3 * n], P[619 + 3 * n], P[620 + 3 * n]
        if n:
            tieu.get_or_add_pPr()
            ks = tieu.pPr.find(qn("w:pStyle"))
            ks.addnext(OxmlElement("w:pageBreakBefore"))
        hinh.addprevious(anh("giaodien/" + m, MD.get(m, 7), chu_cua(tieu)))
        body.remove(hinh)
        sau_hinh = [p(g.MO_TA_MAN[m])] + (khoi(g.BANG_VUOT) if m == "khao_sat_khau_vi" else [])
        for e in reversed(sau_hinh):
            cap.addnext(e)
    sau = P[644].getnext()
    for ten, chu in (g.QUAN_TRI, g.GIONG_NOI):
        sau.addnext(p(chu)); sau.addnext(h3(ten))
    # đoạn trống thừa
    for i in (567, 568, 569, 645, 646, 647, 648, 678, 679, 680):
        e = P[i]
        if e.getparent() is not None and not chu_cua(e).strip() and e.find(".//" + qn("w:sectPr")) is None:
            body.remove(e)

    # tiêu đề phần đầu: ngắt trang bằng thuộc tính, không bằng dấu ngắt rời
    # (dấu ngắt rời sinh trang trắng khi phần trước vừa kín trang)
    for e in list(body.iterchildren(qn("w:p"))):
        if e.pPr is None or e.pPr.pStyle is None or e.pPr.pStyle.val != "ML-M-KLHPT":
            continue
        ngat = [r for r in e.findall(qn("w:r"))
                if (b := r.find(qn("w:br"))) is not None and b.get(qn("w:type")) == "page"]
        if not ngat:
            continue
        for r in ngat:
            e.remove(r)
        dich = e
        if not chu_cua(e).strip():
            dich = e.getnext(); body.remove(e)
        while (tr := dich.getprevious()) is not None and tr.tag == qn("w:p") \
                and len(tr.findall(qn("w:r"))) == 0 and tr.find(".//" + qn("w:sectPr")) is None:
            body.remove(tr)
        dich.pPr.find(qn("w:pStyle")).addnext(OxmlElement("w:pageBreakBefore"))

    # mục tham khảo rỗng (hiện thành "[22].") và đoạn trống ở cuối tài liệu
    for e in reversed(list(body.iterchildren(qn("w:p")))):
        if chu_cua(e).strip():
            break
        if e.find(".//" + qn("w:sectPr")) is None:
            body.remove(e)
        elif e.pPr.find(qn("w:pStyle")) is not None:
            e.pPr.remove(e.pPr.find(qn("w:pStyle")))    # giữ ngắt phần, bỏ đánh số
    for i in (700, 701, 702):   # địa chỉ web dài: căn trái kẻo chữ giãn
        pr = P[i].get_or_add_pPr()
        if pr.find(qn("w:jc")) is None:
            pr.append(parse_xml(f'<w:jc {nsdecls("w")} w:val="left"/>'))
        else:
            pr.find(qn("w:jc")).set(qn("w:val"), "left")

    # ── 7. Định dạng chung ──
    st = {s.style_id: s.element for s in d.styles}
    num = d.part.numbering_part.element
    ab = max(int(x.get(qn("w:abstractNumId"))) for x in num.findall(qn("w:abstractNum"))) + 1
    nid = max(int(x.get(qn("w:numId"))) for x in num.findall(qn("w:num"))) + 1
    num.findall(qn("w:abstractNum"))[-1].addnext(parse_xml(
        f'<w:abstractNum {nsdecls("w")} w:abstractNumId="{ab}"><w:multiLevelType w:val="hybridMultilevel"/>'
        '<w:lvl w:ilvl="0"><w:start w:val="1"/><w:numFmt w:val="bullet"/><w:lvlText w:val="-"/>'
        '<w:lvlJc w:val="left"/><w:pPr><w:ind w:left="823" w:hanging="283"/></w:pPr><w:rPr>'
        '<w:rFonts w:ascii="Times New Roman" w:hAnsi="Times New Roman" w:cs="Times New Roman" w:hint="default"/>'
        '</w:rPr></w:lvl></w:abstractNum>'))
    num.findall(qn("w:num"))[-1].addnext(parse_xml(
        f'<w:num {nsdecls("w")} w:numId="{nid}"><w:abstractNumId w:val="{ab}"/></w:num>'))
    for k in ("TOC1", "TOC2", "TOC3", "TOC4"):   # danh mục bảng, hình cũng dùng TOC1
        x = st[k].pPr.find(qn("w:spacing"))
        x.set(qn("w:after"), "50"); x.set(qn("w:line"), "288"); x.set(qn("w:lineRule"), "auto")
    pr = st["NormalBullet"].get_or_add_pPr()
    for x in ("w:numPr", "w:ind"):
        if pr.find(qn(x)) is not None:
            pr.remove(pr.find(qn(x)))
    pr.insert(0, parse_xml(f'<w:numPr {nsdecls("w")}><w:numId w:val="{nid}"/></w:numPr>'))
    sp = pr.find(qn("w:spacing"))
    ind = parse_xml(f'<w:ind {nsdecls("w")} w:left="823" w:hanging="283"/>')
    sp.addnext(ind) if sp is not None else pr.append(ind)

    for t in body.iter(qn("w:tbl")):
        hang = t.findall(qn("w:tr"))
        o_dau = [chu_cua(c).strip() for c in hang[0].findall(qn("w:tc"))]
        lap = len(o_dau) >= 3 and len(hang) > 3
        for n, h in enumerate(hang):
            tp = h.find(qn("w:trPr"))
            if tp is None:
                tp = OxmlElement("w:trPr")
                truoc = h.find(qn("w:tblPrEx"))
                truoc.addnext(tp) if truoc is not None else h.insert(0, tp)
            if tp.find(qn("w:cantSplit")) is None and not (o_dau[0].startswith("Với tư cách") and n == 3):
                tp.insert(0, OxmlElement("w:cantSplit"))
            if n == 0 and lap and tp.find(qn("w:tblHeader")) is None:
                tp.append(OxmlElement("w:tblHeader"))
        if o_dau[0].upper() == "STT":
            gs = t.tblGrid.findall(qn("w:gridCol"))
            them = 800 - int(gs[0].get(qn("w:w")))
            if 0 < them < 300:
                j = max(range(len(gs)), key=lambda k: int(gs[k].get(qn("w:w"))))
                for k, v in ((0, them), (j, -them)):
                    moi_w = str(int(gs[k].get(qn("w:w"))) + v)
                    gs[k].set(qn("w:w"), moi_w)
                    for h in hang:
                        h.findall(qn("w:tc"))[k].tcPr.find(qn("w:tcW")).set(qn("w:w"), moi_w)
    # đầu trang hai dòng: nâng lên khỏi thân bài
    for s in body.iter(qn("w:sectPr")):
        m = s.find(qn("w:pgMar"))
        if m.get(qn("w:header")) == "907":
            m.set(qn("w:header"), "567")
    for x in list(body.iter(qn("w:lastRenderedPageBreak"))):
        x.getparent().remove(x)
    # quan hệ không còn ai trỏ tới (ảnh cũ, chân trang cũ)
    from lxml import etree
    xml = etree.tostring(d.element, encoding="unicode")
    con = set(re.findall(r'r:(?:id|embed|link|pict)="(rId\d+)"', xml))
    for r, q in list(d.part.rels.items()):
        if r not in con and re.search(r"/(image|header|footer)$", q.reltype):
            del d.part.rels[r]
    d.save(ra)


def a_cua(d, num) -> str:
    """abstractNum mà style "Mục a" đang dùng."""
    st = next(s.element for s in d.styles if s.style_id == "Mca")
    nid = st.find(f".//{qn('w:numId')}").get(qn("w:val"))
    n = next(x for x in num.findall(qn("w:num")) if x.get(qn("w:numId")) == nid)
    return n.find(qn("w:abstractNumId")).get(qn("w:val"))


def s_qt(n: int) -> bool:
    return n >= 14


def doi_kieu(k: str) -> str:
    k = k.upper()
    m = re.match(r"ENUM", k)
    return "ENUM" if m else re.sub(r"\s+UNSIGNED", "", k)


def doi_null(x) -> bool:
    return x is True or str(x).upper() in ("YES", "NULL", "TRUE", "1")


def khoa_vn(k: str, la_fk: bool) -> str:
    ds = [{"PRI": "PK", "UNI": "UQ"}.get(str(k or "").upper()), "FK" if la_fk else None]
    return ", ".join(x for x in ds if x)


if __name__ == "__main__":
    main()
