#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Measure the +/-10 % energy commitment across the whole cohort.

The proposal commits to every day's plan landing within 10 % of the user's
energy target. Three gates already assert that -- `check_step4.py`,
`smoke_backend.py` and `smoke_ml_api.py` -- but each asserts it on **the plans
that gate happens to build**, a handful between them. "Within 10 %" as a claim
about the system is a claim about the cohort, and nothing measured it that
way, so the figure in the report had no measurement behind it. This file is
that measurement.

Three decisions worth stating, because each could reasonably have gone the
other way and the number would then mean something different:

**It goes through `POST /plan`, not `MenuBuilder` directly.** The commitment
is about what the system serves, and a served plan has been through the F1
safety filter, the `alpha*ML + (1-alpha)*cosine` blend and phase 5's repair.
Driving the builder directly would skip all three and measure a plan nobody is
ever shown.

**Every user gets several plans, not one.** Phase 1 draws 30 % of the day as
exploration, so a plan is a *sample*, not a function of the profile. One plan
per user would measure one draw and call it the cohort. Each repeat uses a
distinct seed, and `--repeats` is the number of draws per person.

**The worst plan decides the verdict, not the average.** A mean deviation of
4 % over a cohort where one person's day sits at 18 % does not honour the
commitment; it hides the one case that breaks it. The summary therefore leads
with the maximum, and the exit code follows the maximum.

Energy is the headline, but a day inside +/-10 % that breaks a sodium ceiling
is not a success either, so `nutrientViolations` is counted alongside -- and
`unenforceableTargets` kept separate from it, because a threshold the
catalogue cannot measure (today only `purine_mg`) is unchecked, not satisfied.

It writes nothing: `/plan` is read-only by design, the row belongs to the
backend.

Run (the ML Service must be running):
    python tools/run/run_ml_service.py --port 8077      # in another window
    python tools/check/check_energy_cohort.py --base http://127.0.0.1:8077
