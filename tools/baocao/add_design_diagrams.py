# -*- coding: utf-8 -*-
"""Ba việc trên BAOCAO/Diagram.mdj, mọi nhánh khác giữ nguyên:

1. dựng nhánh “Class” gồm ba biểu đồ lớp (nguồn: class_data.py);
2. xếp gọn sơ đồ use case, chữ to hơn để in ra còn đọc được;
3. thêm quan hệ meal_plan_items.replaced_by_food_id → foods vào hai ERD.

    python tools/baocao/add_design_diagrams.py [--thu X.mdj | --ghi]

Đóng StarUML trước khi `--ghi`. Chạy lại được nhiều lần.
"""
from __future__ import annotations

import argparse
import copy
import json
import pathlib
import re
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))

import uml_lib as ul  # noqa: E402
from add_flowcharts import _bam, kiem_id_trung, kiem_tham_chieu  # noqa: E402
from class_data import BIEU_DO  # noqa: E402
from uml_lib import tro  # noqa: E402

GOC = pathlib.Path(__file__).resolve().parents[2]
MDJ = GOC / "BAOCAO" / "Diagram.mdj"
AN = {"showShadow": False}


# ── Biểu đồ lớp ───────────────────────────────────────────────────────────

def _kiem_lop(bao):
    """Mọi lớp, thuộc tính và phương thức vẽ ra phải có trong mã."""
    cs = {}
    for p in (GOC / "backend").rglob("*.cs"):
        if {"obj", "bin"} & set(p.parts) or "Tests" in str(p):
            continue
        chu = p.read_text(encoding="utf-8-sig")
        for m in re.finditer(r"\b(?:class|interface) (\w+)", chu):
            cs.setdefault(m[1], "")
            cs[m[1]] += chu
    for _ma, _ten, lop, _qh in BIEU_DO:
        for t, _loai, _o, thuoc, pt in lop:
            if t not in cs:
                bao(f"không có lớp {t}")
                continue
            for x in thuoc:
                n = x.split(":")[0].strip()
                if n != "…" and not re.search(rf"\b{n}\b", cs[t]):
                    bao(f"{t} không có {n}")
            for x in pt:
                n = x.split("(")[0]
                if not re.search(rf"\b{n}\(", cs[t]):
                    bao(f"{t} không có {n}()")


