"""Chạy trọn một vòng huấn luyện lại: dựng tập dữ liệu → huấn luyện → đo.

Đây là thứ Cloud Run Job gọi. Nó KHÔNG đi qua HTTP: không có `202` nào để
chờ, không có khóa nào phải tránh, không có thời gian chờ nào để vượt. Job
chạy tới khi xong rồi thoát, và mã thoát khác 0 là thất bại mà Cloud Run
ghi lại được.

VÌ SAO LÀ JOB, KHÔNG PHẢI ENDPOINT
----------------------------------
Hai endpoint `POST /admin/models/{dataset,train}` vẫn còn và vẫn dùng
được. Nhưng chúng chạy **trong chính container đang phục vụ**: lúc huấn
luyện, dịch vụ ML vừa chấm điểm cho người dùng vừa khớp mô hình trên cùng
một CPU, nên thực đơn chậm hẳn đi trong vài phút đó.

Job chạy trong container riêng, CPU riêng, bộ nhớ riêng. Người đang mở app
không biết là có việc gì đang chạy.

ĐẶT TÊN PHIÊN BẢN
-----------------
Tự đặt theo phút, tối đa 15 ký tự. Huấn luyện ghép `gb-{version}-1` rồi
ghi vào `ml_models.version` vốn rộng 20 — một tên lấp đầy cột của chính nó
sẽ làm tràn cột kia, và tràn **trong luồng nền** rất lâu sau khi mọi thứ
báo thành công.

KHÔNG TỰ KÍCH HOẠT
------------------
Mặc định `--activate` TẮT. Một mô hình lên phục vụ sau khi `evaluate` có
điều gì đó để nói về nó, không phải vì huấn luyện vừa chạy xong. Lịch chạy
tự động mà tự kích hoạt là lịch có thể đẩy một mô hình tệ hơn lên production
lúc ba giờ sáng mà không ai biết.

Chạy:
    python tools/ops/retrain.py                    # dựng + huấn luyện + đo
    python tools/ops/retrain.py --activate         # và cho chạy luôn
    python tools/ops/retrain.py --algorithm random_forest
"""

from __future__ import annotations

import argparse
import os
import sys
import time
from datetime import datetime

sys.path.insert(0, os.path.dirname(os.path.dirname(
    os.path.dirname(os.path.abspath(__file__)))))

ALGORITHMS = ("logistic_regression", "random_forest", "gradient_boosting")


def log(step: str, message: str) -> None:
    """Một dòng mỗi bước, có dấu thời gian.

    Cloud Run gom stdout vào Cloud Logging, nên đây là toàn bộ những gì
    người ta thấy khi job chạy lúc ba giờ sáng.
    """
    print(f"[{datetime.now():%H:%M:%S}] {step:9} {message}", flush=True)


def main() -> int:
    # Before argparse, not after: `--help` prints this file's Vietnamese
    # docstring, and on Windows stdout is cp1252 until something says
    # otherwise. The traceback that follows names a codec, not the cause.
    from ml.core.db import use_utf8
    use_utf8()

    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--version", default=None,
                    help="tên dataset_version; bỏ trống thì đặt theo phút")
    ap.add_argument("--algorithm", default="gradient_boosting",
                    choices=ALGORITHMS)
    ap.add_argument("--activate", action="store_true",
                    help="cho mô hình vừa huấn luyện lên phục vụ ngay")
    ap.add_argument("--negative-ratio", type=float, default=0.5)
    args = ap.parse_args()

    version = args.version or f"ds-{datetime.now():%y%m%d%H%M}"
    if len(version) > 15:
        print(f"dataset_version {version!r} dài {len(version)} ký tự, "
              f"tối đa 15 — xem chú thích đầu tệp.", file=sys.stderr)
        return 2

    started = time.time()
    log("bắt đầu", f"dataset_version = {version}  ·  {args.algorithm}")

    # ── 1. Dựng tập dữ liệu ──────────────────────────────────────────
    from ml.training import build_dataset
    code = build_dataset.main([
        "--version", version,
        "--random-neg-ratio", str(args.negative_ratio),
        "--apply",
    ])
    if code != 0:
        log("HỎNG", f"build_dataset thoát với mã {code}")
        return code
    log("xong", f"dựng tập dữ liệu  ({time.time()-started:.0f}s)")

    # ── 2. Huấn luyện ────────────────────────────────────────────────
    from ml.training import train
    train_args = ["--dataset", version, "--algorithm", args.algorithm, "--apply"]
    if args.activate:
        train_args += ["--activate", args.algorithm]
    code = train.main(train_args)
    if code != 0:
        log("HỎNG", f"train thoát với mã {code}")
        return code
    log("xong", f"huấn luyện  ({time.time()-started:.0f}s)")

    # ── 3. Đo ────────────────────────────────────────────────────────
    #
    # Chạy sau cùng và KHÔNG làm job thất bại nếu hỏng: tới đây mô hình đã
    # nằm trong `ml_models` rồi. Mất phép đo thì mất một con số; coi cả
    # lượt chạy là thất bại thì lần sau sẽ dựng lại một dataset_version
    # mới và huấn luyện lại từ đầu, tốn gấp đôi để lấy đúng thứ đã có.
    #
    # Which model to measure: asked of the database rather than scraped
    # from what `train` printed. `train` names the model itself — `gb-`,
    # the dataset version, then a counter that steps past any name already
    # taken — so the only side that knows for certain is `ml_models`.
    from ml.core.db import connect
    cn = connect(None)
    try:
        with cn.cursor() as cur:
            cur.execute(
                "SELECT version FROM ml_models WHERE dataset_version = %s "
                "ORDER BY id DESC LIMIT 1", (version,))
            row = cur.fetchone()
    finally:
        cn.close()
    if not row:
        log("cảnh báo", "không tìm thấy mô hình vừa huấn luyện trong ml_models")
        return 0
    model_version = row["version"] if isinstance(row, dict) else row[0]

    from ml.training import evaluate
    code = evaluate.main(["--dataset", version, "--model", model_version,
                          "--apply"])
    if code != 0:
        log("cảnh báo", f"evaluate thoát với mã {code}; mô hình vẫn đã lưu")
    else:
        log("xong", f"đo {model_version}  ({time.time()-started:.0f}s)")

    log("kết thúc", f"tổng {time.time()-started:.0f} giây"
                    + ("  ·  ĐÃ kích hoạt" if args.activate
                       else "  ·  chưa kích hoạt"))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
