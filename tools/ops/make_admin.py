#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Give an existing account the `admin` role, or take it away.

`users.role` is `ENUM('user','admin')` and defaults to `user`. Nothing in
the API can change it: `POST /auth/register` ignores a `role` in the body
on purpose — §7.1.1's note — because an endpoint that let a caller choose
their own role would be the whole access-control story in one line. So the
only way to make an administrator is here, with a hand on the database.

**This promotes, it does not create.** No password is read, generated or
printed by this file. Register the account through the app first, then run
this on its address:

    python tools/ops/make_admin.py --list
    python tools/ops/make_admin.py --email ban@example.com
    python tools/ops/make_admin.py --email ban@example.com --demote

Creating the account elsewhere keeps the password where it belongs — in
the hands of whoever typed it — and keeps this file out of the business of
hashing, which the backend already does one way and must keep doing that
one way.

What the role opens: the administration front end, which is its own web
application built from `mobile/lib/main_admin.dart` -- what the
specification calls the "trang quan tri". It is NOT inside the app a user
carries around: that app has no administration entry at all. The console
learns the role from the `role` field of 7.1.4, and every endpoint behind
it checks the claim in the token itself, so the field decides what is
drawn and nothing else.
"""

from __future__ import annotations

import argparse
import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent.parent
sys.path.insert(0, str(ROOT / "tools"))
sys.path.insert(0, str(ROOT))
import _env  # noqa: E402

from ml.core.db import connect  # noqa: E402


def accounts(cn) -> list[dict]:
    """Every account, newest first, with the role it has now."""
    with cn.cursor() as cur:
        cur.execute(
            "SELECT email, display_name, role, is_active, created_at "
            "FROM users ORDER BY created_at DESC"
        )
        return list(cur.fetchall())


def show(rows: list[dict]) -> None:
    admins = [r for r in rows if r["role"] == "admin"]
    print(f"{len(rows)} tài khoản, {len(admins)} quản trị viên\n")
    for r in rows:
        mark = "ADMIN" if r["role"] == "admin" else "     "
        state = "" if r["is_active"] else "  (đã khóa)"
        print(f"  {mark}  {r['email']:<44} {r['display_name']}{state}")
    if not admins:
        print(
            "\nChưa có quản trị viên nào, nên bốn màn §7.11 chưa ai mở được."
        )


def main(argv: list[str] | None = None) -> int:
    _env.use_utf8()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--email", help="địa chỉ của tài khoản đã đăng ký")
    parser.add_argument(
        "--demote",
        action="store_true",
        help="trả tài khoản về vai trò `user`",
    )
    parser.add_argument(
        "--list",
        action="store_true",
        dest="list_only",
        help="chỉ liệt kê, không đổi gì",
    )
    parser.add_argument("--db", default=None)
    t = parser.parse_args(argv)

    cn = connect(t.db)
    try:
        rows = accounts(cn)
        if t.list_only or not t.email:
            show(rows)
            if not t.email and not t.list_only:
                print("\nChọn một địa chỉ rồi chạy lại với --email.")
            return 0

        email = t.email.strip()
        found = next((r for r in rows if r["email"] == email), None)
        if found is None:
            print(f"Không có tài khoản nào mang địa chỉ {email!r}.")
            print(
                "Đăng ký tài khoản đó trong app trước — tệp này chỉ đổi vai "
                "trò, không tạo tài khoản và không đặt mật khẩu."
            )
            return 1

        want = "user" if t.demote else "admin"
        if found["role"] == want:
            print(f"{email} đã là `{want}` rồi, không đổi gì.")
            return 0

        # Refusing to leave nobody in charge: demoting the last
        # administrator locks everyone out of §7.11, and the only way back
        # is this file again. Better to say so than to let it happen.
        if t.demote:
            others = [
                r for r in rows
                if r["role"] == "admin" and r["email"] != email
            ]
            if not others:
                print(
                    f"{email} là quản trị viên duy nhất. Hạ quyền thì không "
                    f"ai còn mở được màn §7.11 — nâng một tài khoản khác "
                    f"lên trước."
                )
                return 1

        with cn.cursor() as cur:
            cur.execute(
                "UPDATE users SET role = %s WHERE email = %s", (want, email)
            )
        cn.commit()
        print(f"{email}: `{found['role']}` -> `{want}`.")
        if want == "admin":
            print(
                "Đăng xuất rồi đăng nhập lại trong app: vai trò nằm trong "
                "token, nên phiên đang mở vẫn mang vai trò cũ cho tới khi "
                "có token mới."
            )
        return 0
    finally:
        cn.close()


if __name__ == "__main__":
    sys.exit(main())
