#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Chạy đúng những gì `.github/workflows/test.yml` chạy, trên máy này.

Tại sao cần. Một PR đã đỏ vì `tools/check/check_plan_variety.py` kéo theo
`joblib` qua chuỗi import, mà job chạy nó **không cài gói nào**. Trên máy
người viết thì xanh — Python hệ thống ở đây có sẵn joblib, numpy, pymysql vì
dịch vụ ML cần chúng. Lỗi không nằm ở phép kiểm, mà ở chỗ nó chưa bao giờ
được chạy bằng một Python trống.

Đó là cả một lớp lỗi, không phải một lần xui: *chạy được vì máy tôi có thứ
mà workflow không cài*. Một image mô phỏng môi trường production không bắt
được lớp lỗi này — production có đủ joblib, numpy và cả mô hình đã huấn
luyện, nên nó xanh y như máy này. Thứ bắt được là ngược lại: chạy mỗi job
bằng **đúng những gì job đó cài, không hơn**.

Nên với mỗi job dùng Python, tệp này tạo một virtualenv **riêng cho job đó**,
trống rỗng, và chỉ cài vào đó đúng những gói mà `run: pip install ...` của
chính job ấy khai. Mỗi job một venv chứ không dùng chung: `pymysql` của job
`schema` mà rò sang job `rules` thì `rules` lại xanh nhầm, đúng kiểu nhầm đã
xảy ra.

Tệp này KHÔNG chép lại danh sách lệnh. Nó đọc `test.yml` và phân loại từng
`run:` theo *hình dạng* — `pip install …`, `python …`, `dotnet …`,
`flutter …` — rồi chạy bằng trình thông dịch tương ứng. Một bước có hình dạng
lạ thì nó DỪNG và nói ra, chứ không lặng lẽ bỏ qua. Workflow thêm bước mà ở
đây không biết chạy, đó là một lỗi cần người đọc, không phải một bước được
miễn.

## Một bước không bao giờ được chạy nguyên văn

Job `schema` có:

    mysql -h 127.0.0.1 -P 3306 -u root -pci < db/schema.sql

Trên runner thì vô hại: MySQL ở đó là một container sống vài phút. Trên máy
này thì `db/schema.sql` mở đầu bằng `DROP DATABASE IF EXISTS nutrition_rec` —
chạy nó nghĩa là xoá sạch cơ sở dữ liệu đang làm việc. Chuyện này đã xảy ra
một lần thật, mất 305 món (xem `tools/check/test_schema_build.py`).

Nên bước ấy được **thay** bằng `test_schema_build.py`, tệp dựng lược đồ vào
một cơ sở dữ liệu nháp và tự kiểm rằng nó đang thật sự đứng trên bản nháp.
Việc thay thế này được in ra mỗi lượt chạy, không giấu.

Vì lý do đó, `env:` của một bước cũng không được chuyển tiếp. `MYSQL_USER:
root` / `MYSQL_PASSWORD: ci` của runner trỏ vào container của runner; ở đây
chúng sẽ trỏ vào MySQL thật. Thiếu chúng thì `_env` đọc `.env`, là đúng thứ
cần.

## Dùng

    python tools/check/preflight.py              # cả năm job, rẻ trước
    python tools/check/preflight.py --list       # chỉ in ra sẽ chạy gì
    python tools/check/preflight.py --only rules,admin
    python tools/check/preflight.py --skip mobile
    python tools/check/preflight.py --keep-going # đừng dừng ở job hỏng đầu

