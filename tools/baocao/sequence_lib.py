# -*- coding: utf-8 -*-
"""Dựng một sơ đồ tuần tự StarUML từ kịch bản trong `sequence_data.py`."""
from __future__ import annotations

import functools
import math
import pathlib
import re

import uml_lib as ul
from uml_lib import tro

# Bề ngang sơ đồ do chữ quyết định. Arial Narrow 16 rộng ngang Arial 13 mà
# cao hơn gần một phần tư, nên in vừa khổ A4 vẫn đọc được.
FONT = "Arial Narrow;16;0"
FONT_DAM = "Arial Narrow;16;1"
_phong: dict = {}


def rong_chu(s: str, dam: bool = False) -> float:
    if dam not in _phong:
        from PIL import ImageFont
        ten = "ARIALNB.TTF" if dam else "ARIALN.TTF"
        _phong[dam] = ImageFont.truetype(rf"C:\Windows\Fonts\{ten}", 16)
    return _phong[dam].getlength(s)


GOC = pathlib.Path(__file__).resolve().parents[2]
TREN = 40          # StarUML ghim đường đời ở y = 40
CAO_TEN = 40       # chiều cao ô tên
BUOC = 29          # khoảng cách giữa hai thông điệp
# Sơ đồ ít thông điệp thì giãn ra cho đầy trang báo cáo.
BUOC_RIENG = {'SD01': 46,
              'SD02': 41,
              'SD03': 37,
              'SD04': 45,
              'SD05': 46,
              'SD06': 31,
              'SD07': 46,
              'SD08': 38,
              'SD09': 46,
              'SD10': 46,
              'SD11': 46,
              'SD12': 46,
              'SD13': 46,
              'SD14': 34,
              'SD16': 46,
              'SD17': 46}
TT = 14            # bề ngang thanh kích hoạt
TU = 30            # độ nhô của thông điệp tự gọi


def doc(kich_ban: str) -> list[tuple]:
    ra = []
    for d in kich_ban.strip().splitlines():
        d = d.strip()
        if d == "end":
            ra.append(("end",))
        elif m := re.fullmatch(r"(alt|opt|loop|else): (.+)", d):
            ra.append(m.groups())
        elif m := re.fullmatch(r"(\w+) =: (.+)", d):
            ra.append(("tu", m[1], m[1], m[2]))
        elif m := re.fullmatch(r"(\w+) > (\w+): (.+)", d):
            ra.append(("goi", m[1], m[2], m[3]))
        elif m := re.fullmatch(r"(\w+) < (\w+): (.+)", d):
            ra.append(("tra", m[2], m[1], m[3]))
        else:
            raise ValueError(f"không hiểu dòng: {d!r}")
    return ra


# ── Đối chiếu tên với mã ──────────────────────────────────────────────────

@functools.cache
def _ma_nguon():
    cs = "\n".join(p.read_text(encoding="utf-8-sig")
                   for p in (GOC / "backend").rglob("*.cs")
                   if not {"obj", "bin"} & set(p.parts))
    ep = set()
    for tep in re.split(r"(?=\[Route\()", cs):
        goc = re.match(r'\[Route\("([^"]*)"\)\]', tep)
        if goc:
            for v, d in re.findall(r'\[Http(\w+)(?:\("([^"]*)"\))?\]', tep):
                ep.add((v.upper(), _chuan(f"{goc[1]}/{d}")))
    ml = (GOC / "ml/api.py").read_text(encoding="utf-8")
    ep |= {("POST", _chuan(d))
           for d in re.findall(r'@app\.post\(\s*"([^"]+)"', ml)}
    bang = set(re.findall(r"CREATE TABLE (?:IF NOT EXISTS )?`?(\w+)",
                          (GOC / "db/schema.sql").read_text(encoding="utf-8")))
    return cs, ep, bang


def _chuan(d: str) -> str:
    d = re.sub(r"^/?(api/)?v1/", "/", "/" + d.strip("/"))
    return re.sub(r"\{[^}]*\}", "{}", d.split("?")[0]).rstrip("/")