"""

from __future__ import annotations

import argparse
import json
import pathlib
import statistics
import sys
import urllib.error
import urllib.request

ROOT = pathlib.Path(__file__).resolve().parent.parent.parent
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(ROOT / "tools"))

import _env  # noqa: E402

from ml.core.db import connect  # noqa: E402

BASE = "http://127.0.0.1:8000"
KEY_ENV = "ML_INTERNAL_KEY"

#: The proposal's commitment, as a percentage of the energy target. It also
#: lives in `MenuBuilder.max_energy_deviation` and `DailyPlan.within_tolerance`;
#: this is a measurement against it, not a second definition of it.
TOLERANCE_PCT = 10.0


def call(base: str, path: str, body, key: str, timeout: int = 60):
    """Call the service; returns `(HTTP status, JSON body or None)`."""
    data = json.dumps(body).encode()
    req = urllib.request.Request(base + path, data=data, method="POST")
    req.add_header("Content-Type", "application/json")
    req.add_header("X-Internal-Key", key)
    try:
        with urllib.request.urlopen(req, timeout=timeout) as r:
            return r.status, json.loads(r.read().decode() or "null")
    except urllib.error.HTTPError as e:
        raw = e.read().decode()
        try:
            return e.code, json.loads(raw or "null")
        except json.JSONDecodeError:
            return e.code, {"raw": raw}
    except urllib.error.URLError as e:
        return 0, {"raw": str(e.reason)}


def error_code(body) -> str:
    """The `error.code` out of an envelope, whatever shape it arrived in."""
    if not isinstance(body, dict):
        return ""
    for key in ("error", "detail"):
        inner = body.get(key)
        if isinstance(inner, dict) and inner.get("code"):
            return str(inner["code"])
    if body.get("code"):
        return str(body["code"])
    return ""


def cohort(cn) -> list[dict]:
    """Everyone Step 1 has run for.

    A user with no `daily_calories_target` has no target to be within 10 % of,
    and `/plan` answers `422 ONBOARDING_REQUIRED` for them. Counting those as
    failures would report an onboarding state as a broken commitment, so they
    are listed apart instead.
    """
    with cn.cursor() as cur:
        cur.execute(
            "SELECT u.id, u.email, hp.daily_calories_target AS target "
            "FROM users u JOIN health_profiles hp ON hp.user_id = u.id "
            "ORDER BY u.created_at, u.id"
        )
        return list(cur.fetchall())


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", default=BASE, help=f"default {BASE}")
    parser.add_argument(
        "--repeats", type=int, default=3,
        help="plans per user, each with its own seed (default 3)",
    )
    parser.add_argument(
        "--seed", type=int, default=1,
        help="the first seed; repeat n uses seed + n (default 1)",
    )
    parser.add_argument("--date", default=None, help="plan date, default today")
    parser.add_argument(
        "--limit", type=int, default=None,
        help="only the first N users, for a quick run",
    )
    parser.add_argument(
        "--tolerance", type=float, default=TOLERANCE_PCT,
        help=f"the ceiling in percent (default {TOLERANCE_PCT})",
    )
    t = parser.parse_args(argv)

    _env.load_env()
    _env.use_utf8()
    key = _env.require(KEY_ENV)

    cn = connect(None)
    try:
        users = cohort(cn)
    finally:
        cn.close()
    if t.limit:
        users = users[: t.limit]
    if not users:
        print("No user has a health profile, so there is nothing to measure.")
        return 1

    print(f"{len(users)} users x {t.repeats} plans = "
          f"{len(users) * t.repeats} plans, tolerance +/-{t.tolerance:g}%")
    print(f"service: {t.base}")
    print()

    plans: list[dict] = []
    no_target: list[tuple[str, str]] = []
    errors: list[tuple[str, int, str]] = []
    model_versions: set[str] = set()
    sources: dict[str, int] = {}

    for user in users:
        for n in range(t.repeats):
            body = {"userId": user["id"], "seed": t.seed + n}
            if t.date:
                body["planDate"] = t.date
            status, got = call(t.base, "/plan", body, key)
            if status == 200 and isinstance(got, dict):
                plans.append({
                    "email": user["email"],
                    "seed": t.seed + n,
                    "dev": float(got["calorieDeviationPct"]),
                    "within": bool(got["withinTolerance"]),
                    "target": float(got["targetCaloriesKcal"]),
                    "actual": float(got["actualCaloriesKcal"]),
                    "violations": got.get("nutrientViolations") or [],
                    "unenforceable": got.get("unenforceableTargets") or [],
                })
                model_versions.add(str(got.get("modelVersion")))
                src = str(got.get("generationSource"))
                sources[src] = sources.get(src, 0) + 1
                continue
            code = error_code(got)
            # Not a broken commitment: this person has not finished onboarding,
            # so there is no target for a plan to be within 10 % of.
            if code in ("ONBOARDING_REQUIRED", "PROFILE_REQUIRED"):
                no_target.append((user["email"], code))
                break
            errors.append((user["email"], status, code or json.dumps(got)[:120]))
            break

    if not plans:
        print("No plan was built, so there is nothing to measure.")
        for email, status, why in errors[:10]:
            print(f"  {email}: HTTP {status} {why}")
        return 1

    devs = [abs(p["dev"]) for p in plans]
    signed = [p["dev"] for p in plans]
    over = [p for p in plans if abs(p["dev"]) > t.tolerance]

    print("absolute deviation from the energy target")
    print(f"  plans measured    {len(plans)}")
    print(f"  max               {max(devs):6.2f}%")
    print(f"  mean              {statistics.fmean(devs):6.2f}%")
    print(f"  median            {statistics.median(devs):6.2f}%")
    print(f"  min               {min(devs):6.2f}%")
    print(f"  over {t.tolerance:g}%           {len(over)}")
    print()
    # Signed as well as absolute, because short of target and over target are
    # different failures: the first underfeeds, the second is the one a
    # weight-loss goal cannot tolerate.
    short = [d for d in signed if d < 0]
    above = [d for d in signed if d > 0]
    print(f"signed: {len(short)} short of target, {len(above)} over, "
          f"{sum(1 for d in signed if d == 0)} exact")
    # `min(signed)` would print `+0.00%` as the worst shortfall when nothing
    # fell short, which reads as a measured value rather than an empty set.
    print(f"  worst short       "
          + (f"{min(short):+6.2f}%" if short else "none fell short"))
    print(f"  worst over        "
          + (f"{max(above):+6.2f}%" if above else "none went over"))
    print()

    print("histogram")
    for lo, hi in ((0, 2), (2, 4), (4, 6), (6, 8), (8, 10)):
        n = sum(1 for d in devs if lo <= d < hi)
        print(f"  {lo:2d}-{hi:2d}%  {n:4d}  {'#' * round(40 * n / len(plans))}")
    n = sum(1 for d in devs if d >= 10)
    print(f"  >=10%   {n:4d}  {'#' * round(40 * n / len(plans))}")
    print()

    print("the five widest plans")
    for p in sorted(plans, key=lambda p: -abs(p["dev"]))[:5]:
        print(f"  {p['dev']:+7.2f}%  {p['actual']:7.1f} / {p['target']:7.1f} kcal"
              f"  seed {p['seed']:<4} {p['email']}")
    print()

    with_viol = [p for p in plans if p["violations"]]
    unenf = {str(u) for p in plans for u in p["unenforceable"]}
    print(f"nutrient thresholds: {len(with_viol)} of {len(plans)} plans carry a "
          f"violation phase 5 could not repair")
    for p in with_viol[:5]:
        names = ", ".join(
            str(v.get("nutrient", v)) if isinstance(v, dict) else str(v)
            for v in p["violations"])
        print(f"  {p['email']}  seed {p['seed']}: {names}")
    print(f"unenforceable (unchecked, NOT satisfied): "
          f"{', '.join(sorted(unenf)) if unenf else 'none'}")
    print()

    print(f"model: {', '.join(sorted(model_versions))}")
    print("generation source: "
          + ", ".join(f"{k}={v}" for k, v in sorted(sources.items())))
    if no_target:
        print(f"skipped, no energy target yet ({len(no_target)}): "
              + ", ".join(e for e, _ in no_target[:5])
              + (" ..." if len(no_target) > 5 else ""))
    if errors:
        print(f"FAILED to build a plan ({len(errors)}):")
        for email, status, why in errors[:10]:
            print(f"  {email}: HTTP {status} {why}")

    print("=" * 70)
    # `withinTolerance` is the service's own verdict. Checking it against the
    # arithmetic matters because the report quotes the field: a field that
    # disagrees with the number printed beside it is worse than no field.
    disagree = [p for p in plans
                if p["within"] != (abs(p["dev"]) <= TOLERANCE_PCT)]
    if disagree:
        print(f"{len(disagree)} plans where withinTolerance disagrees with "
              f"calorieDeviationPct - the service contradicts itself.")
        return 1
    if errors:
        print(f"{len(plans)} plans measured, but {len(errors)} users could not "
              f"get one. Not a result until that is explained.")
        return 1
    if over:
        print(f"{len(over)} of {len(plans)} plans exceed {t.tolerance:g}% - "
              f"worst {max(devs):.2f}%. The commitment does NOT hold.")
        return 1
    print(f"All {len(plans)} plans across {len(users) - len(no_target)} users "
          f"are within {t.tolerance:g}% of the energy target "
          f"(worst {max(devs):.2f}%).")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
