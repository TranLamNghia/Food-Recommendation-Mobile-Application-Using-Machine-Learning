#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Xóa tài khoản thử khỏi CSDL — xem trước, rồi mới xóa.

    python tools/ops/purge_test_accounts.py                 # chỉ LIỆT KÊ
    python tools/ops/purge_test_accounts.py --delete        # xóa thật
    python tools/ops/purge_test_accounts.py --cloud         # chạy lên Cloud SQL
    python tools/ops/purge_test_accounts.py --cloud --delete

## Vì sao có tệp này thay vì gõ `DELETE` bằng tay

Xóa dữ liệu production bằng SQL gõ tay là lúc dễ gõ nhầm nhất. Một dấu
`WHERE` thiếu, một `LIKE` rộng hơn ý định, và không có đường lùi: CSDL
này tạo với `--no-backup`.

Nên mặc định của tệp này là **không xóa gì**. Nó liệt kê đúng những
dòng sẽ mất, kể cả các dòng bị xóa theo qua CASCADE, rồi dừng lại. Phải
gõ thêm `--delete` mới thực sự xóa.

## Cái gì bị coi là tài khoản thử

Chỉ ba dạng địa chỉ, không hơn:

    *@example.test     bộ kiểm `smoke_backend.py` tự tạo và tự xóa
    *@mail.test        tài khoản gõ tay lúc thử giao diện
    *.invalid          RFC 2606 dành riêng, không bao giờ là thật

Hồ sơ mô phỏng (`mophong-*@local.invalid`) **được loại trừ** dù khớp
`.invalid`: chúng là dữ liệu huấn luyện của mô hình, không phải rác.
Xóa chúng là mô hình mất nền học — xem `ML_PIPELINE.md` §11.4.

## Cái gì bị xóa theo

