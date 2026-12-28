"""Bắt lỗi trang quản trị trên Cloud Run đang chạy mã cũ.

Trang quản trị không nằm trong đường ống CI/CD, và nó không thể nằm trong
đó một cách rẻ tiền: nó là Flutter web, mà `mobile/lib/main_admin.dart`
phải được biên dịch bằng SDK trên máy lập trình viên. Ảnh Flutter công
khai mới nhất là 3.44.0 trong khi kho này dùng 3.47.2, nên dựng trong
Cloud Build sẽ hoặc lệch bản SDK, hoặc phải clone cả SDK mỗi lượt build.

Hậu quả của việc nằm ngoài: sửa `features/admin/`, merge, deploy backend —
và trang quản trị vẫn phục vụ bundle dựng từ tuần trước. Không gì đỏ lên.
Chuyện này đã xảy ra: `datn-admin` chạy bản 18/12 suốt mười ngày, thiếu
bản vá thẻ đếm tài khoản.

Bộ kiểm này không dựng gì cả. Nó chỉ hỏi một câu: **kể từ commit đã dựng
bundle hiện tại, có tệp nào ảnh hưởng tới bundle đó thay đổi không?**

"Ảnh hưởng tới bundle" không phải một danh sách gõ tay — danh sách gõ tay
sẽ lạc hậu đúng vào lúc nó cần đúng. Nó được tính bằng cách đi theo chuỗi
`import` từ `main_admin.dart`, nên một tệp mới được import vào trang quản
trị là tự nó nằm trong phạm vi, không ai phải nhớ thêm.

Chạy:
    python tools/check/check_admin_bundle.py
    python tools/check/check_admin_bundle.py --list    # in cả phạm vi
    python tools/check/check_admin_bundle.py --write   # đóng dấu sau khi dựng

Dựng lại và deploy:
    cd mobile
    flutter build web --release -t lib/main_admin.dart \
      --dart-define=API_BASE_URL=https://datn-api-7ewzqkmzhq-as.a.run.app/api/v1
    cd ..
    rm -rf deploy/admin/web && cp -r mobile/build/web deploy/admin/web
    gcloud run deploy datn-admin --source deploy/admin --region asia-southeast1
    python tools/check/check_admin_bundle.py --write
"""

from __future__ import annotations

import argparse
import datetime
import os
import re
import subprocess
import sys
from pathlib import Path

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))

from tools import _env  # noqa: E402

_env.use_utf8()

ROOT = Path(__file__).resolve().parent.parent.parent

#: Nơi ghi commit đã dựng bundle đang phục vụ.
STAMP = ROOT / "deploy" / "admin" / "BUILT_FROM"

#: Điểm vào của trang quản trị. Chuỗi import bắt đầu từ đây.
ENTRY = ROOT / "mobile" / "lib" / "main_admin.dart"

#: Những tệp ảnh hưởng tới bundle mà không nằm trong chuỗi import.
#:
#: `pubspec.yaml` quyết định gói và font được nhúng; `pubspec.lock` quyết
#: định PHIÊN BẢN của chúng. `mobile/web/` là vỏ trang — index.html,
#: manifest, favicon — Flutter chép thẳng vào bản build. Hai tệp trong
#: `deploy/admin/` quyết định ảnh container phục vụ bundle đó ra sao.
EXTRA = [
    "mobile/pubspec.yaml",
    "mobile/pubspec.lock",
    "mobile/web/",
    "deploy/admin/Dockerfile",
    "deploy/admin/nginx.conf",
]

#: `import 'x';` và `export 'x';` — cả hai đều kéo mã vào bundle.
IMPORT = re.compile(r"""^\s*(?:import|export)\s+['"]([^'"]+)['"]""", re.M)

#: Tên gói trong `pubspec.yaml`, để nhận ra import tự trỏ về chính kho này.
SELF = "package:nutrition_app/"


def git(*args: str) -> str:
    """Chạy một lệnh git trong kho, trả về stdout đã cắt khoảng trắng."""
    out = subprocess.run(
        ["git", *args], cwd=ROOT, capture_output=True, text=True, encoding="utf-8",
    )
    if out.returncode != 0:
        raise RuntimeError(f"git {' '.join(args)}: {out.stderr.strip()}")
    return (out.stdout or "").strip()