def kiem_ten(doi, viec) -> list[str]:
    cs, ep, bang = _ma_nguon()
    loi = []
    for _k, t in doi:
        if re.fullmatch(r"[A-Z][A-Za-z]+", t) and t != "CSDL" \
                and not re.search(rf"\bclass {t}\b", cs):
            loi.append(f"không có lớp {t} trong backend")
    for v in viec:
        chu = v[-1]
        for m in re.finditer(r"\b(GET|POST|PUT|PATCH|DELETE) (/\S+)", chu):
            if (m[1], _chuan(m[2])) not in ep:
                loi.append(f"không có endpoint {m[0]}")
        for m in re.findall(r"\b[A-Z]{3,}(?:_[A-Z]+)+\b", chu):
            if f'"{m}"' not in cs:
                loi.append(f"không có mã lỗi {m}")
        for m in re.findall(r"\b[a-z]+(?:_[a-z]+)+\b", chu):
            if m not in bang:
                loi.append(f"không có bảng {m}")
        for m in re.findall(r"\b([A-Z][A-Za-z]+Async)\(", chu):
            if not re.search(rf"\b{m}\b", cs):
                loi.append(f"không có hàm {m}")
    return loi


def kiem_goi_tra(viec) -> list[str]:
    """Mỗi nhánh phải trả đúng ngăn xếp gọi, và khung phải đóng đủ."""
    loi, nx, khung = [], [], []
    for v in viec:
        if v[0] == "goi":
            if nx and v[1] != "U" and nx[-1][1] != v[1]:
                loi.append(f"“{v[3]}”: {v[1]} gọi khi chưa tới lượt")
            nx.append((v[1], v[2]))
        elif v[0] == "tu":
            if nx and nx[-1][1] != v[1]:
                loi.append(f"“{v[3]}”: {v[1]} tự xử lý khi chưa tới lượt")
        elif v[0] == "tra":
            if v[2] == "U":              # màn hình hiện kết quả
                nx = [] if len(nx) <= 1 else nx
            if v[2] == "U" and not nx:
                continue
            if not nx or nx[-1] != (v[2], v[1]):
                loi.append(f"“{v[3]}”: trả lời không khớp lời gọi")
            else:
                nx.pop()
        elif v[0] in ("alt", "opt", "loop"):
            khung.append((v[0], list(nx)))
        elif v[0] == "else":
            if not khung or khung[-1][0] != "alt":
                loi.append("else nằm ngoài alt")
            else:
                nx = list(khung[-1][1])
        elif khung:
            khung.pop()
        else:
            loi.append("end thừa")
    if khung:
        loi.append("thiếu end")
    return loi


# ── Bố cục ────────────────────────────────────────────────────────────────

def _bo_cuc(doi, viec, ten_u):
    ten = {k: (t or ten_u) for k, t in doi}
    thu_tu = [k for k, _ in doi]
    vt = {k: i for i, k in enumerate(thu_tu)}
    rong = {k: max(76, round(rong_chu(": " + ten[k], True)) + 22) for k in thu_tu}
    # Khung rộng dần vào trong; điều kiện nằm bên trái đường đời tác nhân.
    dk = [rong_chu(f"[{v[1]}]") for v in viec
          if v[0] in ("alt", "else", "opt", "loop")]
    khe = [(rong[a] + rong[b]) / 2 + 18 for a, b in zip(thu_tu, thu_tu[1:])]
    so = 0
    rang = []
    for v in viec:
        if v[0] not in ("goi", "tra", "tu"):
            continue
        so += 1
        w = rong_chu(f"{so} : {v[3]}")
        a, b = sorted((vt[v[1]], vt[v[2]]))
        if v[0] == "tu":
            rang.append((a, a + 1, w + TU + TT / 2 + 20))
        else:
            rang.append((a, b, w + TT + 22))
    rang.sort(key=lambda r: r[1] - r[0])
    for a, b, w in rang:
        b = min(b, len(khe))
        thieu = w - sum(khe[a:b])
        if thieu > 0:
            for i in range(a, b):
                khe[i] += thieu / (b - a)
    x = 34 + max([rong[thu_tu[0]] / 2] + [w + 36 for w in dk])
    tam = {}
    for i, k in enumerate(thu_tu):
        tam[k] = round(x)
        x += khe[i] if i < len(khe) else 0
    phai = tam[thu_tu[-1]] + rong[thu_tu[-1]] / 2 + 30
    return ten, rong, tam, round(phai)


