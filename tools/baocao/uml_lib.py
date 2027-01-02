# -*- coding: utf-8 -*-
"""Bố cục và phần tử StarUML cho sơ đồ hoạt động và sơ đồ tuần tự.

Tệp này không đọc cũng không ghi gì; `add_uml_diagrams.py` gọi nó.

Kích thước tối thiểu lấy từ `extensions/essential/uml/elements.js` của
StarUML 5.1: hành động 60×40, nút bắt đầu 20×20, nút kết thúc 26×26, hình
thoi 23×19. Ghi khối nhỏ hơn mức đó thì StarUML tự nở khối ra lúc mở và các
đường nối quanh nó trỏ lệch.
"""
from __future__ import annotations

import math
from dataclasses import dataclass

FONT = "Arial;13;0"
FONT_DAM = "Arial;13;1"
_phong: dict[bool, object] = {}


def rong_chu(s: str, dam: bool = False) -> float:
    if dam not in _phong:
        from PIL import ImageFont
        ten = "arialbd.ttf" if dam else "arial.ttf"
        _phong[dam] = ImageFont.truetype(rf"C:\Windows\Fonts\{ten}", 13)
    return _phong[dam].getlength(s)


def so_dong(s: str, rong: float) -> int:
    dong, cur = 1, ""
    for tu in s.split():
        thu = f"{cur} {tu}".strip()
        if rong_chu(thu, True) <= rong or not cur:
            cur = thu
        else:
            dong, cur = dong + 1, tu
    return dong


# ── Sơ đồ hoạt động: đặt chỗ ──────────────────────────────────────────────

RONG = 186        # bề ngang một hành động
BUOC_COT = 262    # tâm cột tới tâm cột
LE_LAN = 24       # lề trong một làn
TREN = 20
DAU_LAN = 22      # chiều cao phần tên làn
KHE = 26          # khe giữa hai hàng, chỗ cho mũi tên và nhãn


@dataclass
class O:
    ma: str
    loai: str
    cot: str
    hang: int
    chu: str
    x: float = 0
    y: float = 0
    w: int = 0
    h: int = 0

    @property
    def cx(self):
        return self.x + self.w / 2

    @property
    def cy(self):
        return self.y + self.h / 2


def dat_cho(khoi):
    """Trả về (ô theo mã, các làn (tên, x, rộng), chiều cao, kênh x, kênh y)."""
    o = {k[0]: O(k[0], k[1], k[2], k[3], k[4] if len(k) > 4 else "")
         for k in khoi}
    for b in o.values():
        if b.loai == "act":
            b.w, b.h = RONG, max(40, so_dong(b.chu, RONG - 14) * 13 + 14)
        else:
            b.w, b.h = {"bd": (20, 20), "kt": (26, 26)}.get(b.loai, (24, 20))
    cot = sorted({b.cot for b in o.values()})
    x_cot, lan, x = {}, [], TREN
    for ten in ("A", "S"):
        cs = [c for c in cot if c[0] == ten]
        rong = (len(cs) - 1) * BUOC_COT + RONG + 2 * LE_LAN
        for i, c in enumerate(cs):
            x_cot[c] = x + LE_LAN + RONG / 2 + i * BUOC_COT
        lan.append((ten, x, rong))
        x += rong
    hang = sorted({b.hang for b in o.values()})
    y, y_hang, kenh_y = TREN + DAU_LAN + 16, {}, []
    for h in hang:
        cao = max(b.h for b in o.values() if b.hang == h)
        kenh_y.append(y - KHE / 2 if y_hang else y - 8)
        y_hang[h] = y + cao / 2
        y += cao + KHE
    day = y - KHE + 20
    kenh_y.append(day - 10)
    for b in o.values():
        b.x = round(x_cot[b.cot] - b.w / 2)
        b.y = round(y_hang[b.hang] - b.h / 2)
    tam = sorted(x_cot.values())
    kenh_x = [tam[0] - RONG / 2 - 14, tam[-1] + RONG / 2 + 14]
    for a, b in zip(tam, tam[1:]):
        g = (a + b) / 2
        # Bỏ `g` khi nó trùng vạch ngăn hai làn: đường vẽ lên vạch sẽ khuất.
        kenh_x += [g - 14, g + 14]
        if all(abs(g - v[1]) > 8 for v in lan):
            kenh_x.append(g)
    return o, lan, round(day - TREN), sorted(kenh_x), kenh_y


# ── Sơ đồ hoạt động: đi đường ─────────────────────────────────────────────