`users` là gốc của sáu khóa ngoại `ON DELETE CASCADE`. Xóa một tài
khoản là xóa cả hồ sơ sức khỏe, lượt vuốt, thực đơn, nhật ký, phiên
đăng nhập và hồ sơ sở thích của người đó. Tệp này đếm trước từng bảng
để con số không bất ngờ.
"""

from __future__ import annotations

import argparse
import os
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent.parent
sys.path.insert(0, str(ROOT / "tools"))

#: Cloud SQL, cùng thông tin `tools/smoke/run_smoke_cloud.py` dùng.
CLOUD_HOST = "35.198.214.125"
CLOUD_USER = "datn_app"
CLOUD_SECRET = "app-db-password"

#: Các bảng trỏ về `users` bằng khóa ngoại CASCADE.
CASCADING = [
    ("health_profiles", "hồ sơ sức khỏe"),
    ("interactions", "lượt vuốt"),
    ("user_preference_profiles", "hồ sơ sở thích"),
    ("meal_plans", "thực đơn"),
    ("food_diary", "nhật ký"),
    ("refresh_tokens", "phiên đăng nhập"),
    ("body_logs", "cân nặng"),
    ("feedbacks", "đánh giá"),
]

#: Địa chỉ nào là tài khoản thử. `mophong-` bị loại trừ riêng bên dưới.
#
#: `%%` chứ không phải `%`: pymysql coi `%` là chỗ thay tham số bất cứ
#: khi nào câu lệnh được gửi kèm danh sách tham số, kể cả danh sách
#: rỗng. Viết một dấu thì nó báo `not enough arguments for format
#: string` — một lỗi đọc như lỗi cú pháp SQL mà không phải.
TEST_EMAIL_SQL = (
    "(email LIKE '%%@example.test' "
    " OR email LIKE '%%@mail.test' "
    " OR (email LIKE '%%.invalid' AND email NOT LIKE 'mophong-%%'))"
)


def cloud_password() -> str:
    """Mật khẩu từ Secret Manager — không in, không ghi tệp."""
    done = subprocess.run(
        ["gcloud", "secrets", "versions", "access", "latest",
         f"--secret={CLOUD_SECRET}"],
        capture_output=True, text=True, shell=sys.platform == "win32",
    )
    if done.returncode != 0:
        raise SystemExit(
            f"Không đọc được bí mật {CLOUD_SECRET!r}:\n{done.stderr.strip()}"
        )
    return done.stdout.strip()


def connect(cloud: bool):
    import pymysql

    if cloud:
        return pymysql.connect(
            host=CLOUD_HOST, port=3306, user=CLOUD_USER,
            password=cloud_password(), database="nutrition_rec",
            charset="utf8mb4",
        )

    import _env
    _env.load_env()
    return pymysql.connect(
        host=os.environ.get("MYSQL_HOST", "127.0.0.1"),
        port=int(os.environ.get("MYSQL_PORT", "3306")),
        user=os.environ["MYSQL_USER"],
        password=os.environ["MYSQL_PASSWORD"],
        database=os.environ.get("MYSQL_DATABASE", "nutrition_rec"),
        charset="utf8mb4",
    )


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--cloud", action="store_true",
        help="chạy lên Cloud SQL thay vì CSDL trên máy",
    )
    parser.add_argument(
        "--delete", action="store_true",
        help="XÓA THẬT. Không có cờ này thì chỉ liệt kê.",
    )
    parser.add_argument(
        "--keep", action="append", default=[],
        help="giữ lại một địa chỉ, dùng được nhiều lần",
    )
    args = parser.parse_args(argv)

    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    where = TEST_EMAIL_SQL
    params: list[str] = []
    for email in args.keep:
        where += " AND email <> %s"
        params.append(email)

    cn = connect(args.cloud)
    target = "Cloud SQL" if args.cloud else "CSDL trên máy"
    try:
        with cn.cursor() as c:
            c.execute("SELECT COUNT(*) FROM users")
            before = c.fetchone()[0]

            c.execute(
                f"SELECT id, email, role, created_at FROM users "
                f"WHERE {where} ORDER BY created_at",
                params,
            )
            rows = c.fetchall()

            print(f"{target} — {before} tài khoản, {len(rows)} là tài khoản thử")
            if not rows:
                print("Không có gì để xóa.")
                return 0

            print()
            for i, (_, email, role, made) in enumerate(rows, 1):
                print(f"  {i:2}. {email:40} role={role}  {made}")

            ids = [r[0] for r in rows]
            ph = ",".join(["%s"] * len(ids))
            print("\n  Xóa theo (CASCADE):")
            total = 0
            for table, label in CASCADING:
                c.execute(
                    f"SELECT COUNT(*) FROM {table} WHERE user_id IN ({ph})",
                    ids,
                )
                n = c.fetchone()[0]
                if n:
                    print(f"    {label:20} {n:5} dòng  ({table})")
                    total += n
            if not total:
                print("    (không có dòng phụ thuộc nào)")

            if not args.delete:
                print(
                    f"\nChưa xóa gì. Thêm --delete để xóa thật "
                    f"({len(rows)} tài khoản + {total} dòng phụ thuộc)."
                )
                return 0

            # Một giao dịch: xóa nửa chừng còn tệ hơn không xóa, vì nó để
            # lại những dòng mồ côi mà không bảng nào trỏ tới.
            c.execute(f"DELETE FROM users WHERE id IN ({ph})", ids)
            removed = c.rowcount
            cn.commit()

            c.execute("SELECT COUNT(*) FROM users")
            after = c.fetchone()[0]
            print(f"\nĐã xóa {removed} tài khoản. Còn {after} (trước: {before}).")

            c.execute(f"SELECT COUNT(*) FROM users WHERE {where}", params)
            left = c.fetchone()[0]
            print(f"Tài khoản thử còn sót: {left}")
            return 0 if left == 0 else 1
    finally:
        cn.close()


if __name__ == "__main__":
    raise SystemExit(main())
