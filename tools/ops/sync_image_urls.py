"""Chép `foods.image_url` từ CSDL trên máy sang Cloud SQL.

Ảnh nằm trên Cloudinary, không nằm trong CSDL. Hai bên chỉ cần **cùng một
địa chỉ** là cùng thấy một tấm ảnh — nên việc này chỉ là chép 771 chuỗi,
không chép một byte ảnh nào.

MẶC ĐỊNH CHỈ XEM, không ghi. Phải có `--apply` mới ghi thật. Cùng lối với
`tools/ops/purge_test_accounts.py`, và vì lý do giống hệt: một lệnh chạm vào
dữ liệu thật nên bắt người gõ nói ra ý định hai lần.

KHỚP THEO `id`, không theo tên. Tên món có thể sửa ở một bên mà bên kia
chưa; `id` thì không đổi. Công cụ kiểm trước rằng mọi id ở hai bên trùng
nhau VÀ mang cùng tên — lệch một món là dừng, vì lúc đó `id` không còn
đáng tin để khớp.

Chạy:
    python tools/ops/sync_image_urls.py              # chỉ đếm, không ghi
    python tools/ops/sync_image_urls.py --apply      # ghi thật
    python tools/ops/sync_image_urls.py --apply --overwrite
"""

from __future__ import annotations

import argparse
import os
import subprocess
import sys

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))

from tools._env import load_env  # noqa: E402

CLOUD_HOST = "35.198.214.125"
CLOUD_USER = "datn_app"
SECRET = "app-db-password"


def cloud_password() -> str:
    """Lấy mật khẩu từ Secret Manager vào thẳng tiến trình.

    Không qua màn hình, không vào lịch sử shell, không ai phải gõ.
    """
    out = subprocess.run(
        ["gcloud", "secrets", "versions", "access", "latest",
         f"--secret={SECRET}"],
        capture_output=True, text=True, shell=True, check=False)
    pw = out.stdout.strip()
    if not pw:
        raise SystemExit(
            f"Không đọc được bí mật {SECRET}. Đã `gcloud auth login` chưa?")
    return pw


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--apply", action="store_true",
                    help="ghi thật; thiếu cờ này thì chỉ đếm")
    ap.add_argument("--overwrite", action="store_true",
                    help="ghi đè cả những món trên cloud ĐÃ có ảnh")
    args = ap.parse_args()

    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    load_env()

    import pymysql

    local = pymysql.connect(
        host=os.environ.get("MYSQL_HOST", "127.0.0.1"),
        port=int(os.environ.get("MYSQL_PORT", "3306")),
        user=os.environ.get("MYSQL_USER", "root"),
        password=os.environ.get("MYSQL_PASSWORD", ""),
        database=os.environ.get("MYSQL_DATABASE", "nutrition_rec"),
        charset="utf8mb4", cursorclass=pymysql.cursors.DictCursor)
    cloud = pymysql.connect(
        host=CLOUD_HOST, port=3306, user=CLOUD_USER,
        password=cloud_password(), database="nutrition_rec",
        charset="utf8mb4", cursorclass=pymysql.cursors.DictCursor)

    def read(cn: object) -> dict[str, dict]:
        with cn.cursor() as cur:  # type: ignore[attr-defined]
            cur.execute("SELECT id, name, image_url FROM foods")
            return {r["id"]: r for r in cur.fetchall()}

    here, there = read(local), read(cloud)

    only_here = set(here) - set(there)
    only_there = set(there) - set(here)
    shared = set(here) & set(there)
    renamed = [i for i in shared if here[i]["name"] != there[i]["name"]]

    print(f"món trên máy   : {len(here)}")
    print(f"món trên cloud : {len(there)}")
    print(f"id chung       : {len(shared)}")

    # Dừng khi hai bên không còn là cùng một danh mục. Chép tiếp lúc này
    # là gắn ảnh của món này lên món khác, và sai kiểu đó rất khó nhìn ra
    # — nó chỉ hiện ra khi ai đó mở đúng món bị gắn nhầm.
    if only_here or only_there or renamed:
        print(f"\nchỉ có ở máy   : {len(only_here)}")
        print(f"chỉ có ở cloud : {len(only_there)}")
        print(f"id trùng, tên khác: {len(renamed)}")
        for i in renamed[:5]:
            print(f"   {i}  máy={here[i]['name']!r}  cloud={there[i]['name']!r}")
        raise SystemExit(
            "\nHai danh mục đã lệch nhau. Không chép, vì `id` lúc này không "
            "còn đủ để khẳng định hai dòng nói về cùng một món.")

    todo = [
        i for i in shared
        if here[i]["image_url"]
        and (args.overwrite or not there[i]["image_url"])
    ]
    khac = [i for i in todo
            if there[i]["image_url"]
            and there[i]["image_url"] != here[i]["image_url"]]

    print(f"\nmón có ảnh trên máy : {sum(1 for i in here if here[i]['image_url'])}")
    print(f"món có ảnh trên cloud: {sum(1 for i in there if there[i]['image_url'])}")
    print(f"sẽ ghi               : {len(todo)}")
    if khac:
        print(f"   trong đó GHI ĐÈ địa chỉ khác: {len(khac)}")

    if not todo:
        print("\nKhông có gì để chép.")
        return 0

    if not args.apply:
        print("\nMới chỉ đếm. Thêm --apply để ghi thật.")
        for i in todo[:3]:
            print(f"   ví dụ: {here[i]['name']}")
            print(f"          {here[i]['image_url']}")
        return 0

    # Ghi theo lô, commit từng lô. Một lô hỏng thì những lô trước đã nằm
    # yên trên cloud, và chạy lại chỉ làm phần còn thiếu.
    size, done = 100, 0
    with cloud.cursor() as cur:
        for start in range(0, len(todo), size):
            batch = todo[start:start + size]
            cur.executemany(
                "UPDATE foods SET image_url = %s WHERE id = %s",
                [(here[i]["image_url"], i) for i in batch])
            cloud.commit()
            done += len(batch)
            print(f"   {done}/{len(todo)}")

    with cloud.cursor() as cur:
        cur.execute(
            "SELECT COUNT(*) n FROM foods WHERE image_url IS NOT NULL")
        total = cur.fetchone()["n"]
    print(f"\nXong. Cloud giờ có {total} món mang địa chỉ ảnh.")

    local.close()
    cloud.close()
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