def _cong(b: O):
    """Các điểm nối: (cạnh, x, y, phạt)."""
    ra = [("T", b.cx, b.y, 0), ("B", b.cx, b.y + b.h, 0),
          ("L", b.x, b.cy, 0), ("R", b.x + b.w, b.cy, 0)]
    if b.loai == "act":
        for d in (-56, 56):
            ra += [("T", b.cx + d, b.y, 9), ("B", b.cx + d, b.y + b.h, 9)]
        for d in (-10, 10):
            ra += [("L", b.x, b.cy + d, 9), ("R", b.x + b.w, b.cy + d, 9)]
    return [(c, round(x), round(y), p) for c, x, y, p in ra]


_HUONG = {"T": (0, -1), "B": (0, 1), "L": (-1, 0), "R": (1, 0)}


def _gon(pts):
    ra = [pts[0]]
    for p in pts[1:]:
        if p != ra[-1]:
            ra.append(p)
    i = 1
    while i < len(ra) - 1:
        a, b, c = ra[i - 1], ra[i], ra[i + 1]
        if (a[0] == b[0] == c[0]) or (a[1] == b[1] == c[1]):
            ra.pop(i)
        else:
            i += 1
    return ra


def _dung_huong(pts, c1, c2):
    if len(pts) < 2:
        return False
    for (a, b, c) in ((pts[0], pts[1], c1), (pts[-1], pts[-2], c2)):
        dx, dy = b[0] - a[0], b[1] - a[1]
        hx, hy = _HUONG[c]
        if dx * hx + dy * hy < 12:     # đoạn đầu phải rời khối đúng hướng
            return False
    return True


def _duong(p, q, kx, ky):
    (c1, x1, y1, _), (c2, x2, y2, _) = p, q
    d1, d2 = c1 in "TB", c2 in "TB"
    if x1 == x2 or y1 == y2:
        yield [(x1, y1), (x2, y2)]
    if d1 != d2:
        yield [(x1, y1), (x1, y2), (x2, y2)] if d1 else \
              [(x1, y1), (x2, y1), (x2, y2)]
        for x in kx:
            for y in ky:
                yield ([(x1, y1), (x1, y), (x, y), (x, y2), (x2, y2)] if d1
                       else [(x1, y1), (x, y1), (x, y), (x2, y), (x2, y2)])
    elif d1:
        for y in ky:
            yield [(x1, y1), (x1, y), (x2, y), (x2, y2)]
    else:
        for x in kx:
            yield [(x1, y1), (x, y1), (x, y2), (x2, y2)]


def _cham(a, b, o: O, dem: float) -> bool:
    x1, x2 = sorted((a[0], b[0]))
    y1, y2 = sorted((a[1], b[1]))
    return (x1 < o.x + o.w + dem and x2 > o.x - dem
            and y1 < o.y + o.h + dem and y2 > o.y - dem)


def _doan(pts):
    return list(zip(pts, pts[1:]))


def _trung(a, b, c, d) -> float:
    """Độ dài đoạn chồng lên nhau của hai đoạn cùng phương, cách < 5 px."""
    for i, j in ((0, 1), (1, 0)):
        if a[i] == b[i] and c[i] == d[i] and abs(a[i] - c[i]) < 5:
            lo = max(min(a[j], b[j]), min(c[j], d[j]))
            hi = min(max(a[j], b[j]), max(c[j], d[j]))
            return max(0, hi - lo)
    return 0


def _cat(a, b, c, d) -> bool:
    if a[1] == b[1] and c[0] == d[0]:
        a, b, c, d = c, d, a, b
    if not (a[0] == b[0] and c[1] == d[1]):
        return False
    return (min(c[0], d[0]) < a[0] < max(c[0], d[0])
            and min(a[1], b[1]) < c[1] < max(a[1], b[1]))


