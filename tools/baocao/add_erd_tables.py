# -*- coding: utf-8 -*-
"""Thêm ba bảng và ba cột còn thiếu vào hai ERD, giữ nguyên bố cục chỉnh tay.

`build_erd.py` xếp lại toàn bộ sơ đồ nên sẽ xóa bố cục người dùng đã kéo
bằng tay trong StarUML. Script này chỉ thêm `password_resets`,
`refresh_tokens`, `user_food_marks` cùng `users.google_sub`,
`conditions.code`, `health_profiles.target_weight_kg` (nguồn: db/schema.sql).
Dừng nếu bảng đã có, hoặc nếu một nhánh ngoài hai ERD bị đổi.

Chạy:  python tools/baocao/add_erd_tables.py
"""

from __future__ import annotations

import json
import shutil
import sys
from pathlib import Path

MDJ = Path(__file__).resolve().parents[2] / "BAOCAO" / "Diagram.mdj"

PK, FK, UQ, NULL = "primaryKey", "foreignKey", "unique", "nullable"

# (tên Anh, tên Việt, kiểu, cờ)
COT_MOI = [
    # bảng Anh, bảng Việt, chèn sau cột (Anh, Việt), cột
    ("users", "nguoiDung", ("password_hash", "maBamMatKhau"),
     ("google_sub", "maGoogle", "VARCHAR", (UQ, NULL))),
    ("conditions", "benhLy", ("id", "ma"),
     ("code", "maDinhDanh", "VARCHAR", (UQ,))),
    ("health_profiles", "hoSoSucKhoe", ("weight_kg", "canNangKg"),
     ("target_weight_kg", "canNangMucTieuKg", "DECIMAL", (NULL,))),
]
_ID = ("id", "ma", "CHAR", (PK,))
_USER = ("user_id", "maNguoiDung", "CHAR", (FK,))
_TAO = ("created_at", "thoiDiemTao", "DATETIME", ())
_HASH = ("token_hash", "maBamToken", "CHAR", (UQ,))
_HET = ("expires_at", "thoiDiemHetHan", "DATETIME", ())
BANG_MOI = [
    # tên Anh, tên Việt, (trái, trên, rộng), cột
    ("password_resets", "datLaiMatKhau", (112, 1700, 260),
     [_ID, _USER, _HASH, _HET,
      ("used_at", "thoiDiemSuDung", "DATETIME", (NULL,)), _TAO]),
    ("refresh_tokens", "phienDangNhap", (480, 1700, 260),
     [_ID, _USER, _HASH, _HET,
      ("revoked_at", "thoiDiemThuHoi", "DATETIME", (NULL,)),
      ("replaced_by", "duocThayBang", "CHAR", (FK, NULL)), _TAO]),
    ("user_food_marks", "monDanhDau", (3340, 1000, 300),
     [("user_id", "maNguoiDung", "CHAR", (PK, FK)),
      ("food_id", "maMonAn", "CHAR", (PK, FK)),
      ("kind", "loaiDanhDau", "ENUM('loved', 'blocked')", ()), _TAO]),
]
# Ba đường mới từ `users` đi vòng mép trái và mép dưới nên không cắt đường nào.
QUAN_HE_MOI = [
    ("users", "password_resets", "184:618;76:618;76:1760;112:1760"),
    ("users", "refresh_tokens", "184:590;56:590;56:1864;610:1864;610:1836"),
    ("users", "user_food_marks", "184:563;40:563;40:1890;3500:1890;3500:1091"),
    ("foods", "user_food_marks", "3420:914;3420:1000"),
    ("refresh_tokens", "refresh_tokens", "740:1730;800:1730;800:1790;740:1790"),
]
# Hộp cao thêm một dòng, nên đầu đường gắn mép dưới lùi xuống 15 px; đường tới
# hồ sơ khẩu vị hạ xuống để nhường chỗ cho ba đường mới.
DOI_DIEM = [("272:676;", "272:691;"), ("640:898;", "640:913;"),
            ("240:357;", "240:372;"), ("208:357;", "208:372;"),
            ("184:586;96:586;", "184:646;96:646;")]