def dung_lop(xg, cha, ma, ten, lop, quan_he, bao):
    goi = xg.tao("UMLPackage", cha, name=ten, ownedElements=[])
    dia = xg.tao("UMLClassDiagram", goi["_id"], name=ma)
    goi["ownedElements"].append(dia)
    views, m_cua, v_cua, o = [], {}, {}, {}
    for t, loai, (x, y, w, h), thuoc, pt in lop:
        gd = loai == "interface"
        m = xg.tao("UMLInterface" if gd else "UMLClass", goi["_id"], name=t,
                   attributes=[], operations=[])
        goi["ownedElements"].append(m)
        cao_ten = 38 if gd else 25
        ca, cp = 15 * len(thuoc) + 10, 15 * len(pt) + 10
        can = cao_ten + ca + cp
        h = max(h or 0, can)
        v = xg.tao("UMLInterfaceView" if gd else "UMLClassView", dia["_id"],
                   model=tro(m["_id"]), font=ul.FONT, left=x, top=y, width=w,
                   height=h, stereotypeDisplay="label", **AN)
        n = xg.ngan_ten(v["_id"], m["_id"], t, x, y, w, cao_ten, boc=False)
        ct = {k: xg.tao(k, v["_id"], model=tro(m["_id"]), font=ul.FONT,
                        left=x, width=w, subViews=[])
              for k in ("UMLAttributeCompartmentView",
                        "UMLOperationCompartmentView",
                        "UMLReceptionCompartmentView",
                        "UMLTemplateParameterCompartmentView")}
        a, b, c, d = ct.values()
        a.update(top=y + cao_ten, height=ca)
        b.update(top=y + cao_ten + ca, height=cp)
        c.update(visible=False, top=y, height=10)
        d.update(visible=False, top=y, height=10)
        for i, s in enumerate(thuoc):
            tn, _, kieu = (q.strip() for q in s.partition(":"))
            e = xg.tao("UMLAttribute", m["_id"], name=tn, type=kieu)
            m["attributes"].append(e)
            a["subViews"].append(xg.tao(
                "UMLAttributeView", a["_id"], model=tro(e["_id"]),
                font=ul.FONT, left=x + 5, top=y + cao_ten + 5 + 15 * i,
                width=w - 10, height=13, text="+" + s, horizontalAlignment=0))
        for i, s in enumerate(pt):
            e = xg.tao("UMLOperation", m["_id"], name=s.split("(")[0])
            m["operations"].append(e)
            b["subViews"].append(xg.tao(
                "UMLOperationView", b["_id"], model=tro(e["_id"]),
                font=ul.FONT, left=x + 5,
                top=y + cao_ten + ca + 5 + 15 * i, width=w - 10, height=13,
                text=f"+{s}", horizontalAlignment=0))
        if gd:
            con = n["subViews"][0]
            con.update(visible=True, text="«interface»", top=y + 5)
            n["subViews"][1]["top"] = y + 20
        v.update(subViews=[n, a, b, c, d], nameCompartment=tro(n["_id"]),
                 attributeCompartment=tro(a["_id"]),
                 operationCompartment=tro(b["_id"]),
                 receptionCompartment=tro(c["_id"]),
                 templateParameterCompartment=tro(d["_id"]))
        for s in thuoc + pt:
            if ul.rong_chu("+" + s) > w - 12:
                bao(f"{ma}: “{s}” rộng hơn ô {t}")
        m_cua[t], v_cua[t], o[t] = m, v["_id"], (x, y, w, h)
        views.append(v)
    ds = list(o.items())
    for i, (ta, a) in enumerate(ds):
        for tb, b in ds[i + 1:]:
            if (a[0] < b[0] + b[2] and b[0] < a[0] + a[2]
                    and a[1] < b[1] + b[3] and b[1] < a[1] + a[3]):
                bao(f"{ma}: {ta} chồng {tb}")

    for kieu, a, b, diem, na, nb in quan_he:
        ma_v, ma_m = m_cua[a], m_cua[b]
        pts = [tuple(map(int, p.split(":"))) for p in diem.split(";")]
        for t, (px, py) in ((a, pts[0]), (b, pts[-1])):
            x, y, w, h = o[t]
            if not (x <= px <= x + w and y <= py <= y + h):
                bao(f"{ma}: đường {a}–{b} không chạm {t} (ô {o[t]})")
        if kieu in ("assoc", "comp"):
            r = xg.tao("UMLAssociation", ma_v["_id"])
            for dau, dich, bs in (("end1", ma_v, na), ("end2", ma_m, nb)):
                r[dau] = xg.tao("UMLAssociationEnd", r["_id"],
                                reference=tro(dich["_id"]), multiplicity=bs)
            if kieu == "comp":
                r["end1"]["aggregation"] = "composite"
            v = xg.tao("UMLAssociationView", dia["_id"], model=tro(r["_id"]))
            e1, e2 = r["end1"]["_id"], r["end2"]["_id"]
            nh = {}
            for k, mo, chu, goc, cach, vt in (
                    ("nameLabel", r["_id"], "", 1.5708, 15, 1),
                    ("stereotypeLabel", r["_id"], "", 1.5708, 30, 1),
                    ("propertyLabel", r["_id"], "", -1.5708, 15, 1),
                    ("tailRoleNameLabel", e1, "", 0.5236, 30, 2),
                    ("tailPropertyLabel", e1, "", 0.7854, 40, 2),
                    ("tailMultiplicityLabel", e1, na, -0.7, 16, 2),
                    ("headRoleNameLabel", e2, "", -0.5236, 30, 0),
                    ("headPropertyLabel", e2, "", -0.7854, 40, 0),
                    ("headMultiplicityLabel", e2, nb, 0.6, 21, 0)):
                nh[k] = xg.nhan_canh(v["_id"], mo, chu, cach=cach, goc=goc,
                                     vi_tri=vt)
            q = [xg.tao("UMLQualifierCompartmentView", v["_id"], model=tro(e),
                        visible=False, font=ul.FONT, width=10, height=10)
                 for e in (e1, e2)]
            v.update(subViews=[*nh.values(), *q],
                     **{k: tro(z["_id"]) for k, z in nh.items()},
                     tailQualifiersCompartment=tro(q[0]["_id"]),
                     headQualifiersCompartment=tro(q[1]["_id"]))
        else:
            loai = {"dep": "UMLDependency",
                    "real": "UMLInterfaceRealization"}[kieu]
            r = xg.tao(loai, ma_v["_id"], source=tro(ma_v["_id"]),
                       target=tro(ma_m["_id"]))
            v = xg.tao(loai + "View", dia["_id"], model=tro(r["_id"]))
            nh = [xg.nhan_canh(v["_id"], r["_id"]) for _ in range(3)]
            v.update(subViews=nh, nameLabel=tro(nh[0]["_id"]),
                     stereotypeLabel=tro(nh[1]["_id"]),
                     propertyLabel=tro(nh[2]["_id"]))
        v.update(font=ul.FONT, tail=tro(v_cua[a]), head=tro(v_cua[b]),
                 lineStyle=0, points=diem)
        ma_v.setdefault("ownedElements", []).append(r)
        views.append(v)
    dia["ownedViews"] = views
    return goi