def closure(entry: Path) -> set[Path]:
    """Mọi tệp Dart trong kho mà `entry` kéo vào, trực tiếp hay gián tiếp.

    Bỏ qua `dart:` và `package:` của bên thứ ba — chúng không nằm trong kho
    nên không commit nào ở đây đổi được chúng. `package:nutrition_app/...`
    thì có: đó là kho này tự trỏ về mình.
    """
    lib = ROOT / "mobile" / "lib"
    seen: set[Path] = set()
    todo = [entry.resolve()]
    while todo:
        f = todo.pop()
        if f in seen or not f.is_file():
            continue
        seen.add(f)
        for target in IMPORT.findall(f.read_text(encoding="utf-8")):
            if target.startswith("dart:"):
                continue
            if target.startswith(SELF):
                nxt = lib / target[len(SELF):]
            elif target.startswith("package:"):
                continue
            else:
                nxt = (f.parent / target).resolve()
            todo.append(nxt)
    return seen


def scope() -> list[str]:
    """Phạm vi theo dõi, dưới dạng đường dẫn tương đối từ gốc kho."""
    paths = {p.relative_to(ROOT).as_posix() for p in closure(ENTRY)}
    return sorted(paths | set(EXTRA))


def stamped() -> str | None:
    """Commit ghi trong BUILT_FROM, hoặc None nếu chưa có dấu nào."""
    if not STAMP.is_file():
        return None
    for line in STAMP.read_text(encoding="utf-8").splitlines():
        line = line.strip()
        if re.fullmatch(r"[0-9a-f]{7,40}", line):
            return line
    return None


def write_stamp() -> int:
    """Đóng dấu commit hiện tại — gọi NGAY SAU khi deploy xong, không trước."""
    head = git("rev-parse", "HEAD")
    now = datetime.datetime.now().astimezone().strftime("%Y-%m-%d %H:%M:%S %z")
    try:
        sdk = subprocess.run(
            ["flutter", "--version"], cwd=ROOT / "mobile",
            capture_output=True, text=True, encoding="utf-8", shell=True,
        ).stdout.splitlines()
        sdk = next((l.strip() for l in sdk if l.startswith("Flutter ")), "không rõ")
    except Exception:
        sdk = "không rõ"

    STAMP.write_text(
        "# Commit mà bundle đang phục vụ ở https://datn-admin-...run.app được\n"
        "# dựng ra từ. Đóng dấu bằng:\n"
        "#\n"
        "#     python tools/check/check_admin_bundle.py --write\n"
        "#\n"
        "# Chạy lệnh đó SAU khi `gcloud run deploy datn-admin` thành công, không\n"
        "# trước: dấu này nói về thứ đang chạy trên Cloud Run, không phải thứ\n"
        "# nằm trong thư mục build.\n"
        "\n"
        f"{head}\n"
        "\n"
        f"# dựng lúc  {now}\n"
        f"# bằng      {sdk}\n",
        encoding="utf-8",
    )
    print(f"Đã đóng dấu {head[:12]} vào {STAMP.relative_to(ROOT).as_posix()}")
    return 0


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--list", action="store_true", help="in phạm vi theo dõi")
    ap.add_argument("--write", action="store_true", help="đóng dấu commit hiện tại")
    args = ap.parse_args()

    if args.write:
        return write_stamp()

    paths = scope()
    if args.list:
        print(f"{len(paths)} tệp trong phạm vi của bundle quản trị:\n")
        for p in paths:
            print(f"  {p}")
        print()

    base = stamped()
    if base is None:
        print("=" * 62)
        print(f"KHÔNG CÓ DẤU — {STAMP.relative_to(ROOT).as_posix()} thiếu hoặc không "
              "chứa commit nào.")
        print("=" * 62)
        print("\nDựng lại trang quản trị rồi chạy --write, hoặc nếu bundle đang")
        print("chạy đúng là bản mới nhất thì chỉ cần chạy --write.")
        return 1

    try:
        git("cat-file", "-e", f"{base}^{{commit}}")
    except RuntimeError:
        print("=" * 62)
        print(f"KHÔNG TÌM THẤY COMMIT {base[:12]} trong kho.")
        print("=" * 62)
        print("\nTrên CI, nguyên nhân thường là bản sao nông: cần `fetch-depth: 0`.")
        return 1

    changed = [p for p in git("diff", "--name-only", base, "HEAD", "--", *paths).splitlines() if p]

    print("=" * 62)
    if not changed:
        print(f"TRANG QUẢN TRỊ ĐÚNG BẢN — không tệp nào trong {len(paths)} tệp của")
        print(f"bundle đổi kể từ {base[:12]}.")
        print("=" * 62)
        return 0

    print(f"TRANG QUẢN TRỊ CŨ — {len(changed)} tệp đổi kể từ {base[:12]}:")
    print("=" * 62)
    for p in changed:
        print(f"  {p}")
    print("\nBundle đang phục vụ trên Cloud Run không chứa những thay đổi này.")
    print("Dựng lại và deploy — các lệnh nằm trong docstring của tệp này —")
    print("rồi chạy:\n")
    print("    python tools/check/check_admin_bundle.py --write")
    return 1


if __name__ == "__main__":
    raise SystemExit(main())