def di_duong(canh, o, kx, ky):
    """Chọn đường ít cắt, ít gấp nhất cho từng cạnh; ba lượt gỡ ra đi lại."""
    da: dict[int, tuple] = {}

    def gia(i, pts, p, q, tran):
        a, b = canh[i][0], canh[i][1]
        t = p[3] + q[3] + 14 * (len(pts) - 2)
        t += sum(abs(x[0] - y[0]) + abs(x[1] - y[1])
                 for x, y in _doan(pts)) * 0.08
        if t >= tran:       # đã đắt hơn đường tốt nhất, khỏi xét va chạm
            return t
        for n, (u, v) in enumerate(_doan(pts)):
            for k in o.values():
                if (k.ma == a and n == 0) or (k.ma == b and n == len(pts) - 2):
                    if _cham(u, v, k, -2):
                        t += 9000
                elif _cham(u, v, k, 6 if k.ma not in (a, b) else 0):
                    t += 9000
        if t >= tran:
            return t
        for j, (pts2, p2, q2) in da.items():
            if j == i:
                continue
            cung = canh[j][1] == b
            if p[:3] in (p2[:3], q2[:3]) or q[:3] == p2[:3]:
                t += 220
            if q[:3] == q2[:3]:
                t += 6
            for u, v in _doan(pts):
                for r, s in _doan(pts2):
                    if _trung(u, v, r, s) > 0:
                        t += 10 if cung else 400
                    elif _cat(u, v, r, s):
                        t += 70
        return t

    for _luot in range(3):
        for i, c in enumerate(canh):
            da.pop(i, None)
            tot = None
            for p in _cong(o[c[0]]):
                for q in _cong(o[c[1]]):
                    for tho in _duong(p, q, kx, ky):
                        pts = _gon([(round(x), round(y)) for x, y in tho])
                        if not _dung_huong(pts, p[0], q[0]):
                            continue
                        g = gia(i, pts, p, q, tot[0] if tot else 1e9)
                        if tot is None or g < tot[0]:
                            tot = (g, pts, p, q)
            if tot is None:
                raise ValueError(f"không có đường cho cạnh {c[:2]}")
            da[i] = tot[1:]
    return [da[i][0] for i in range(len(canh))]


def dat_nhan(canh, duong, o):
    """Tâm nhãn của từng cạnh có điều kiện, gần đầu ra khối rẽ nhánh."""
    da, ra = [], {}
    for i, c in enumerate(canh):
        if len(c) < 3:
            continue
        w = rong_chu(f"[{c[2]}]") + 6
        (x1, y1), (x2, y2) = duong[i][0], duong[i][1]
        ung = []
        if y1 == y2:
            s = 1 if x2 > x1 else -1
            for d in (w / 2 + 6, w / 2 + 16, w / 2 + 30):
                ung += [(x1 + s * d, y1 - 10), (x1 + s * d, y1 + 11)]
        else:
            s = 1 if y2 > y1 else -1
            for d in (13, 20, 28, 40):
                ung += [(x1 + w / 2 + 5, y1 + s * d),
                        (x1 - w / 2 - 5, y1 + s * d)]

        def ton(t):
            hx = O("", "", "", 0, "", t[0] - w / 2, t[1] - 7, w, 14)
            v = 0
            for k in o.values():
                if _cham((k.x, k.y), (k.x + k.w, k.y + k.h), hx, 1):
                    v += 100
            for z in da:
                if _cham((z.x, z.y), (z.x + z.w, z.y + z.h), hx, 1):
                    v += 100
            for pts in duong:
                v += 12 * sum(_cham(a, b, hx, 0) for a, b in _doan(pts))
            return v, hx
        diem = [(ton(t)[0] + n * 0.5, t, ton(t)[1]) for n, t in enumerate(ung)]
        d = min(diem, key=lambda z: z[0])
        da.append(d[2])
        ra[i] = (d[1], d[0] >= 12)
    return ra


def loi_bo_cuc(canh, duong, o, nhan, lan) -> list[str]:
    loi = []
    phai = lan[-1][1] + lan[-1][2]
    for c, pts in zip(canh, duong):
        if any(a[0] == b[0] and abs(a[0] - v[1]) < 6
               for a, b in _doan(pts) for v in lan):
            loi.append(f"đường {c[0]}→{c[1]} trùng vạch ngăn làn")
    for i, (t, _x) in nhan.items():
        w = rong_chu(f"[{canh[i][2]}]") / 2
        if t[0] - w < lan[0][1] or t[0] + w > phai:
            loi.append(f"nhãn “{canh[i][2]}” tràn khung")
    bs = list(o.values())
    for i, a in enumerate(bs):
        for b in bs[i + 1:]:
            if _cham((a.x, a.y), (a.x + a.w, a.y + a.h), b, 4):
                loi.append(f"chồng khối {a.ma} và {b.ma}")
    for c, pts in zip(canh, duong):
        for k in bs:
            if k.ma not in c[:2] and any(_cham(u, v, k, 2)
                                         for u, v in _doan(pts)):
                loi.append(f"đường {c[0]}→{c[1]} xuyên khối {k.ma}")
    for i in range(len(canh)):
        for j in range(i + 1, len(canh)):
            if canh[i][1] == canh[j][1]:
                continue
            if any(_trung(a, b, c, d) > 0 for a, b in _doan(duong[i])
                   for c, d in _doan(duong[j])):
                loi.append(f"đường {canh[i][:2]} đè lên {canh[j][:2]}")
    loi += [f"nhãn “{canh[i][2]}” đè lên hình khác"
            for i, (_t, xau) in nhan.items() if xau]
    return loi