def them(erd: dict, vi: int, tien_to: str) -> None:
    dem = iter(range(1, 10_000))

    def ma() -> str:
        return f"{tien_to}{next(dem):05d}="

    dia = next(e for e in erd["ownedElements"] if e["_type"] == "ERDDiagram")
    bang = {e["name"]: e for e in erd["ownedElements"]
            if e["_type"] == "ERDEntity"}
    if BANG_MOI[0][vi] in bang:
        sys.exit(f"DỪNG — {erd['name']} đã có {BANG_MOI[0][vi]}.")
    khung = {v["model"]["$ref"]: v for v in dia["ownedViews"]}

    def cot(e: dict, c: tuple) -> dict:
        return {"_type": "ERDColumn", "_id": ma(),
                "_parent": {"$ref": e["_id"]}, "name": c[vi], "type": c[2],
                "length": 0, **{co: True for co in c[3]}}

    def xep(v: dict, e: dict) -> None:
        """Dựng lại khoang cột của một hộp theo danh sách cột hiện có."""
        khoang = next(s for s in v["subViews"]
                      if s["_type"] == "ERDColumnCompartmentView")
        cu = {s["model"]["$ref"]: s for s in khoang["subViews"]}
        khoang["subViews"] = [
            {**cu.get(c["_id"], {
                "_type": "ERDColumnView", "_id": ma(),
                "_parent": {"$ref": khoang["_id"]},
                "model": {"$ref": c["_id"]}, "font": "Arial;13;0",
                "left": v["left"] + 5, "width": v["width"] - 10,
                "height": 13}), "top": v["top"] + 28 + 15 * i}
            for i, c in enumerate(e["columns"])]
        khoang["height"] = 15 * len(e["columns"]) + 8
        v["height"] = khoang["height"] + 23

    for hang in COT_MOI:
        e = bang[hang[vi]]
        i = [c["name"] for c in e["columns"]].index(hang[2][vi])
        e["columns"].insert(i + 1, cot(e, hang[3]))
        xep(khung[e["_id"]], e)

    doi = 0
    for v in dia["ownedViews"]:
        for a, b in DOI_DIEM:
            if v.get("points", "").startswith(a):
                v["points"] = b + v["points"][len(a):]
                doi += 1
    if doi != 4:
        sys.exit(f"DỪNG — cần dời 4 đường, thấy {doi}: bố cục đã khác.")

    theo_anh = {t: bang[n] for t, n in
                (("users", ("users", "nguoiDung")[vi]),
                 ("foods", ("foods", "monAn")[vi]))}
    for dong in BANG_MOI:
        (x, y, w), cs = dong[2], dong[3]
        e = {"_type": "ERDEntity", "_id": ma(),
             "_parent": {"$ref": erd["_id"]}, "name": dong[vi]}
        e["columns"] = [cot(e, c) for c in cs]
        erd["ownedElements"].append(e)
        theo_anh[dong[0]] = e
        vid, nid, kid = ma(), ma(), ma()
        v = {"_type": "ERDEntityView", "_id": vid,
             "_parent": {"$ref": dia["_id"]}, "model": {"$ref": e["_id"]},
             "subViews": [
                 {"_type": "LabelView", "_id": nid, "_parent": {"$ref": vid},
                  "font": "Arial;13;1", "left": x, "top": y + 5, "width": w,
                  "height": 13, "text": e["name"]},
                 {"_type": "ERDColumnCompartmentView", "_id": kid,
                  "_parent": {"$ref": vid}, "model": {"$ref": e["_id"]},
                  "subViews": [], "font": "Arial;13;0", "left": x,
                  "top": y + 23, "width": w}],
             "font": "Arial;13;0", "left": x, "top": y, "width": w,
             "nameLabel": {"$ref": nid}, "columnCompartment": {"$ref": kid}}
        xep(v, e)
        khung[e["_id"]] = v
        dia["ownedViews"].append(v)

    for cha, con, diem in QUAN_HE_MOI:
        a, b = theo_anh[cha], theo_anh[con]
        rid, vid = ma(), ma()
        a.setdefault("ownedElements", []).append({
            "_type": "ERDRelationship", "_id": rid,
            "_parent": {"$ref": a["_id"]},
            "end1": {"_type": "ERDRelationshipEnd", "_id": ma(),
                     "_parent": {"$ref": rid}, "reference": {"$ref": a["_id"]}},
            "end2": {"_type": "ERDRelationshipEnd", "_id": ma(),
                     "_parent": {"$ref": rid}, "reference": {"$ref": b["_id"]},
                     "cardinality": "0..*"}})
        x, y = map(int, diem.split(";")[0].split(":"))
        nhan = [{"_type": "EdgeLabelView", "_id": ma(),
                 "_parent": {"$ref": vid}, "font": "Arial;13;0", "left": x,
                 "top": y, "height": 13, "alpha": al, "distance": kc,
                 "hostEdge": {"$ref": vid}, **them_}
                for al, kc, them_ in (
                    (1.5707963267948966, 15,
                     {"visible": False, "edgePosition": 1}),
                    (0.5235987755982988, 30, {"edgePosition": 2}),
                    (-0.5235987755982988, 30, {}))]
        dia["ownedViews"].append({
            "_type": "ERDRelationshipView", "_id": vid,
            "_parent": {"$ref": dia["_id"]}, "model": {"$ref": rid},
            "subViews": nhan, "font": "Arial;13;0",
            "head": {"$ref": khung[b["_id"]]["_id"]},
            "tail": {"$ref": khung[a["_id"]]["_id"]},
            "lineStyle": 2, "points": diem,
            "nameLabel": {"$ref": nhan[0]["_id"]},
            "tailNameLabel": {"$ref": nhan[1]["_id"]},
            "headNameLabel": {"$ref": nhan[2]["_id"]}})


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8")
    goc = json.loads(MDJ.read_text(encoding="utf-8"))

    def ngoai() -> str:
        return json.dumps([e for e in goc["ownedElements"]
                           if e["_type"] != "ERDDataModel"], ensure_ascii=False)

    truoc = ngoai()
    erd = [e for e in goc["ownedElements"] if e["_type"] == "ERDDataModel"]
    if [e["name"].strip() for e in erd] != ["ERD", "ERD_vi"]:
        sys.exit("DỪNG — không thấy đúng hai mô hình ERD và ERD_vi.")
    them(erd[0], 0, "DATNEN")
    them(erd[1], 1, "DATNEV")
    if ngoai() != truoc:
        sys.exit("DỪNG — nhánh ngoài ERD bị đổi.")

    co, ref = [], []

    def quet(o) -> None:
        if isinstance(o, dict):
            if "_id" in o:
                co.append(o["_id"])
            if set(o) == {"$ref"}:
                ref.append(o["$ref"])
            for x in o.values():
                quet(x)
        elif isinstance(o, list):
            for x in o:
                quet(x)

    quet(goc)
    if len(co) != len(set(co)) or set(ref) - set(co):
        sys.exit("DỪNG — mã trùng hoặc tham chiếu trỏ vào hư không.")

    shutil.copy2(MDJ, MDJ.with_name("Diagram.mdj.bak_truoc_them_bang"))
    with MDJ.open("w", encoding="utf-8", newline="\r\n") as f:
        f.write(json.dumps(goc, ensure_ascii=False, indent="\t"))
    for e in erd:
        tt = [x for x in e["ownedElements"] if x["_type"] == "ERDEntity"]
        print(e["name"].strip(), len(tt), "bảng,",
              sum(len(x["columns"]) for x in tt), "cột")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