# ── Use case ──────────────────────────────────────────────────────────────

CHU = "Arial;15;0"
CHU_DAM = "Arial;15;1"
TRAI = ["Đổi mật khẩu", "Đăng nhập", "Đăng ký", "Quên mật khẩu",
        "Điền hoặc Chọn thông tin cá nhân phù hợp với sức khỏe cá nhân",
        "Lựa chọn món ăn yêu thích dựa vào tình trạng sức khỏe",
        "Xem thực đơn ngày", "Xem chi tiết món ăn",
        "Đổi món ăn trong thực đơn", "Thêm món ăn của tôi vào thực đơn",
        "Đánh giá món ăn trong thực đơn", "Ghi nhật ký ăn uống",
        "Theo dõi tình trạng cơ thể"]
PHAI = ["Cập nhật thông tin món ăn", "Quản lý bệnh lý và ngưỡng dinh dưỡng",
        "Quản lý tài khoản người dùng", "Xem số liệu phân tích người dùng",
        "Xem số liệu phân tích món ăn"]
RONG_UC, CAO_UC, BUOC_UC = 262, 56, 66
CAO_3 = 74


def xep_usecase(nhanh):
    dia = next(e for e in nhanh["ownedElements"]
               if e["_type"] == "UMLUseCaseDiagram")
    mo = {e["_id"]: e for e in nhanh["ownedElements"]}
    o = {}
    y = 60
    for t in TRAI:
        cao = CAO_3 if t.startswith(("Điền", "Lựa")) else CAO_UC
        o[t] = (150, y, RONG_UC, cao)
        y += cao + 10
    day = y + 6
    for i, t in enumerate(PHAI):
        o[t] = (462, 238 + 122 * i, RONG_UC, CAO_UC)
    o["Người dùng"] = (-24, day / 2 - 40, 84, 80)
    o["Quản trị viên"] = (804, 470, 96, 80)

    def sua(v, x, y, w, h):
        v.update(left=round(x), top=round(y), width=w, height=h, **AN)

    v_ten = {}
    for v in dia["ownedViews"]:
        e = mo.get(v.get("model", {}).get("$ref"))
        if v["_type"] == "UMLUseCaseSubjectView":
            e["name"] = "Ứng dụng khuyến nghị thực đơn dinh dưỡng"
            sua(v, 128, 20, 618, day - 20)
            n = v["subViews"][0]
            n.update(left=128, top=20, width=618, height=27, font=CHU)
            n["subViews"][1].update(left=133, top=27, width=608, height=15,
                                    font=CHU_DAM, text=e["name"])
        elif v["_type"] in ("UMLUseCaseView", "UMLActorView"):
            t = e["name"]
            x, y0, w, h = o[t]
            sua(v, x, y0, w, h)
            v["font"] = CHU
            la_uc = v["_type"] == "UMLUseCaseView"
            if la_uc:
                v["wordWrap"] = True
            for s in v["subViews"]:
                s["font"] = CHU
                if s["_type"] == "UMLNameCompartmentView":
                    trong = 196 if la_uc else w
                    dong = ul.so_dong(t, (trong - 12) * 13 / 15) if la_uc \
                        else 1
                    cao = dong * 15 + 12
                    s.update(left=x + (w - trong) / 2, width=trong,
                             top=y0 + (h - cao) / 2 if la_uc else y0 + 55,
                             height=cao, wordWrap=la_uc)
                    for z in s["subViews"]:
                        z["font"] = CHU
                        if z.get("text") == t:
                            z.update(font=CHU_DAM, left=s["left"] + 5,
                                     top=s["top"] + 7, width=trong - 10,
                                     height=15 * dong, wordWrap=la_uc)
            v_ten[v["_id"]] = t
    for v in dia["ownedViews"]:
        if v["_type"] != "UMLAssociationView":
            continue
        a, b = v_ten[v["tail"]["$ref"]], v_ten[v["head"]["$ref"]]
        nguoi, uc = (a, b) if a in ("Người dùng", "Quản trị viên") else (b, a)
        # StarUML cắt đường theo khung hai hình nên hai đầu đặt ở tâm; điểm
        # giữa buộc đường vào hình elip theo phương ngang.
        x, y0, w, h = o[uc]
        ax, ay, aw, ah = o[nguoi]
        p, q = (ax + aw / 2, ay + ah / 2), (x + w / 2, y0 + h / 2)
        g = x - 18 if nguoi == "Người dùng" else 462 + RONG_UC + 18
        pts = [p, (g, q[1]), q] if a == nguoi else [q, (g, q[1]), p]
        v["points"] = ";".join(f"{round(i)}:{round(j)}" for i, j in pts)
        v["lineStyle"] = 1