Thứ tự là rẻ → đắt (`rules`, `admin`, `schema`, `backend`, `mobile`), và mặc
định dừng ở job hỏng đầu tiên: hai job Python chạy trong vài giây, nên phần
lớn lỗi lộ ra trước khi `flutter test` kịp khởi động.
"""

from __future__ import annotations

import argparse
import json
import os
import shutil
import subprocess
import sys
import time
from dataclasses import dataclass, field
from pathlib import Path

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))

from tools import _env  # noqa: E402

_env.use_utf8()

# Các job in ra console qua tiến trình con của chúng. Khi đầu ra của tệp này
# bị dẫn vào tệp hay vào `tail`, Python gom đệm theo khối còn tiến trình con
# thì không — nên dòng "đang chạy job nào" sẽ hiện ra SAU cả đầu ra của job
# đó. Bật đệm theo dòng để thứ tự đọc được đúng thứ tự xảy ra.
try:
    sys.stdout.reconfigure(line_buffering=True)
except (AttributeError, ValueError):  # pragma: no cover
    pass

try:
    import yaml
except ModuleNotFoundError:  # pragma: no cover - chỉ xảy ra khi thiếu gói
    print("Thiếu PyYAML — tệp này đọc test.yml.  pip install pyyaml")
    raise SystemExit(2)

WORKFLOW = _env.ROOT / ".github" / "workflows" / "test.yml"

#: Thứ tự chạy: rẻ trước. Job mới trong workflow mà chưa có tên ở đây vẫn
#: chạy, nhưng chạy cuối và được nói ra — xếp nó vào đâu là việc của người
#: đọc, không đoán hộ được.
ORDER = ("rules", "admin", "schema", "backend", "mobile")

#: Một venv vừa tạo có sẵn chừng này. Nhiều hơn nghĩa là có ai đó đã cài thêm
#: vào, và khi ấy nó không còn mô phỏng runner nữa.
VENV_BASELINE = {"pip", "setuptools", "wheel", "pkg_resources", "distribute"}

#: Bước phải thay vì chạy nguyên văn sẽ xoá cơ sở dữ liệu thật. Khoá theo
#: chuỗi nhận dạng xuất hiện trong lệnh.
SUBSTITUTE = {
    "db/schema.sql": (
        ["tools/check/test_schema_build.py"],
        "dựng lược đồ vào CSDL nháp thay vì DROP DATABASE lên CSDL thật",
    ),
}

BAR = "=" * 62


@dataclass(frozen=True)
class Step:
    """Một `run:` của workflow."""

    command: str
    workdir: str | None
    env_keys: tuple[str, ...]


@dataclass(frozen=True)
class Job:
    job_id: str
    name: str
    steps: tuple[Step, ...]
    #: Bản SDK mà workflow ghim, theo `with:` của các action `setup-*`.
    pins: dict[str, str] = field(default_factory=dict)


@dataclass
class Task:
    """Một bước đã dịch sang lệnh chạy được ở đây."""

    argv: list[str]
    cwd: Path
    shown: str
    note: str = ""


class Plan:
    """Kế hoạch của một job, cùng những điều cần nói ra trước khi chạy."""

    def __init__(self, job: Job) -> None:
        self.job = job
        self.tasks: list[Task] = []
        self.notes: list[str] = []
        self.error: str | None = None


# ----------------------------------------------------------------------------
# Đọc workflow
# ----------------------------------------------------------------------------

def read_workflow() -> dict[str, Job]:
    data = yaml.safe_load(WORKFLOW.read_text(encoding="utf-8"))
    jobs: dict[str, Job] = {}

    for job_id, body in data["jobs"].items():
        steps: list[Step] = []
        pins: dict[str, str] = {}

        for step in body.get("steps", []):
            if "uses" in step:
                action = str(step["uses"]).split("@")[0]
                with_ = step.get("with") or {}
                if action == "actions/setup-python":
                    pins["python"] = str(with_.get("python-version", ""))
                elif action == "actions/setup-dotnet":
                    pins["dotnet"] = str(with_.get("dotnet-version", ""))
                elif action == "subosito/flutter-action":
                    pins["flutter"] = str(with_.get("flutter-version", ""))
                continue

            if "run" not in step:
                continue

            # `run: >` gập dòng, nên lệnh về đây có xuống dòng ở giữa.
            command = " ".join(str(step["run"]).split())
            steps.append(
                Step(
                    command=command,
                    workdir=step.get("working-directory"),
                    env_keys=tuple((step.get("env") or {}).keys()),
                )
            )

        jobs[job_id] = Job(
            job_id=job_id,
            name=str(body.get("name", job_id)),
            steps=tuple(steps),
            pins=pins,
        )

    return jobs


def ordered(jobs: dict[str, Job]) -> list[Job]:
    known = [jobs[j] for j in ORDER if j in jobs]
    extra = [jobs[j] for j in jobs if j not in ORDER]
    return known + extra


# ----------------------------------------------------------------------------
# Trình thông dịch
# ----------------------------------------------------------------------------

def base_python(version: str) -> tuple[str, str]:
    """Python để tạo venv từ đó, khớp `python-version` của workflow.

    Trả về (đường dẫn, lời ghi chú). Không tìm thấy đúng bản thì dùng bản
    đang chạy và nói ra — lệch bản nhỏ vẫn bắt được lỗi thiếu gói, là thứ
    tệp này sinh ra để bắt.
    """
    want = version.strip()
    if want:
        for argv in ([shutil.which("py") or "py", f"-{want}"], [f"python{want}"]):
            if not argv[0]:
                continue
            try:
                found = subprocess.run(
                    [*argv, "-c", "import sys; print(sys.executable)"],
                    capture_output=True, text=True, timeout=30,
                )
            except (OSError, subprocess.SubprocessError):
                continue
            if found.returncode == 0 and found.stdout.strip():
                return found.stdout.strip(), ""

    running = ".".join(str(n) for n in sys.version_info[:2])
    return sys.executable, (
        f"không tìm thấy Python {want} trên máy, dùng {running} đang chạy"
        if want and want != running else ""
    )


def venv_python(root: Path) -> Path:
    if os.name == "nt":
        return root / "Scripts" / "python.exe"
    return root / "bin" / "python"


def installed(python: Path) -> set[str]:
    out = subprocess.run(
        [str(python), "-m", "pip", "list", "--format=json", "--disable-pip-version-check"],
        capture_output=True, text=True,
    )
    if out.returncode != 0:
        return set()
    try:
        return {str(p["name"]).lower() for p in json.loads(out.stdout or "[]")}
    except (json.JSONDecodeError, KeyError, TypeError):
        return set()


def make_venv(job: Job, venv_root: Path, plan: Plan) -> Path | None:
    """Venv trống của một job, tạo nếu chưa có, kiểm nếu đã có."""
    home = venv_root / job.job_id
    python = venv_python(home)

    if not python.exists():
        base, note = base_python(job.pins.get("python", ""))
        if note:
            plan.notes.append(note)
        made = subprocess.run([base, "-m", "venv", str(home)], capture_output=True, text=True)
        if made.returncode != 0:
            plan.error = f"không tạo được venv ở {home}: {made.stderr.strip()[:200]}"
            return None
        plan.notes.append(f"vừa tạo venv trống cho job: {home}")

    # Những gói chính job này khai, và chỉ chúng.
    declared = {
        word.lower()
        for step in job.steps
        if step.command.startswith("pip install ")
        for word in step.command.split()[2:]
        if not word.startswith("-")
    }
    extra = installed(python) - VENV_BASELINE - declared
    if extra:
        plan.error = (
            f"venv {home} có gói mà workflow không cài: {sorted(extra)}. "
            "Nó không còn mô phỏng runner nữa — xoá thư mục đó rồi chạy lại."
        )
        return None

    return python


def runnable(command: str) -> list[str] | None:
    """Lệnh SDK ngoài, giải ra đường dẫn thật.

    Trên Windows `flutter` là một tệp `.bat`, mà `CreateProcess` không chạy
    thẳng được, nên nó phải đi qua `cmd /c`.
    """
    parts = command.split()
    found = shutil.which(parts[0])
    if not found:
        return None
    if os.name == "nt" and Path(found).suffix.lower() in (".bat", ".cmd"):
        return ["cmd", "/c", found, *parts[1:]]
    return [found, *parts[1:]]


# ----------------------------------------------------------------------------
# Dịch workflow sang lệnh chạy được ở đây
# ----------------------------------------------------------------------------

def plan_job(job: Job, venv_root: Path) -> Plan:
    plan = Plan(job)

    needs_python = any(
        step.command.startswith(("python ", "pip ")) or "db/schema.sql" in step.command
        for step in job.steps
    )
    python: Path | None = None
    if needs_python:
        python = make_venv(job, venv_root, plan)
        if python is None:
            return plan

    for step in job.steps:
        cwd = _env.ROOT / step.workdir if step.workdir else _env.ROOT

        if step.env_keys:
            plan.notes.append(
                f"bỏ `env:` của runner ({', '.join(step.env_keys)}) — ở đây `.env` nói"
            )

        swapped = next((key for key in SUBSTITUTE if key in step.command), None)
        if swapped:
            script, why = SUBSTITUTE[swapped]
            plan.notes.append(f"THAY `{step.command}` → `{' '.join(script)}`: {why}")
            plan.tasks.append(
                Task(argv=[str(python), *script], cwd=cwd, shown=" ".join(script))
            )
            continue

        if step.command.startswith("pip install "):
            packages = [w for w in step.command.split()[2:] if not w.startswith("-")]
            plan.tasks.append(
                Task(
                    argv=[str(python), "-m", "pip", "install", "--quiet",
                          "--disable-pip-version-check", *packages],
                    cwd=cwd,
                    shown=f"pip install {' '.join(packages)}  (vào venv của job)",
                )
            )
            continue

        if step.command.startswith("python "):
            plan.tasks.append(
                Task(
                    argv=[str(python), *step.command.split()[1:]],
                    cwd=cwd,
                    shown=step.command,
                )
            )
            continue

        if step.command.split()[0] in ("dotnet", "flutter"):
            argv = runnable(step.command)
            if argv is None:
                plan.error = f"không có `{step.command.split()[0]}` trên PATH"
                return plan
            plan.tasks.append(Task(argv=argv, cwd=cwd, shown=step.command))
            continue

        plan.error = (
            f"không biết chạy bước này ở máy: `{step.command}`. "
            "Workflow có bước mới — thêm cách chạy nó vào preflight.py, "
            "đừng để nó chạy ở CI mà không chạy ở đây."
        )
        return plan

    return plan


def check_pins(job: Job) -> list[str]:
    """SDK trên máy có cùng bản với bản workflow ghim không."""
    out: list[str] = []

    want = job.pins.get("dotnet", "")
    if want:
        found = shutil.which("dotnet")
        if found:
            got = subprocess.run([found, "--version"], capture_output=True, text=True)
            have = got.stdout.strip()
            # '10.0.x' khớp mọi bản vá của 10.0.
            if have and not have.startswith(want.replace(".x", "").rstrip(".")):
                out.append(f"dotnet máy {have}, workflow ghim {want}")

    want = job.pins.get("flutter", "")
    if want:
        argv = runnable("flutter --version")
        if argv:
            got = subprocess.run(argv, capture_output=True, text=True)
            first = (got.stdout or "").splitlines()[:1]
            have = first[0].split()[1] if first and len(first[0].split()) > 1 else ""
            if have and have != want:
                out.append(f"flutter máy {have}, workflow ghim {want}")

    return out


# ----------------------------------------------------------------------------
# Chạy
# ----------------------------------------------------------------------------

def run_job(plan: Plan) -> tuple[bool, float]:
    started = time.perf_counter()
    for task in plan.tasks:
        print(f"\n  $ {task.shown}")
        result = subprocess.run(task.argv, cwd=str(task.cwd))
        if result.returncode != 0:
            return False, time.perf_counter() - started
    return True, time.perf_counter() - started


def main() -> int:
    ap = argparse.ArgumentParser(
        description="Chạy các job của .github/workflows/test.yml trên máy này.",
    )
    ap.add_argument("--only", default="", help="chỉ những job này, cách nhau bởi dấu phẩy")
    ap.add_argument("--skip", default="", help="bỏ những job này")
    ap.add_argument("--list", action="store_true", help="in kế hoạch rồi dừng")
    ap.add_argument("--keep-going", action="store_true", help="đừng dừng ở job hỏng đầu tiên")
    ap.add_argument(
        "--venv-root",
        default=str(_env.ROOT / ".venv" / "ci"),
        help="nơi để các venv của job (mặc định nằm trong .venv/, đã gitignore)",
    )
    args = ap.parse_args()

    if not WORKFLOW.exists():
        print(f"Không thấy {WORKFLOW}")
        return 2

    jobs = ordered(read_workflow())
    only = {j.strip() for j in args.only.split(",") if j.strip()}
    skip = {j.strip() for j in args.skip.split(",") if j.strip()}

    unknown = (only | skip) - {job.job_id for job in jobs}
    if unknown:
        print(f"Không có job tên {sorted(unknown)}. Có: {[job.job_id for job in jobs]}")
        return 2

    chosen = [j for j in jobs if (not only or j.job_id in only) and j.job_id not in skip]
    late = [j.job_id for j in chosen if j.job_id not in ORDER]
    if late:
        print(f"Lưu ý: workflow có job chưa xếp thứ tự trong preflight.py: {late} — chạy cuối.\n")

    venv_root = Path(args.venv_root)
    plans = [plan_job(job, venv_root) for job in chosen]

    print(BAR)
    print(f"PREFLIGHT — {len(plans)} job của {WORKFLOW.relative_to(_env.ROOT)}")
    print(BAR)
    for plan in plans:
        print(f"\n{plan.job.job_id}  ({plan.job.name})")
        for note in plan.notes:
            print(f"    · {note}")
        for warn in check_pins(plan.job):
            print(f"    ! {warn}")
        if plan.error:
            print(f"    ✗ {plan.error}")
            continue
        for task in plan.tasks:
            print(f"    $ {task.shown}")

    if args.list:
        return 1 if any(p.error for p in plans) else 0

    failed: list[str] = []
    timings: list[tuple[str, float]] = []

    for plan in plans:
        print(f"\n{BAR}\n{plan.job.job_id}  ({plan.job.name})\n{BAR}")
        if plan.error:
            print(f"  ✗ {plan.error}")
            failed.append(plan.job.job_id)
            if not args.keep_going:
                break
            continue

        ok, took = run_job(plan)
        timings.append((plan.job.job_id, took))
        print(f"\n  {'✓' if ok else '✗'} {plan.job.job_id} — {took:.1f}s")
        if not ok:
            failed.append(plan.job.job_id)
            if not args.keep_going:
                break

    print(f"\n{BAR}")
    for job_id, took in timings:
        mark = "✗" if job_id in failed else "✓"
        print(f"  {mark} {job_id:<10} {took:6.1f}s")
    if failed:
        print(f"\n{len(failed)} JOB HỎNG: {', '.join(failed)}")
        print("Đẩy lên bây giờ thì CI cũng đỏ như vậy.")
        print(BAR)
        return 1
    ran = len(timings)
    print(f"\n{ran}/{len(plans)} JOB XANH — CI sẽ thấy đúng như vậy.")
    print(BAR)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