def loi_luong(khoi, canh) -> list[str]:
    """Luồng phải kín: mọi khối tới được từ bắt đầu và đi được tới kết thúc."""
    loai = {k[0]: k[1] for k in khoi}
    loi = []
    if len(loai) != len(khoi):
        loi.append("trùng mã khối")
    for c in canh:
        loi += [f"cạnh trỏ tới khối lạ {m}" for m in c[:2] if m not in loai]
    ra, vao = {}, {}
    for c in canh:
        ra.setdefault(c[0], []).append(c)
        vao.setdefault(c[1], []).append(c)
    for m, l in loai.items():
        r, v = ra.get(m, []), vao.get(m, [])
        if l == "dec":
            if len(r) < 2 or any(len(c) < 3 for c in r):
                loi.append(f"{m}: rẽ nhánh cần ≥ 2 cạnh ra, cạnh nào cũng "
                           "có điều kiện")
        elif l == "kt":
            if r or not v:
                loi.append(f"{m}: nút kết thúc sai cạnh")
        elif len(r) != 1 or len(r[0]) > 2:
            loi.append(f"{m}: phải có đúng một cạnh ra, không điều kiện")
        if l == "mrg" and len(v) < 2:
            loi.append(f"{m}: nhập nhánh cần ≥ 2 cạnh vào")

    def lan(dau, ke, dau_kia):
        thay, cho = set(dau), list(dau)
        while cho:
            for c in ke.get(cho.pop(), []):
                if c[dau_kia] not in thay:
                    thay.add(c[dau_kia])
                    cho.append(c[dau_kia])
        return thay
    toi = lan([m for m, l in loai.items() if l == "bd"], ra, 1)
    ve = lan([m for m, l in loai.items() if l == "kt"], vao, 0)
    loi += [f"{m}: không tới được từ nút bắt đầu" for m in loai if m not in toi]
    loi += [f"{m}: không đi được tới nút kết thúc" for m in loai if m not in ve]
    return loi


# ── Phần tử StarUML ───────────────────────────────────────────────────────

class Xuong:
    """Sinh phần tử, `_id` có tiền tố riêng để không đụng `_id` có sẵn."""

    def __init__(self, tien_to: str, font=FONT, font_dam=FONT_DAM):
        self.tt, self.dem = tien_to, 0
        self.font, self.font_dam = font, font_dam

    def ma(self) -> str:
        self.dem += 1
        return f"{self.tt}{self.dem:06d}="

    def tao(self, loai: str, cha: str | None = None, **kw) -> dict:
        d = {"_type": loai, "_id": self.ma()}
        if cha:
            d["_parent"] = tro(cha)
        if loai.endswith("View"):
            d["showShadow"] = False     # bóng xám in ra thành vệt mờ
        d.update(kw)
        return d

    def nhan_canh(self, view: str, model: str, chu="", tam=None, p1=None,
                  p2=None, vi_tri=1, cach=15, goc=math.pi / 2, hien=None):
        """Nhãn trên đường nối. `tam` là tâm nhãn mong muốn."""
        if tam is not None:
            # StarUML đặt nhãn bằng góc và khoảng cách tính từ điểm đầu đường.
            th = math.atan2(-(p2[1] - p1[1]), p2[0] - p1[0])
            dx, dy = tam[0] - p1[0], -(tam[1] - p1[1])
            cach, goc = math.hypot(dx, dy), math.atan2(dy, dx) - th
            vi_tri = 2
        w = rong_chu(chu)
        t = tam or (0, 0)
        return self.tao(
            "EdgeLabelView", view, model=tro(model), font=self.font,
            visible=bool(chu) if hien is None else hien,
            left=t[0] - w / 2, top=t[1] - 6, width=w, height=13,
            alpha=goc, distance=cach, hostEdge=tro(view),
            edgePosition=vi_tri, text=chu)

    def ngan_ten(self, view: str, model: str, chu: str, x, y, w, h, boc=True):
        """Ngăn tên của một khối: bốn nhãn, chỉ nhãn tên hiện ra."""
        n = self.tao("UMLNameCompartmentView", view, model=tro(model),
                     font=self.font, left=x, top=y, width=w, height=h,
                     wordWrap=boc)
        con = []
        for ten in ("stereotypeLabel", "nameLabel", "namespaceLabel",
                    "propertyLabel"):
            la_ten = ten == "nameLabel"
            v = self.tao("LabelView", n["_id"], visible=la_ten,
                         font=self.font_dam if la_ten else self.font,
                         left=x + 5, top=y + 7, width=w - 10, height=13)
            if la_ten:
                v.update(text=chu, wordWrap=boc)
            con.append(v)
            n[ten] = tro(v["_id"])
        n["subViews"] = con
        return n


def tro(ma: str) -> dict:
    return {"$ref": ma}