# ── ERD ───────────────────────────────────────────────────────────────────

DUONG_THAY = "2936:704;2936:545;2224:545;2224:521"


def them_quan_he(erd, vi, tien_to):
    ten = (("foods", "meal_plan_items"), ("monAn", "monTrongThucDon"))[vi]
    dia = next(e for e in erd["ownedElements"] if e["_type"] == "ERDDiagram")
    bang = {e["_id"]: e for e in erd["ownedElements"]
            if e["_type"] == "ERDEntity"}
    cu = [v for v in dia["ownedViews"] if v["_type"] == "ERDRelationshipView"]
    for v in cu:
        if v["_id"].startswith(tien_to):
            v["points"] = DUONG_THAY
            return
    khung = {v["_id"]: bang[v["model"]["$ref"]] for v in dia["ownedViews"]
             if v["_type"] == "ERDEntityView"}
    mau = [v for v in cu if v["points"].startswith("2992:704")]
    if len(mau) != 1:
        sys.exit("DỪNG — không thấy đường foods → meal_plan_items cũ.")
    mau = mau[0]
    cha = khung[mau["tail"]["$ref"]]
    qh = next(e for e in cha["ownedElements"]
              if e["_id"] == mau["model"]["$ref"])
    if ten[0] != cha["name"]:
        sys.exit(f"DỪNG — đầu đường là {cha['name']}")
    r, v = copy.deepcopy(qh), copy.deepcopy(mau)
    doi, dem = {}, iter(range(1, 99))

    def quet(d):
        if isinstance(d, dict):
            if "_id" in d:
                doi[d["_id"]] = f"{tien_to}{next(dem):05d}="
            for z in d.values():
                quet(z)
        elif isinstance(d, list):
            for z in d:
                quet(z)

    def thay(d):
        if isinstance(d, dict):
            return {k: (doi.get(z, z) if k in ("_id", "$ref") else thay(z))
                    for k, z in d.items()}
        return [thay(z) for z in d] if isinstance(d, list) else d

    quet(r)
    quet(v)
    r, v = thay(r), thay(v)
    v["points"] = DUONG_THAY
    cha["ownedElements"].append(r)
    dia["ownedViews"].append(v)


