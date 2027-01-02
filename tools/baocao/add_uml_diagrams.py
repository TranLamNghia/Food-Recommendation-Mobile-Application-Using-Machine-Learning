# -*- coding: utf-8 -*-
"""Ghi 18 sơ đồ hoạt động và 18 sơ đồ tuần tự vào BAOCAO/Diagram.mdj.

Thêm hai nhánh mới “Activity” và “Sequence”, ngang hàng với “UseCase” và
“Flowchart”. Mọi nhánh khác phải giữ nguyên từng ký tự, nếu không thì dừng.

    python tools/baocao/add_uml_diagrams.py             # chỉ soát
    python tools/baocao/add_uml_diagrams.py --thu X.mdj # ghi ra tệp khác để xem
    python tools/baocao/add_uml_diagrams.py --ghi       # ghi vào Diagram.mdj
    python tools/baocao/add_uml_diagrams.py --ghi --chap-nhan-ghi-de

Đóng StarUML trước khi `--ghi`: đang mở mà bấm lưu thì bản cũ đè bản mới.

Xuất ảnh bằng chính StarUML:
    StarUML.exe image BAOCAO/Diagram.mdj -f png -s @UMLActivityDiagram ^
        -o "BAOCAO/png/hoat_dong/<%=element.name%>.png"
"""
from __future__ import annotations

import argparse
import json
import pathlib
import shutil
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))

import sequence_lib as sl  # noqa: E402
import uml_lib as ul  # noqa: E402
from activity_data import HOAT_DONG  # noqa: E402
from add_flowcharts import _bam, kiem_id_trung, kiem_tham_chieu  # noqa: E402
from sequence_data import TUAN_TU  # noqa: E402
from sequence_lib import dung_tuan_tu  # noqa: E402
from uml_lib import tro  # noqa: E402
from us_data import STORIES  # noqa: E402

MDJ = pathlib.Path("BAOCAO/Diagram.mdj")
TAC_NHAN = {s[0]: s[1] for s in STORIES}

LOAI = {"act": "UMLAction", "bd": "UMLInitialNode", "dec": "UMLDecisionNode",
        "kt": "UMLActivityFinalNode", "mrg": "UMLMergeNode"}


def dung_hoat_dong(xg: ul.Xuong, cha: str, ma, ten, khoi, canh, bao):
    for x in ul.loi_luong(khoi, canh):
        bao(f"{ma}: {x}")
    o, lan, cao, kx, ky = ul.dat_cho(khoi)
    duong = ul.di_duong(canh, o, kx, ky)
    nhan = ul.dat_nhan(canh, duong, o)
    for x in ul.loi_bo_cuc(canh, duong, o, nhan, lan):
        bao(f"{ma}: {x}")

    act = xg.tao("UMLActivity", cha, name=f"{ma} — {ten}")
    dia = xg.tao("UMLActivityDiagram", act["_id"], name=ma)
    views, nhom, v_cua, m_cua = [], [], {}, {}
    for ky_hieu, x, rong in lan:
        ten_lan = TAC_NHAN[ten].replace(", ", " / ") if ky_hieu == "A" \
            else "Hệ thống"
        p = xg.tao("UMLActivityPartition", act["_id"], name=ten_lan, nodes=[])
        v = xg.tao("UMLSwimlaneView", dia["_id"], model=tro(p["_id"]),
                   font=ul.FONT, left=x, top=ul.TREN, width=rong, height=cao,
                   isVertical=True, containedViews=[])
        chu = xg.tao("LabelView", v["_id"], font=ul.FONT, left=x,
                     top=ul.TREN + 4, width=rong, height=13, text=ten_lan)
        v.update(subViews=[chu], nameLabel=tro(chu["_id"]))
        views.append(v)
        nhom.append(p)
        for b in (b for b in o.values() if b.cot[0] == ky_hieu):
            m = xg.tao(LOAI[b.loai], p["_id"], name=b.chu)
            p["nodes"].append(m)
            m_cua[b.ma] = m["_id"]
            nv = xg.tao("UMLActionView" if b.loai == "act"
                        else "UMLControlNodeView", dia["_id"],
                        model=tro(m["_id"]), containerView=tro(v["_id"]),
                        font=ul.FONT, left=b.x, top=b.y, width=b.w, height=b.h)
            if b.loai == "act":
                n = xg.ngan_ten(nv["_id"], m["_id"], b.chu, b.x, b.y, b.w, b.h)
                nv.update(subViews=[n], nameCompartment=tro(n["_id"]),
                          wordWrap=True)
            v["containedViews"].append(tro(nv["_id"]))
            v_cua[b.ma] = nv["_id"]
            views.append(nv)
    flows = []
    for i, c in enumerate(canh):
        f = xg.tao("UMLControlFlow", act["_id"], source=tro(m_cua[c[0]]),
                   target=tro(m_cua[c[1]]))
        chu = ""
        if len(c) > 2:
            f["guard"] = c[2]
            chu = f"[{c[2]}]"
        flows.append(f)
        pts = duong[i]
        v = xg.tao("UMLControlFlowView", dia["_id"], model=tro(f["_id"]),
                   font=ul.FONT, head=tro(v_cua[c[1]]), tail=tro(v_cua[c[0]]),
                   lineStyle=0, points=";".join(f"{x}:{y}" for x, y in pts))
        tam = nhan[i][0] if i in nhan else None
        ds = [xg.nhan_canh(v["_id"], f["_id"], chu, tam, pts[0], pts[1])
              if chu else xg.nhan_canh(v["_id"], f["_id"]),
              xg.nhan_canh(v["_id"], f["_id"], cach=30),
              xg.nhan_canh(v["_id"], f["_id"], goc=-1.5707963267948966)]
        v.update(subViews=ds, nameLabel=tro(ds[0]["_id"]),
                 stereotypeLabel=tro(ds[1]["_id"]),
                 propertyLabel=tro(ds[2]["_id"]))
        views.append(v)
    dia["ownedViews"] = views
    act.update(ownedElements=[dia], edges=flows, groups=nhom)
    return act