def dung_tuan_tu(xg, cha, ma, ten_uc, doi, kich_ban, tac_nhan, actor, bao):
    viec = doc(kich_ban)
    ten_u = tac_nhan.split(", ")[0]
    for x in kiem_ten(doi, viec) + kiem_goi_tra(viec):
        bao(f"{ma}: {x}")
    ten, rong, tam, phai = _bo_cuc(doi, viec, ten_u)

    col = xg.tao("UMLCollaboration", cha, name=f"{ma} — {ten_uc}",
                 attributes=[])
    inter = xg.tao("UMLInteraction", col["_id"], name=ma)
    dia = xg.tao("UMLSequenceDiagram", inter["_id"], name=ma)

    # Chạy kịch bản một lượt để có toạ độ y của từng việc và từng khung.
    y = TREN + CAO_TEN + 6
    tin, khung, mo = [], [], []
    for v in viec:
        if v[0] in ("alt", "opt", "loop"):
            y += 10
            k = {"loai": v[0], "y": y, "sau": len(mo), "o": [(v[1], y + 23)]}
            y += 30
            khung.append(k)
            mo.append(k)
        elif v[0] == "else":
            y += 16
            mo[-1]["o"].append((v[1], y))
            y += 12
        elif v[0] == "end":
            y += 16
            mo.pop()["day"] = y
        else:
            y += BUOC_RIENG.get(ma, BUOC)
            tin.append([v, y])
            if v[0] == "tu":
                y += 20
    day = y + 26

    # Thanh kích hoạt kéo từ lời gọi tới lời trả cuối cùng của lượt gọi đó.
    cao_kh = {}
    for i, (v, y0) in enumerate(tin):
        if v[0] != "goi":
            continue
        cuoi = y0 + 25
        for w, y1 in tin[i + 1:]:
            if w[0] == "goi" and w[2] == v[2]:
                break
            if v[2] in (w[1], w[2]):
                cuoi = max(cuoi, y1 + (24 if w[0] == "tu" else 0))
        cao_kh[i] = cuoi - y0 + 4

    views = []
    frame = xg.tao("UMLFrameView", dia["_id"], model=tro(dia["_id"]),
                   font=FONT, left=8, top=8, width=phai - 8, height=day - 8)
    n1 = xg.tao("LabelView", frame["_id"], font=FONT, text=ma, left=40,
                top=13, width=60, height=13)
    n2 = xg.tao("LabelView", frame["_id"], font=FONT_DAM, text="sd",
                left=13, top=13, width=16, height=13)
    frame.update(subViews=[n1, n2], nameLabel=tro(n1["_id"]),
                 frameTypeLabel=tro(n2["_id"]))
    views.append(frame)

    song, dong_doi, m_cua = {}, [], {}
    for k, _t in doi:
        role = xg.tao("UMLAttribute", col["_id"], name=f"vai{len(m_cua) + 1}",
                      type=tro(actor[ten_u]) if k == "U" else ten[k])
        col["attributes"].append(role)
        lf = xg.tao("UMLLifeline", inter["_id"], name="",
                    represent=tro(role["_id"]), isMultiInstance=False)
        dong_doi.append(lf)
        m_cua[k] = lf["_id"]
        x0 = tam[k] - rong[k] / 2
        v = xg.tao("UMLSeqLifelineView", dia["_id"], model=tro(lf["_id"]),
                   font=FONT, left=x0, top=TREN, width=rong[k],
                   height=day - TREN - 14)
        n = xg.ngan_ten(v["_id"], lf["_id"], ": " + ten[k], x0, TREN, rong[k],
                        CAO_TEN, boc=False)
        lp = xg.tao("UMLLinePartView", v["_id"], model=tro(lf["_id"]),
                    font=FONT, left=tam[k], top=TREN + CAO_TEN, width=1,
                    height=day - TREN - 14 - CAO_TEN)
        v.update(subViews=[n, lp], nameCompartment=tro(n["_id"]),
                 linePart=tro(lp["_id"]))
        song[k] = lp["_id"]
        views.append(v)

    manh = []
    for k in khung:
        cf = xg.tao("UMLCombinedFragment", inter["_id"], name="",
                    interactionOperator=k["loai"], operands=[])
        x0, w = 18 + 8 * k["sau"], phai - 36 - 16 * k["sau"]
        v = xg.tao("UMLCombinedFragmentView", dia["_id"], model=tro(cf["_id"]),
                   font=FONT, left=x0, top=k["y"], width=w,
                   height=k["day"] - k["y"])
        a = xg.tao("LabelView", v["_id"], visible=False, font=FONT,
                   left=x0 + 40, top=k["y"] + 5, height=13)
        b = xg.tao("LabelView", v["_id"], font=FONT_DAM, text=k["loai"],
                   left=x0 + 5, top=k["y"] + 5, width=24, height=13)
        nganh = xg.tao("UMLInteractionOperandCompartmentView", v["_id"],
                       model=tro(cf["_id"]), font=FONT, left=x0,
                       top=k["y"] + 23, width=w, height=k["day"] - k["y"] - 23,
                       subViews=[])
        moc = [y0 for _g, y0 in k["o"]] + [k["day"]]
        for (g, y0), y1 in zip(k["o"], moc[1:]):
            op = xg.tao("UMLInteractionOperand", cf["_id"], name="", guard=g)
            cf["operands"].append(op)
            ov = xg.tao("UMLInteractionOperandView", nganh["_id"],
                        model=tro(op["_id"]), font=FONT, left=x0, top=y0,
                        width=w, height=y1 - y0)
            gl = xg.tao("LabelView", ov["_id"], font=FONT, text=f"[{g}]",
                        left=x0 + 20, top=y0 + 15, width=rong_chu(f"[{g}]"),
                        height=13)
            ov.update(subViews=[gl], guardLabel=tro(gl["_id"]))
            nganh["subViews"].append(ov)
        v.update(subViews=[a, b, nganh], nameLabel=tro(a["_id"]),
                 frameTypeLabel=tro(b["_id"]),
                 operandCompartment=tro(nganh["_id"]))
        manh.append(cf)
        views.append(v)

    ds_tin = []
    for i, (v, y0) in enumerate(tin):
        loai, a, b, chu = v
        m = xg.tao("UMLMessage", inter["_id"], name=chu,
                   source=tro(m_cua[a]), target=tro(m_cua[b]))
        if loai == "tra":
            m["messageSort"] = "reply"
        ds_tin.append(m)
        nhan = f"{i + 1} : {chu}"
        x1, x2 = tam[a], tam[b]
        if loai == "tu":
            t = x1 + TT / 2
            pts = [(t, y0), (t + TU, y0), (t + TU, y0 + 20), (t, y0 + 20)]
            cach, goc = rong_chu(nhan) / 2 + 8, math.pi / 2
        else:
            pts = [(x1, y0), (x2, y0)]
            cach, goc = 11, math.pi / 2 if x2 > x1 else -math.pi / 2
        mv = xg.tao("UMLSeqMessageView", dia["_id"], model=tro(m["_id"]),
                    font=FONT, head=tro(song[b]), tail=tro(song[a]),
                    lineStyle=0,
                    points=";".join(f"{round(x)}:{round(z)}" for x, z in pts))
        con = [xg.nhan_canh(mv["_id"], m["_id"], nhan, cach=cach, goc=goc),
               xg.nhan_canh(mv["_id"], m["_id"], cach=25),
               xg.nhan_canh(mv["_id"], m["_id"], goc=-math.pi / 2)]
        kh = xg.tao("UMLActivationView", mv["_id"], model=tro(m["_id"]),
                    font=FONT, visible=loai != "tra", left=x2 - TT / 2,
                    top=pts[-1][1], width=TT, height=cao_kh.get(i, 25))
        mv.update(subViews=con + [kh], nameLabel=tro(con[0]["_id"]),
                  stereotypeLabel=tro(con[1]["_id"]),
                  propertyLabel=tro(con[2]["_id"]), activation=tro(kh["_id"]))
        views.append(mv)

    dia["ownedViews"] = views
    inter.update(ownedElements=[dia], messages=ds_tin, participants=dong_doi,
                 fragments=manh)
    col["ownedElements"] = [inter]
    return col