def thay_mot_lop(ts) -> int:
    goc = json.loads(ts.nguon.read_text(encoding="utf-8"))
    nhanh = next(e for e in goc["ownedElements"] if e["name"] == "Class")
    bd = next(b for b in BIEU_DO if b[0] == ts.chi)
    vt = next(i for i, g in enumerate(nhanh["ownedElements"])
              if any(e.get("name") == ts.chi for e in g["ownedElements"]))
    cu = [_bam(goc, e["name"]) for e in goc["ownedElements"]
          if e["name"] != "Class"]
    loi = []
    _kiem_lop(loi.append)
    da_co = json.dumps(goc)
    dau = next(d for d in (f"DATN{c}{ts.chi[-1]}" for c in "KLMNPQ")
               if d not in da_co)
    nhanh["ownedElements"][vt] = dung_lop(ul.Xuong(dau), nhanh["_id"], *bd,
                                          loi.append)
    hong = kiem_id_trung(goc) + kiem_tham_chieu(goc)
    if cu != [_bam(goc, e["name"]) for e in goc["ownedElements"]
              if e["name"] != "Class"]:
        loi.append("nhánh khác bị đổi")
    for x in loi:
        print("   ✗", x)
    dich = ts.thu or (MDJ if ts.ghi else None)
    if dich and not loi and not hong:
        with dich.open("w", encoding="utf-8", newline="\r\n") as f:
            f.write(json.dumps(goc, ensure_ascii=False, indent="\t"))
        print("Đã ghi", dich)
    return 1 if loi or hong else 0


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8")
    bo = argparse.ArgumentParser()
    bo.add_argument("--ghi", action="store_true")
    bo.add_argument("--thu", type=pathlib.Path)
    bo.add_argument("--nguon", type=pathlib.Path, default=MDJ)
    bo.add_argument("--chi", metavar="CD01",
                    help="chỉ thay một biểu đồ lớp, giữ nguyên mọi thứ khác")
    ts = bo.parse_args()
    if ts.chi:
        return thay_mot_lop(ts)
    goc = json.loads(MDJ.read_text(encoding="utf-8"))
    ds = goc["ownedElements"]
    dong = ("Class", "UseCase", "ERD ", "ERD_vi")
    cu = {e["name"]: _bam(goc, e["name"]) for e in ds if e["name"] not in dong}
    loi = []
    _kiem_lop(loi.append)
    xg = ul.Xuong("DATNCL")
    m = xg.tao("UMLModel", goc["_id"], name="Class", ownedElements=[])
    for bd in BIEU_DO:
        m["ownedElements"].append(dung_lop(xg, m["_id"], *bd, loi.append))
    ds[:] = [e for e in ds if e["name"] != "Class"] + [m]
    xep_usecase(next(e for e in ds if e["name"] == "UseCase"))
    for vi, t in enumerate(("ERD ", "ERD_vi")):
        them_quan_he(next(e for e in ds if e["name"] == t), vi,
                     ("DATNRP", "DATNRQ")[vi])
    hong = kiem_id_trung(goc) + kiem_tham_chieu(goc)
    loi += [f"nhánh {t} bị đổi" for t, b in cu.items() if _bam(goc, t) != b]
    for x in loi:
        print("   ✗", x)
    dich = ts.thu or (MDJ if ts.ghi and not loi and not hong else None)
    if dich:
        with dich.open("w", encoding="utf-8", newline="\r\n") as f:
            f.write(json.dumps(goc, ensure_ascii=False, indent="\t"))
        print("Đã ghi", dich)
    return 1 if loi or hong else 0


if __name__ == "__main__":
    raise SystemExit(main())