def main() -> int:
    for luong in (sys.stdout, sys.stderr):
        luong.reconfigure(encoding="utf-8")
    bo = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    bo.add_argument("--ghi", action="store_true")
    bo.add_argument("--thu", type=pathlib.Path,
                    help="ghi kết quả ra tệp khác, không đụng Diagram.mdj")
    bo.add_argument("--chap-nhan-ghi-de", action="store_true",
                    help="dựng lại nhánh đã có; chỉnh tay ở nhánh đó sẽ MẤT")
    ts = bo.parse_args()

    goc = json.loads(MDJ.read_text(encoding="utf-8"))
    ds = goc["ownedElements"]
    uc = next(e for e in ds if e.get("name") == "UseCase")["ownedElements"]
    ten_uc = {e["name"] for e in uc if e["_type"] == "UMLUseCase"}
    actor = {e["name"]: e["_id"] for e in uc if e["_type"] == "UMLActor"}
    loi: list[str] = []

    xa, xs = ul.Xuong("DATNAD"), ul.Xuong("DATNSD", sl.FONT, sl.FONT_DAM)
    moi = {}
    for ten, xg, du_lieu in (("Activity", xa, HOAT_DONG),
                             ("Sequence", xs, TUAN_TU)):
        m = xg.tao("UMLModel", goc["_id"], name=ten, ownedElements=[])
        for s in du_lieu:
            if ten == "Activity":
                m["ownedElements"].append(
                    dung_hoat_dong(xg, m["_id"], *s, loi.append))
            else:
                m["ownedElements"].append(
                    dung_tuan_tu(xg, m["_id"], *s, TAC_NHAN[s[1]], actor,
                                 loi.append))
        for t in sorted(ten_uc ^ {s[1] for s in du_lieu}):
            loi.append(f"{ten}: tên “{t}” không khớp sơ đồ Use case")
        moi[ten] = m

    cu = {e["name"]: _bam(goc, e["name"]) for e in ds if e["name"] not in moi}
    da_co = [t for t in moi if any(e["name"] == t for e in ds)]
    for ten, m in moi.items():
        i = next((i for i, e in enumerate(ds) if e["name"] == ten), None)
        if i is None:
            ds.append(m)
        else:
            ds[i] = m
    print("Toàn vẹn tệp")
    hong = kiem_id_trung(goc) + kiem_tham_chieu(goc)
    loi += [f"nhánh “{t}” bị đổi" for t, b in cu.items() if _bam(goc, t) != b]
    for x in loi:
        print("   ✗", x)
    if loi or hong:
        print(f"{len(loi) + hong} lỗi" + ("" if ts.thu else " — không ghi gì"))
        if not ts.thu:
            return 1
    else:
        print(f"   [ok] {len(HOAT_DONG)} sơ đồ hoạt động, {len(TUAN_TU)} sơ đồ "
              f"tuần tự; {len(cu)} nhánh cũ giữ nguyên")
    dich = ts.thu or (MDJ if ts.ghi else None)
    if dich is None:
        print("Đang ở chế độ soát. Thêm --ghi để ghi vào Diagram.mdj.")
        return 0
    if dich == MDJ:
        if da_co and not ts.chap_nhan_ghi_de:
            print(f"DỪNG — đã có nhánh {', '.join(da_co)}. Dựng lại sẽ xóa "
                  "chỉnh tay ở đó; nếu chấp nhận, thêm --chap-nhan-ghi-de.")
            return 1
        luu = MDJ.with_suffix(".mdj.bak_uml")
        if not luu.exists():
            shutil.copy2(MDJ, luu)
            print(f"Đã sao lưu -> {luu.name}")
    dich.write_text(json.dumps(goc, ensure_ascii=False, indent="\t"),
                    encoding="utf-8")
    print(f"Đã ghi {dich}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
