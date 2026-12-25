"""Tìm đường dẫn tệp được nhắc tới trong kho mã nhưng không tồn tại.

Kho này nhắc tên tệp **569 lần** ở 153 tệp: tài liệu bảo gõ
`python tools/check/check_ml.py`, chú thích C# trỏ sang `ml/steps/serve.py`,
`cloudbuild.yaml` trỏ `backend/Dockerfile`. Đổi tên một tệp là mọi chỗ nhắc
nó im lặng trở thành sai — không trình biên dịch nào bắt được, không bộ
kiểm nào đỏ lên, và cái sai chỉ lộ ra khi có người gõ theo tài liệu.

Bộ kiểm này biến việc đó thành thứ bắt được. Chạy TRƯỚC và SAU mỗi lần di
chuyển tệp.

Chạy:
    python tools/check/check_paths.py
    python tools/check/check_paths.py --list     # in cả đường dẫn đúng
"""

from __future__ import annotations

import argparse
import os
import re
import sys
from pathlib import Path

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))

from tools import _env  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent.parent

#: Thư mục không quét: sinh tự động, tải về, hoặc không phải mã nguồn.
SKIP_DIRS = {
    ".git", "__pycache__", "node_modules", "bin", "obj", "build",
    ".dart_tool", ".idea", ".vscode", "venv", ".venv", "artifacts",
}

#: Tệp được quét.
SCAN_SUFFIXES = {".py", ".cs", ".dart", ".md", ".yaml", ".yml", ".json"}
SCAN_NAMES = {
    "Dockerfile", ".env.example", ".env.admin-demo",
    # Hai tệp quyết định thứ gì ĐI VÀO ảnh container. Một đường dẫn sai ở
    # đây không đỏ ở đâu cả: tệp chỉ đơn giản vắng mặt trong ảnh, và dịch
    # vụ hỏng lúc chạy chứ không hỏng lúc build.
    ".gcloudignore", ".dockerignore",
}

#: Đuôi tệp được coi là một đường dẫn đáng kiểm.
TARGET_SUFFIXES = r"(?:py|cs|dart|sql|md|yaml|yml|csv|joblib|json)"

#: Thư mục gốc mà một đường dẫn phải bắt đầu bằng, để phân biệt
#: `tools/check/check_ml.py` (đường dẫn thật) với `logging/handlers.py` (mô-đun
#: của Python) hay `package/file.dart` (ví dụ trong tài liệu).
ROOTS = r"(?:tools|ml|backend|mobile|db|docs|data|deploy)"

PATTERN = re.compile(rf"\b{ROOTS}(?:/[\w.\-]+)+\.{TARGET_SUFFIXES}\b")


#: Gốc phụ mà một đường dẫn có thể tính từ đó.
#:
#: Dart viết `import 'package:nutrition_app/data/api/x.dart'` và cả
#: `import '../../data/api/x.dart'`; cả hai rút gọn thành `data/api/x.dart`,
#: tính từ `mobile/lib/`, không tính từ gốc kho. Không biết điều này thì bộ
#: kiểm báo chết 45 đường dẫn hoàn toàn lành — và một bộ kiểm kêu oan là bộ
#: kiểm người ta học cách phớt lờ.
EXTRA_ROOTS = ["", "mobile/lib", "mobile", "backend"]


#: Đường dẫn là VÍ DỤ, không phải tệp thật. Mỗi mục kèm lý do, vì một danh
#: sách bỏ qua không có lý do sẽ lớn dần cho tới khi bộ kiểm hết tác dụng.
PLACEHOLDERS = {
    # Tên mẫu trong README, dạy cách đặt tên bản vá.
    "db/migrations/00N_name.sql",
    # Người dùng tự tạo bằng `cp`, và thư mục chứa nó bị gitignore vì có
    # tên thật, ngày sinh, cân nặng của người thật.
    "data/survey/da_dien/nguoi-01.csv",
    # Tệp người dùng tự xuất ra khi muốn so lược đồ sau khi vá.
    "db/schema_after_migration.sql",
    # Ví dụ trong chính chú thích của tệp này.
    "data/api/x.dart",
    "tools/x.py",
    # Đường dẫn rút gọn trong tài liệu: `mobile/.../food.dart`.
    "mobile/.../food.dart",
}


def resolves(target: str) -> bool:
    """Đường dẫn này có trỏ tới một tệp thật, tính từ bất kỳ gốc nào."""
    return any((ROOT / base / target).exists() for base in EXTRA_ROOTS)


def scanned_files() -> list[Path]:
    out: list[Path] = []
    for path in ROOT.rglob("*"):
        if not path.is_file():
            continue
        if any(part in SKIP_DIRS for part in path.parts):
            continue
        if path.suffix in SCAN_SUFFIXES or path.name in SCAN_NAMES:
            out.append(path)
    return out


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--list", action="store_true",
                    help="in cả những đường dẫn đúng, không chỉ đường dẫn chết")
    args = ap.parse_args()

    _env.use_utf8()

    # đường dẫn -> {tệp nhắc tới nó}
    seen: dict[str, set[str]] = {}
    files = scanned_files()

    for path in files:
        try:
            text = path.read_text(encoding="utf-8", errors="ignore")
        except OSError:
            continue
        rel = path.relative_to(ROOT).as_posix()
        for match in PATTERN.findall(text):
            # Chuẩn hóa: tài liệu có khi viết `./tools/x.py`
            target = match.lstrip("./")
            seen.setdefault(target, set()).add(rel)

    dead = {t: who for t, who in seen.items()
            if t not in PLACEHOLDERS and not resolves(t)}

    print(f"Quét {len(files)} tệp.")
    print(f"Tìm thấy {len(seen)} đường dẫn được nhắc tới, "
          f"tổng {sum(len(w) for w in seen.values())} lần.")

    if args.list:
        print("\nĐường dẫn còn sống:")
        for target in sorted(t for t in seen if t not in dead):
            print(f"  {target}   ({len(seen[target])} nơi nhắc)")

    if not dead:
        print("\n" + "=" * 62)
        print("KHÔNG CÓ ĐƯỜNG DẪN CHẾT — mọi tệp được nhắc đều tồn tại.")
        print("=" * 62)
        return 0

    print(f"\n{'=' * 62}")
    print(f"{len(dead)} ĐƯỜNG DẪN CHẾT:")
    print("=" * 62)
    for target in sorted(dead):
        print(f"\n  {target}")
        for who in sorted(dead[target]):
            print(f"      nhắc ở  {who}")
    print(f"\n{len(dead)} đường dẫn được nhắc tới nhưng không tồn tại.")
    return 1


if __name__ == "__main__":
    raise SystemExit(main())
