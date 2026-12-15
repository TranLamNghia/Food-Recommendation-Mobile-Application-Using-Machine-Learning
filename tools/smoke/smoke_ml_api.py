#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""End-to-end test of the ML Service's 11 internal endpoints, against the real
database.

The counterpart of `tools/smoke/smoke_backend.py` for the ML layer, and needed for
the same reason: `tools/check/check_ml.py` checks the formulas as pure arithmetic
with no server, while this file checks the things that **only break once there
is HTTP and a database** — shared-key authentication, error envelopes, the
field-name mapping between Python's `snake_case` and the specification's
`camelCase`, status codes, and the graceful-degradation path.

It creates no new data: it reads a user already in the database and scores
public foods. `POST /profiles/{id}/rebuild` does write — but it writes back
exactly the values `import_swipes` / `import_simulation` already computed, so
repeated runs do not skew the data. One of the checks asserts precisely that.

Run (the ML Service must be running):
    python tools/run/run_ml_service.py       # in another window
    python tools/smoke/smoke_ml_api.py
"""

from __future__ import annotations

import argparse
import json
import pathlib
import sys
import threading
import time
import urllib.error
import urllib.request

ROOT = pathlib.Path(__file__).resolve().parent.parent.parent
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(ROOT / "tools"))

import _env  # noqa: E402

from ml.core.db import connect  # noqa: E402
from ml.core.features import FEATURE_VERSION  # noqa: E402

BASE = "http://127.0.0.1:8000"
KEY_ENV = "ML_INTERNAL_KEY"

_checks = 0
_failures: list[str] = []


def call(method: str, path: str, body=None, key: str | None = None,
         timeout: int = 30):
    """Call the API; returns `(HTTP status, JSON-decoded body or None)`."""
    data = json.dumps(body).encode() if body is not None else None
    req = urllib.request.Request(BASE + path, data=data, method=method)
    if data is not None:
        req.add_header("Content-Type", "application/json")
    if key:
        req.add_header("X-Internal-Key", key)
    try:
        with urllib.request.urlopen(req, timeout=timeout) as r:
            raw = r.read()
            return r.status, (json.loads(raw) if raw else None)
    except urllib.error.HTTPError as e:
        raw = e.read()
        try:
            return e.code, json.loads(raw) if raw else None
        except json.JSONDecodeError:
            return e.code, {"_raw": raw.decode("utf-8", "replace")[:300]}
    except urllib.error.URLError as e:
        print(
            f"\nCould not reach {BASE} — is the ML Service running?\n"
            f"  {e}\nStart it first: python tools/run/run_ml_service.py",
            file=sys.stderr,
        )
        raise SystemExit(2)


def check(label: str, passed: bool, detail: str = "") -> bool:
    global _checks
    _checks += 1
    print(
        f"  {'[ok]' if passed else '[BAD]'} {label}"
        + (f"  {detail}" if detail and not passed else "")
    )
    if not passed:
        _failures.append(f"{label} — {detail}" if detail else label)
    return passed


def equals(label: str, got, want) -> bool:
    return check(label, got == want, f"got {got!r}, wanted {want!r}")


def error_code(body) -> str | None:
    if isinstance(body, dict):
        return (body.get("error") or {}).get("code")
    return None


def _count(statement: str) -> int:
    """One scalar count, for the before/after checks."""
    cn = connect(None)
    try:
        with cn.cursor() as cur:
            cur.execute(statement)
            return int(list(cur.fetchone().values())[0])
    finally:
        cn.close()


def _models() -> dict[int, dict]:
    cn = connect(None)
    try:
        with cn.cursor() as cur:
            cur.execute(
                "SELECT id, version, algorithm, is_active, artifact_path "
                "FROM ml_models"
            )
            return {int(d["id"]): d for d in cur.fetchall()}
    finally:
        cn.close()


def _serving_version() -> str | None:
    for d in _models().values():
        if int(d["is_active"]) == 1:
            return str(d["version"])
    return None


def _wait_for_new_model(before: dict[int, dict], seconds: int) -> dict | None:
    """Wait for a new `ml_models` row to appear, for at most `seconds`."""
    deadline = time.time() + seconds
    while time.time() < deadline:
        for model_id, d in _models().items():
            if model_id not in before:
                return d
        time.sleep(1.0)
    return None


def _delete_model(d: dict) -> bool:
    """Delete an `ml_models` row and its artifact file."""
    cn = connect(None)
    try:
        with cn.cursor() as cur:
            cur.execute("DELETE FROM ml_models WHERE id = %s", (d["id"],))
            deleted = cur.rowcount
        cn.commit()
    finally:
        cn.close()
    path = ROOT / str(d.get("artifact_path") or "")
    if d.get("artifact_path") and path.exists():
        path.unlink()
    return deleted == 1


def main(argv: list[str] | None = None) -> int:
    global BASE
    _env.use_utf8()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", default=BASE,
                        help="the ML Service address")
    args = parser.parse_args(argv)
    BASE = args.base.rstrip("/")

    key = _env.get(KEY_ENV, "")
    if not key:
        print(
            f"{KEY_ENV} is missing from .env. Run "
            "`python tools/run/run_ml_service.py` once to have it generated.",
            file=sys.stderr,
        )
        return 1

    # -- Fetch real data to test with --
    cn = connect(None)
    try:
        with cn.cursor() as cur:
            cur.execute(
                "SELECT p.user_id, p.n_signals, p.stage, p.sum_abs_weight "
                "FROM user_preference_profiles p "
                "ORDER BY p.n_signals DESC LIMIT 1"
            )
            profile = cur.fetchone()
            cur.execute(
                "SELECT id FROM foods WHERE owner_id IS NULL AND is_active = 1 "
                "ORDER BY id LIMIT 8"
            )
            foods = [d["id"] for d in cur.fetchall()]
            cur.execute(
                "SELECT dataset_version v, COUNT(*) n FROM ml_training_samples "
                "GROUP BY dataset_version ORDER BY n DESC LIMIT 1"
            )
            dataset = cur.fetchone()
    finally:
        cn.close()

    if profile is None or len(foods) < 4:
        print(
            "The database has no preference profile yet, or too few foods.\n"
            "Load first: python tools/data/import_simulation.py --apply",
            file=sys.stderr,
        )
        return 1

    uid = profile["user_id"]
    print(f"ML Service: {BASE}")
    print(
        f"Test data: user {uid[:8]}… (n_signals={profile['n_signals']}, "
        f"{profile['stage']}) · {len(foods)} foods"
    )

    # -- GET /health --
    print("\n§8.5  GET /health")
    status, body = call("GET", "/health")
    equals("health returns 200", status, 200)
    check(
        "requires no key — an infrastructure liveness probe carries no "
        "application secret",
        status == 200,
    )
    equals("featureVersion matches the source",
           (body or {}).get("featureVersion"), FEATURE_VERSION)
    check(
        "status is one of {healthy, degraded}",
        (body or {}).get("status") in ("healthy", "degraded"),
        f"got {(body or {}).get('status')!r}",
    )
    has_model = (body or {}).get("activeModel") is not None
    if has_model:
        active = body["activeModel"]
        check(
            "activeModel carries a version and an algorithm",
            bool(active.get("version")) and bool(active.get("algorithm")),
            f"got {active!r}",
        )
        equals("status = healthy when a model is present", body["status"],
               "healthy")
    else:
        equals("status = degraded with no model", body["status"], "degraded")
        check("degraded comes with a readable reason",
              bool((body or {}).get("reason")))

    # -- Authentication --
    print("\n§8     Authentication via X-Internal-Key")
    status, body = call("POST", "/predict",
                        {"userId": uid, "candidateFoodIds": foods})
    equals("a missing key gives 401", status, 401)
    equals("the error code is UNAUTHORIZED", error_code(body), "UNAUTHORIZED")
    status, body = call(
        "POST", "/predict", {"userId": uid, "candidateFoodIds": foods},
        key="wrong-key"
    )
    equals("a wrong key gives 401", status, 401)
    check(
        'the error envelope is {"error": {code, message}} as in §2.5',
        isinstance(body, dict) and "error" in body,
        f"got {body!r}",
    )

    # -- POST /predict --
    print("\n§8.1  POST /predict")
    status, body = call(
        "POST",
        "/predict",
        {"userId": uid, "candidateFoodIds": foods,
         "contextMealType": "lunch"},
        key=key,
    )
    equals("predict returns 200", status, 200)
    scores = (body or {}).get("scores") or []
    equals("scores as many foods as were sent", len(scores), len(foods))
    check(
        "every returned foodId was in the list that was sent",
        all(s["foodId"] in foods for s in scores),
    )
    check(
        "the scores are within [0, 1]",
        all(0.0 <= s["score"] <= 1.0 for s in scores),
        f"got {[s['score'] for s in scores][:5]}",
    )
    check(
        "already sorted by score descending",
        all(scores[i]["score"] >= scores[i + 1]["score"]
            for i in range(len(scores) - 1)),
    )
    check(
        "each food carries all three score components, separated so the "
        "result can be traced back",
        all(
            "scoreContent" in s and "scoreRule" in s and "scoreMl" in s
            for s in scores
        ),
    )
    equals("featureVersion in the response", body.get("featureVersion"),
           FEATURE_VERSION)
    check(
        "stage is one of the four stages",
        body.get("stage") in ("cold", "content", "hybrid", "ml"),
        f"got {body.get('stage')!r}",
    )
    check(
        "alpha is within [0, 1]",
        0.0 <= float(body.get("alpha", -1)) <= 1.0,
        f"got {body.get('alpha')!r}",
    )
    check(
        "elapsedMs is present and under the backend's 2-second budget",
        isinstance(body.get("elapsedMs"), int) and body["elapsedMs"] < 2000,
        f"got {body.get('elapsedMs')!r} ms",
    )
    # The `hybrid`/`ml` stages must carry an ML score; `cold`/`content` must
    # not.
    if body.get("stage") in ("hybrid", "ml"):
        check(
            "the hybrid/ml stages have a non-null scoreMl",
            all(s["scoreMl"] is not None for s in scores),
        )
        check("modelVersion is non-null once a model is in use",
              bool(body.get("modelVersion")))
    else:
        check(
            "the cold/content stages leave scoreMl null",
            all(s["scoreMl"] is None for s in scores),
            f"got {[s['scoreMl'] for s in scores][:3]}",
        )

    # -- The default: no candidate list at all --
    #
    # This is how the backend calls it. The ML service reads the catalogue
    # itself, so one layer decides which foods exist: when the backend also
    # assembled a candidate set, a food it forgot to send and a food F1
    # removed were indistinguishable.
    print("\n§8.1  predict — the whole catalogue, with no candidate list")
    status, body = call("POST", "/predict", {"userId": uid}, key=key)
    equals("a request with no candidateFoodIds returns 200", status, 200)
    all_scores = (body or {}).get("scores") or []
    before = (body or {}).get("nFoodsBeforeF1")
    after = (body or {}).get("nFoodsAfterF1")
    check(
        "nFoodsBeforeF1 and nFoodsAfterF1 are reported — the backend cannot "
        "work them out itself any more",
        isinstance(before, int) and isinstance(after, int),
        f"got {before!r} and {after!r}",
    )
    equals("as many scores as foods survived F1", len(all_scores), after)
    check(
        "F1 cannot keep more foods than exist",
        isinstance(before, int) and isinstance(after, int) and after <= before,
        f"{after} of {before}",
    )
    check(
        "nothing was truncated to `recommend`'s default limit of 20",
        len(all_scores) == after,
        f"got {len(all_scores)} scores for {after} safe foods",
    )
    equals(
        "skippedFoodIds is empty when nothing specific was asked for",
        (body or {}).get("skippedFoodIds"), [],
    )

    # -- excludeFoodIds: the one say over the candidate set the backend keeps
    print("\n§8.1  predict — excludeFoodIds")
    status, body = call(
        "POST", "/predict", {"userId": uid, "excludeFoodIds": foods}, key=key
    )
    equals("a request with excludeFoodIds returns 200", status, 200)
    kept = {s["foodId"] for s in ((body or {}).get("scores") or [])}
    scored_before = {s["foodId"] for s in all_scores}
    check(
        "no excluded food comes back scored — a plan must not repeat a dish "
        "already used today",
        not (kept & set(foods)),
        f"{sorted(kept & set(foods))} came back anyway",
    )
    equals(
        "exactly the excluded foods are gone, nothing else",
        len(scored_before) - len(kept),
        len(scored_before & set(foods)),
    )

    print("\n§8.1  predict — the error cases")
    status, body = call("POST", "/predict",
                        {"userId": uid, "candidateFoodIds": []}, key=key)
    equals("an empty candidateFoodIds gives 422", status, 422)
    status, body = call(
        "POST",
        "/predict",
        {"userId": "00000000-0000-4000-8000-000000000000",
         "candidateFoodIds": foods},
        key=key,
    )
    equals("a userId that does not exist gives 404", status, 404)
    equals("the error code is USER_NOT_FOUND", error_code(body),
           "USER_NOT_FOUND")
    status, body = call("POST", "/predict", {"candidateFoodIds": foods},
                        key=key)
    equals("a missing userId gives 422", status, 422)

    print("\n§8.1  predict — F1 still runs FIRST, even though the backend "
          "sent the candidates")
    status, body = call(
        "POST",
        "/predict",
        {
            "userId": uid,
            "candidateFoodIds": foods
            + ["00000000-0000-4000-8000-0000000000ff"],
            "userFeatures": {"gender": "other", "goal": "gain_weight"},
        },
        key=key,
    )
    equals("a nonexistent food does not break the request", status, 200)
    check(
        "the unscorable food appears in skippedFoodIds",
        "00000000-0000-4000-8000-0000000000ff"
        in (body.get("skippedFoodIds") or []),
        f"got {body.get('skippedFoodIds')!r}",
    )
    check(
        "userFeatures differing from the database is reported in warnings, "
        "not silently ignored",
        any("userFeatures" in w for w in (body.get("warnings") or [])),
        f"got {body.get('warnings')!r}",
    )

    # -- POST /profiles/{id}/rebuild --
    # -- POST /plan — Step 4 --
    #
    # The endpoint the backend calls for a day's meal plan. Everything here
    # is checked against the response alone: a plan that looks like a plan
    # but repeats a dish, misses a required role, or quietly breaches a
    # medical threshold is the failure worth a smoke test.
    print("\n§8.6  POST /plan")
    status, body = call(
        "POST", "/plan",
        {"userId": uid, "planDate": "2026-11-18", "seed": 1},
        key=key,
    )
    equals("plan returns 200", status, 200)
    body = body or {}
    meals = body.get("meals") or []
    equals("a plan has the four meals", len(meals), 4)
    equals(
        "in day order",
        [m["mealType"] for m in meals],
        ["breakfast", "lunch", "dinner", "snack"],
    )

    items = [i for m in meals for i in m["items"]]
    check("the plan has servings", items != [])
    ids = [i["foodId"] for i in items]
    check(
        "no food appears twice in a day",
        len(ids) == len(set(ids)),
        f"{len(ids) - len(set(ids))} repeats",
    )
    check(
        "every predictedScore is in [0, 1], the range the column expects",
        all(0.0 <= i["predictedScore"] <= 1.0 for i in items),
    )
    check(
        "every serving carries a position",
        all(i["position"] >= 1 for i in items),
    )
    check(
        "an exploitation serving sends NULL, not 0 — `exploration_delta IS "
        "NOT NULL` is what tells the two groups apart",
        all(
            i["explorationDelta"] is None or i["explorationDelta"] > 0
            for i in items
        ),
    )

    # The required roles of each meal, from `MEAL_STRUCTURE`. Spelled out
    # rather than imported, so this fails if the structure changes without
    # anyone noticing.
    required = {
        "breakfast": {"main"},
        "lunch": {"main", "side_protein"},
        "dinner": {"main", "side_veg"},
        "snack": {"snack"},
    }
    for meal in meals:
        roles = [i["dishRole"] for i in meal["items"]]
        check(
            f"{meal['mealType']} has its required roles",
            required[meal["mealType"]] <= set(roles),
            f"got {sorted(roles)}",
        )
        check(
            f"{meal['mealType']} has no two servings of the same role",
            len(roles) == len(set(roles)),
            f"got {sorted(roles)}",
        )

    # The commitment made in the thesis proposal, measured on real data.
    check(
        "the energy deviation is within 10 %",
        abs(body.get("calorieDeviationPct", 999)) <= 10,
        f"got {body.get('calorieDeviationPct')} %",
    )
    check("and the flag agrees", body.get("withinTolerance") is True)
    summed = sum(i["kcal"] for i in items)
    check(
        "actualCaloriesKcal is the sum of the servings",
        abs(summed - body.get("actualCaloriesKcal", 0)) < 1.0,
        f"got {body.get('actualCaloriesKcal')} against {summed}",
    )
    check(
        "the Step 1 target is echoed back, for the `meal_plans` row to record",
        body.get("targetCaloriesKcal", 0) > 0,
    )
    check(
        "explorationRatio is inside what `chk_expl_ratio` allows",
        0.0 <= body.get("explorationRatio", -1) <= 0.5,
        f"got {body.get('explorationRatio')}",
    )
    check(
        "the plan says which stage scored it",
        body.get("stage") in ("cold", "content", "hybrid", "ml"),
        f"got {body.get('stage')!r}",
    )
    equals(
        "and which feature space", body.get("featureVersion"), FEATURE_VERSION
    )
    check(
        "a whole plan is built inside the backend's 2-second budget",
        isinstance(body.get("elapsedMs"), int) and body["elapsedMs"] < 2000,
        f"got {body.get('elapsedMs')} ms",
    )

    # A violated threshold must be reported, never hidden; an unmeasurable
    # one must not be reported as met.
    check(
        "the plan states which day-level thresholds it failed",
        isinstance(body.get("nutrientViolations"), list),
    )
    if body.get("unenforceableTargets"):
        check(
            "a plan with an unenforceable threshold does NOT claim its "
            "targets are met — purine is never checked, so it cannot be "
            "reported as satisfied",
            body.get("meetsNutrientTargets") is False,
        )

    # The same seed has to give the same plan, or no checker could compare
    # two runs — and `tools/check/check_step4_parity.py` depends on it.
    status, again = call(
        "POST", "/plan",
        {"userId": uid, "planDate": "2026-11-18", "seed": 1},
        key=key,
    )
    equals("the same request returns 200 again", status, 200)
    equals(
        "the same seed gives the same plan",
        [i["foodId"] for m in (again or {}).get("meals", []) for i in m["items"]],
        ids,
    )

    # excludeFoodIds is the one say over the candidate set the backend keeps.
    dropped = ids[:2]
    status, without = call(
        "POST", "/plan",
        {"userId": uid, "planDate": "2026-11-18", "seed": 1,
         "excludeFoodIds": dropped},
        key=key,
    )
    equals("a plan with excludeFoodIds returns 200", status, 200)
    kept = {
        i["foodId"] for m in (without or {}).get("meals", []) for i in m["items"]
    }
    check(
        "no excluded food comes back in the plan",
        not (kept & set(dropped)),
        f"got {sorted(kept & set(dropped))}",
    )

    print("\n§8.6  plan — the error cases")
    status, body = call("POST", "/plan", {"userId": uid})
    equals("a missing key gives 401", status, 401)
    status, body = call(
        "POST", "/plan",
        {"userId": "00000000-0000-4000-8000-000000000000"}, key=key,
    )
    equals("a userId that does not exist gives 404", status, 404)
    equals("the error code is USER_NOT_FOUND", error_code(body), "USER_NOT_FOUND")
    status, body = call(
        "POST", "/plan", {"userId": uid, "planDate": "18/11/2026"}, key=key,
    )
    equals("a planDate that is not an ISO date gives 400", status, 400)
    status, body = call(
        "POST", "/plan", {"userId": uid, "explorationRatio": 0.9}, key=key,
    )
    equals("an explorationRatio above the 0.5 cap is refused", status, 422)

    # -- mealTypes: rebuilding some meals of a day --
    #
    # A subset needs a stored plan to rebuild inside, and this checker never
    # writes one: `meal_plans` belongs to the backend. So the subset case is
    # checked by the answer it must give without one, which is the answer
    # that keeps a day-level figure from being computed against a single
    # meal.
    print("\n§8.6  plan — mealTypes")
    status, body = call(
        "POST", "/plan",
        {"userId": uid, "planDate": "2026-11-18",
         "mealTypes": ["breakfast", "lunch", "dinner", "snack"]},
        key=key,
    )
    equals("all four meals is the same request as omitting mealTypes",
           status, 200)
    equals(
        "and still answers with four meals",
        len((body or {}).get("meals", [])),
        4,
    )
    check(
        "every serving is one standard portion — Step 4 picks dishes, not "
        "portions",
        all(i["portion"] == 1.0
            for m in (body or {}).get("meals", []) for i in m["items"]),
    )
    summed = sum(
        i["kcal"] for m in (body or {}).get("meals", []) for i in m["items"]
    )
    check(
        "a serving's kcal includes its portion, so the servings add up to "
        "the day",
        abs(summed - (body or {}).get("actualCaloriesKcal", 0)) < 1.0,
        f"{summed} against {(body or {}).get('actualCaloriesKcal')}",
    )

    status, body = call(
        "POST", "/plan",
        {"userId": uid, "planDate": "2026-11-18", "mealTypes": ["snack"]},
        key=key,
    )
    equals("one meal with no stored plan for that day gives 422", status, 422)
    equals("the error code is MEAL_PLAN_REQUIRED", error_code(body),
           "MEAL_PLAN_REQUIRED")

    status, body = call(
        "POST", "/plan", {"userId": uid, "mealTypes": []}, key=key,
    )
    equals("an empty mealTypes is refused, not read as 'all four'",
           status, 400)
    equals("with VALIDATION_FAILED", error_code(body), "VALIDATION_FAILED")

    status, body = call(
        "POST", "/plan", {"userId": uid, "mealTypes": ["brunch"]}, key=key,
    )
    equals("a meal that is not one of the four is refused", status, 400)

    # -- POST /survey-deck - the taste survey's deck (§7.4.1) --
    #
    # The deck decides what every new user's preference vector is built
    # from, so the properties worth checking are the ones that make a deck
    # worth swiping: the right size, no repeats, spread across categories,
    # and the same deck twice for the same user.
    print("\n§8.9  POST /survey-deck")
    status, body = call("POST", "/survey-deck", {"userId": uid, "size": 30},
                        key=key)
    equals("survey-deck returns 200", status, 200)
    body = body or {}
    ids = body.get("foodIds") or []
    equals("the deck has the requested size", len(ids), 30)
    equals("totalItems agrees with the list", body.get("totalItems"), 30)
    check(
        "no food appears twice in one deck",
        len(ids) == len(set(ids)),
        f"{len(ids) - len(set(ids))} repeats",
    )
    check(
        "minRequired never exceeds the deck - a minimum nobody can reach "
        "would lock the user out of onboarding",
        0 < body.get("minRequired", 0) <= len(ids),
        f"got {body.get('minRequired')} for {len(ids)} foods",
    )
    check(
        "the deck is drawn from the F1-safe foods only",
        0 < body.get("nFoodsAfterF1", 0) <= body.get("nFoodsBeforeF1", 0),
        f"{body.get('nFoodsAfterF1')} of {body.get('nFoodsBeforeF1')}",
    )
    check(
        "it covers more than one category - a deck from one corner of the "
        "feature space cannot tell two tastes apart",
        body.get("nCategories", 0) > 1,
        f"{body.get('nCategories')} of {body.get('nCategoriesTotal')}",
    )
    equals("and which feature space", body.get("featureVersion"),
           FEATURE_VERSION)
    check(
        "the spice-coverage limitation is reported on every call, not "
        "discovered later by the reader",
        any("spice" in w for w in body.get("warnings", [])),
        f"got {body.get('warnings')}",
    )
    check(
        "a deck is built inside the backend's 2-second budget",
        isinstance(body.get("elapsedMs"), int) and body["elapsedMs"] < 2000,
        f"got {body.get('elapsedMs')} ms",
    )

    # Deterministic: the traversal starts from the catalogue's centroid and
    # breaks ties by name, so two people surveyed on two different days are
    # asked the same questions and their vectors stay comparable.
    status, again = call("POST", "/survey-deck", {"userId": uid, "size": 30},
                         key=key)
    equals("the same user gets the same deck", (again or {}).get("foodIds"),
           ids)

    # The order is the answer, not an accident: the first food is the most
    # typical of the catalogue, so a shortened form is still well spread.
    status, short = call("POST", "/survey-deck", {"userId": uid, "size": 20},
                         key=key)
    equals("a smaller deck returns 200", status, 200)
    equals(
        "a shorter deck is a PREFIX of the longer one",
        (short or {}).get("foodIds"),
        ids[:20],
    )

    print("\n§8.9  survey-deck - the error cases")
    status, body = call("POST", "/survey-deck", {"userId": uid})
    equals("a missing key gives 401", status, 401)
    status, body = call(
        "POST", "/survey-deck",
        {"userId": "00000000-0000-4000-8000-000000000000"}, key=key,
    )
    equals("a userId that does not exist gives 404", status, 404)
    equals("the error code is USER_NOT_FOUND", error_code(body),
           "USER_NOT_FOUND")
    status, body = call("POST", "/survey-deck", {"userId": uid, "size": 19},
                        key=key)
    equals("a deck smaller than 20 is refused", status, 422)
    status, body = call("POST", "/survey-deck", {"userId": uid, "size": 51},
                        key=key)
    equals("a deck larger than 50 is refused", status, 422)

    # -- POST /candidates/count - the onboarding filter screen (§7.4) --
    #
    # What the screen calls after every answer. The properties worth
    # checking are the ones that make the number trustworthy: it never
    # grows when a condition is added, it counts the HARD rules only, and it
    # ignores whatever the user has already saved.
    print("\n§8.8  POST /candidates/count")
    status, body = call("POST", "/candidates/count", {"conditions": []},
                        key=key)
    equals("count returns 200", status, 200)
    body = body or {}
    total = body.get("nFoodsTotal")
    check(
        "with nothing declared, nothing is removed",
        total == body.get("nFoods") and total > 0,
        f"{total} -> {body.get('nFoods')}",
    )
    check(
        "the roles add up to the total",
        sum(body.get("byRole", {}).values()) == body.get("nFoods"),
        f"{sum(body.get('byRole', {}).values())} against {body.get('nFoods')}",
    )
    equals("no required role is empty", body.get("emptyRequiredRoles"), [])
    equals("and a full deck can be drawn", body.get("enoughForDeck"), True)

    # Every condition in the catalogue, one at a time. Two invariants hold
    # for all of them, and the second is the one that matters: a soft rule
    # must NOT narrow this count, because the plan can still contain the
    # food it penalises.
    cn = connect(None)
    try:
        with cn.cursor() as cur:
            cur.execute(
                "SELECT c.id, c.name_vi, "
                "       SUM(cr.is_hard = 1 AND cr.rule_type IN "
                "           ('exclude_tag','require_tag')) AS hard_tag_rules "
                "FROM conditions c "
                "LEFT JOIN condition_rules cr "
                "       ON cr.condition_id = c.id "
                "GROUP BY c.id, c.name_vi ORDER BY c.id"
            )
            rows = cur.fetchall()
    finally:
        cn.close()

    narrowed = 0
    for row in rows:
        cid, name = int(row["id"]), row["name_vi"]
        hard_tag_rules = row["hard_tag_rules"]
        status, one = call(
            "POST", "/candidates/count",
            {"conditions": [{"conditionId": cid,
                             "severity": "severe"}]},
            key=key,
        )
        if status != 200:
            check(f"counting for condition {cid} returns 200", False,
                  f"got {status}")
            continue
        left = (one or {}).get("nFoods", -1)
        check(
            f"declaring {name} never ADDS foods",
            left <= total,
            f"{total} -> {left}",
        )
        if int(hard_tag_rules or 0) == 0:
            check(
                f"{name} has no hard tag rule, so it removes nothing — a "
                "soft limit lowers a score, it does not ban a dish",
                left == total,
                f"{total} -> {left}",
            )
        else:
            narrowed += 1
            check(
                f"{name} has a hard tag rule and the response says whether "
                "it removed anything",
                isinstance((one or {}).get("warnings"), list),
            )
    check(
        "at least one condition really does narrow the catalogue, or this "
        "whole section would be vacuous",
        narrowed > 0,
        f"{narrowed} conditions have hard tag rules",
    )

    print("\n§8.8  candidates/count - the error cases")
    status, body = call("POST", "/candidates/count", {"conditions": []})
    equals("a missing key gives 401", status, 401)
    status, body = call(
        "POST", "/candidates/count",
        {"conditions": [{"conditionId": 1, "severity": "enormous"}]},
        key=key,
    )
    equals("an unknown severity gives 400", status, 400)
    status, body = call(
        "POST", "/candidates/count",
        {"conditions": [{"conditionId": 999999, "severity": "mild"}]},
        key=key,
    )
    equals("a condition that does not exist gives 404", status, 404)
    equals("the error code is CONDITION_NOT_FOUND", error_code(body),
           "CONDITION_NOT_FOUND")
    status, body = call(
        "POST", "/candidates/count",
        {"userId": "00000000-0000-4000-8000-000000000000",
         "conditions": []},
        key=key,
    )
    equals("a userId that does not exist gives 404", status, 404)

    # -- POST /foods/safety - which foods F1 excludes, and why (\u00a77.5) --
    #
    # The browse list and the detail screen both rest on this. What is
    # checked is that the two halves agree: a food is safe or it has
    # reasons, never both and never neither, and the reasons say enough for
    # a sentence to be written from them.
    print("\n\u00a78.8  POST /foods/safety")
    status, body = call("POST", "/foods/safety", {"userId": uid}, key=key)
    equals("safety returns 200", status, 200)
    body = body or {}
    safe = body.get("safeFoodIds") or []
    unsafe = body.get("unsafe") or []
    equals(
        "safe + unsafe is the whole visible catalogue",
        len(safe) + len(unsafe),
        body.get("nFoodsBeforeF1"),
    )
    equals("and the safe count agrees with nFoodsAfterF1",
           len(safe), body.get("nFoodsAfterF1"))
    check(
        "no food is both safe and unsafe",
        not (set(safe) & {u["foodId"] for u in unsafe}),
    )
    check(
        "every unsafe food carries at least one reason - a dish excluded "
        "with no rule to point at could not be explained to the user",
        all(u["reasons"] for u in unsafe),
        f"{sum(1 for u in unsafe if not u['reasons'])} without a reason",
    )
    reasons = [r for u in unsafe for r in u["reasons"]]
    check(
        "every reason names the rule, and every medical one names its "
        "condition - a block has none to name",
        all(r["ruleType"] for r in reasons)
        and all(r["condition"] for r in reasons if not r["userChoice"]),
    )
    check(
        "every rule type is one the schema declares, or the user's own block",
        all(r["ruleType"] in ("exclude_tag", "require_tag", "nutrient_limit",
                              "user_blocked")
            for r in reasons),
        f"got {sorted({r['ruleType'] for r in reasons})}",
    )
    check(
        "a tag rule names the tag, a nutrient rule names the nutrient - the "
        "sentence cannot be written without them",
        all(
            (r["tag"] if r["ruleType"].endswith("_tag") else r["nutrient"])
            for r in reasons
            if not r["userChoice"]
        ),
    )
    check(
        "`kind` and `userChoice` agree with each other",
        all(r["userChoice"] == (r["kind"] == "user_blocked") for r in reasons),
    )
    check(
        "a missing measurement is reported as missing, not as 0 - F1 "
        "excludes an unmeasured food because it cannot be shown to be safe",
        all(r["value"] is None for r in reasons if r["missingData"]),
    )
    check(
        "the answer is sorted, so two calls can be compared",
        safe == sorted(safe)
        and [u["foodId"] for u in unsafe] == sorted(
            u["foodId"] for u in unsafe),
    )
    check(
        "safety is answered inside the backend's 2-second budget",
        isinstance(body.get("elapsedMs"), int) and body["elapsedMs"] < 2000,
        f"got {body.get('elapsedMs')} ms",
    )

    # Asking about specific foods answers about those and no others.
    asked = (safe[:3] + [u["foodId"] for u in unsafe[:2]]
             + ["00000000-0000-4000-8000-000000000000"])
    status, narrow = call(
        "POST", "/foods/safety", {"userId": uid, "foodIds": asked}, key=key)
    equals("a narrowed request returns 200", status, 200)
    narrow = narrow or {}
    answered = set(narrow.get("safeFoodIds", [])) | {
        u["foodId"] for u in narrow.get("unsafe", [])
    } | set(narrow.get("unknownFoodIds", []))
    equals("every id asked about is accounted for", answered, set(asked))
    check(
        "an id that is not in the catalogue comes back as unknown, not as "
        "unsafe - a detail screen needs the difference",
        narrow.get("unknownFoodIds") == [
            "00000000-0000-4000-8000-000000000000"],
        f"got {narrow.get('unknownFoodIds')}",
    )

    # -- A dish the user blocked is unsafe, and NOT unknown --
    #
    # The one exclusion that comes from no rule. It is checked through the
    # endpoint rather than against the filter alone because the mistake it
    # guards against lives here: this endpoint also asks for "every food the
    # user can see", and if that call subtracted blocks too, a blocked dish
    # would be reported as `unknownFoodIds` - "no such food" about a dish the
    # same response holds a reason for.
    print("\n§8.7  foods/safety - a dish the user blocked")
    blocked_dish = safe[0]
    status, before_scores = call("POST", "/predict", {"userId": uid}, key=key)
    equals("scoring before the block returns 200", status, 200)
    n_before_f1 = (before_scores or {}).get("nFoodsAfterF1")
    cn = connect(None)
    try:
        with cn.cursor() as cur:
            cur.execute(
                "INSERT INTO user_food_marks (user_id, food_id, kind) "
                "VALUES (%s, %s, 'blocked')",
                (uid, blocked_dish),
            )
        cn.commit()

        status, blocked_body = call(
            "POST", "/foods/safety",
            {"userId": uid, "foodIds": [blocked_dish]}, key=key)
        equals("the request returns 200", status, 200)
        blocked_body = blocked_body or {}
        equals(
            "the dish is no longer safe",
            blocked_body.get("safeFoodIds"), [])
        equals(
            "and it is NOT unknown - it is a dish the user can unblock",
            blocked_body.get("unknownFoodIds"), [])
        blocked_unsafe = blocked_body.get("unsafe") or []
        equals("it comes back with reasons", len(blocked_unsafe), 1)
        mine = [r for r in (blocked_unsafe[0]["reasons"] if blocked_unsafe
                            else []) if r["userChoice"]]
        equals("exactly one of them is the user's own", len(mine), 1)
        if mine:
            equals("its kind is user_blocked", mine[0]["kind"], "user_blocked")
            equals("its ruleType matches", mine[0]["ruleType"], "user_blocked")
            equals(
                "no condition is attributed to it - that would blame the "
                "user's choice on a medical rule",
                (mine[0]["condition"], mine[0]["severityMin"]), ("", ""))
            check(
                "and it cannot be quoted as a sourced recommendation",
                mine[0]["citable"] is False,
            )
        status, scored = call("POST", "/predict", {"userId": uid}, key=key)
        equals("scoring still returns 200", status, 200)
        scored = scored or {}
        check(
            "the blocked dish is not scored either - F1 runs before scoring, "
            "so no score can bring it back",
            blocked_dish not in {
                s["foodId"] for s in (scored.get("scores") or [])
            },
            f"{len(scored.get('scores') or [])} foods scored",
        )
        equals(
            "and F1 now leaves one food fewer than it did",
            scored.get("nFoodsAfterF1"),
            None if n_before_f1 is None else n_before_f1 - 1)
    finally:
        with cn.cursor() as cur:
            cur.execute(
                "DELETE FROM user_food_marks "
                "WHERE user_id = %s AND food_id = %s",
                (uid, blocked_dish),
            )
        cn.commit()
        cn.close()

    status, restored = call(
        "POST", "/foods/safety",
        {"userId": uid, "foodIds": [blocked_dish]}, key=key)
    equals(
        "unblocking makes it safe again, and leaves the database as it was",
        (restored or {}).get("safeFoodIds"), [blocked_dish])

    print("\n\u00a78.8  foods/safety - the error cases")
    status, body = call("POST", "/foods/safety", {"userId": uid})
    equals("a missing key gives 401", status, 401)
    status, body = call(
        "POST", "/foods/safety",
        {"userId": "00000000-0000-4000-8000-000000000000"}, key=key)
    equals("a userId that does not exist gives 404", status, 404)
    equals("the error code is USER_NOT_FOUND", error_code(body),
           "USER_NOT_FOUND")

    print("\n§8.2  POST /profiles/{userId}/rebuild")
    status, body = call("POST", f"/profiles/{uid}/rebuild", {}, key=key)
    equals("rebuild returns 200", status, 200)
    equals("the userId comes back correct", (body or {}).get("userId"), uid)
    equals(
        "nSignals matches the value the importer computed",
        (body or {}).get("nSignals"),
        int(profile["n_signals"]),
    )
    check(
        "sumAbsWeight matches the stored value",
        abs(float(body["sumAbsWeight"])
            - float(profile["sum_abs_weight"])) < 1e-6,
        f"got {body['sumAbsWeight']}, stored "
        f"{float(profile['sum_abs_weight'])}",
    )
    equals("stage matches", (body or {}).get("stage"), profile["stage"])
    check(
        "updatedAt carries the +07:00 offset, not UTC",
        "+07:00" in str((body or {}).get("updatedAt")),
        f"got {(body or {}).get('updatedAt')!r}",
    )
    status, body = call(
        "POST", "/profiles/00000000-0000-4000-8000-000000000000/rebuild", {},
        key=key
    )
    equals("a userId that does not exist gives 404", status, 404)
    status, _ = call("POST", f"/profiles/{uid}/rebuild", {})
    equals("rebuild requires the key", status, 401)

    # -- POST /daily-limits - the day's per-condition thresholds --
    #
    # The third reader of `condition_rules`' per-day rules, after Step 4's
    # phase 5 and the plan's `nutrientViolations`. It exists so the backend
    # does not become a fourth: `severity_min`, the hard/soft split and the
    # missing-measurement rule are implemented here, and a copy in C# would
    # be the one nothing compares.
    print("§8.9  POST /daily-limits")
    status, body = call("POST", "/daily-limits", {"userId": uid}, key=key)
    equals("daily limits return 200", status, 200)
    body = body or {}
    limits = body.get("limits") or []
    equals("the answer is about the user asked for", body.get("userId"), uid)
    check("and names the day it measured", bool(body.get("date")),
          f"{body.get('date')}")

    # How many thresholds this user's declarations actually reach, worked out
    # in SQL so the count is not taken from the same code being checked.
    REACHED = (
        "SELECT COUNT(*) n FROM condition_rules cr "
        "JOIN user_conditions uc ON uc.condition_id = cr.condition_id "
        "WHERE uc.user_id = %s AND cr.rule_type = 'nutrient_limit' "
        "  AND cr.scope = 'per_day' "
        "  AND FIELD(uc.severity, 'mild', 'moderate', 'severe') >= "
        "      FIELD(cr.severity_min, 'mild', 'moderate', 'severe')"
    )
    cn = connect(None)
    try:
        with cn.cursor() as cur:
            cur.execute(REACHED, (uid,))
            expected = int(cur.fetchone()["n"])
            # And somebody who DOES have thresholds, for the checks below.
            # Without this they would be skipped in silence whenever the
            # user with the most signals happens to have no condition that
            # sets one — which is most users.
            cur.execute(
                "SELECT uc.user_id, COUNT(*) n FROM condition_rules cr "
                "JOIN user_conditions uc ON uc.condition_id = cr.condition_id "
                "WHERE cr.rule_type = 'nutrient_limit' "
                "  AND cr.scope = 'per_day' "
                "  AND FIELD(uc.severity, 'mild', 'moderate', 'severe') >= "
                "      FIELD(cr.severity_min, 'mild', 'moderate', 'severe') "
                "GROUP BY uc.user_id ORDER BY n DESC, uc.user_id LIMIT 1"
            )
            row = cur.fetchone()
            limited_uid = row["user_id"] if row else None
            limited_n = int(row["n"]) if row else 0
    finally:
        cn.close()

    # The bug this check exists for: `daily_limits.status` treats an empty
    # `conditions` as "this person has no threshold" rather than looking them
    # up, unlike `allowed_foods`. Calling it without them answers 200 with an
    # empty list for a user with gout, and nothing says so.
    equals(
        "every per-day threshold this user's declarations reach is reported",
        len(limits), expected)

    check(
        "the database has a user with per-day thresholds to check against",
        limited_uid is not None,
        "nobody's declarations reach a per_day rule, so the checks below "
        "would prove nothing",
    )
    if limited_uid is not None:
        status, detail = call(
            "POST", "/daily-limits", {"userId": limited_uid}, key=key)
        equals("that user's limits return 200", status, 200)
        limits = (detail or {}).get("limits") or []
        equals("and every threshold their declarations reach is there",
               len(limits), limited_n)

    if limits:
        check("each one names its condition, in Vietnamese",
              all(l.get("condition") for l in limits))
        check("and a nutrient column the schema has",
              all(l.get("nutrient") for l in limits))
        check("with a comparator, because both directions exist - sodium "
              "<= 2000 mg/day is a ceiling and fibre >= 25 g/day a floor",
              all(l.get("comparator") in ("lte", "gte") for l in limits),
              f"{sorted({l.get('comparator') for l in limits})}")
        check("a threshold above zero",
              all(float(l["threshold"]) > 0 for l in limits))
        check("the hard/soft split is reported rather than merged - one is a "
              "limit, the other advice",
              all(isinstance(l.get("isHard"), bool) for l in limits))
        check("a soft threshold carries its penalty and a hard one does not",
              all((l["penalty"] is None) == l["isHard"] for l in limits),
              f"{[(l['nutrient'], l['isHard'], l['penalty']) for l in limits]}")
        check("and an evidence level, so a sourced bar is not quoted like an "
              "unverified one",
              all(l.get("evidenceLevel") in (
                  "definitional", "published", "derived", "unsupported")
                  for l in limits),
              f"{sorted({l.get('evidenceLevel') for l in limits})}")
        check("the missing-measurement counts travel, which is what makes "
              "the eaten figure a lower bound rather than a fact",
              all(isinstance(l.get("missingEaten"), int)
                  and isinstance(l.get("missingPlanned"), int)
                  for l in limits))

    for group in ("eaten", "planned"):
        totals = body.get(group) or {}
        check(f"`{group}` reports every nutrient, not only the limited ones",
              len(totals.get("missing") or {}) == 14,
              f"{len(totals.get('missing') or {})} nutrients")
        check(f"and how many of its servings were counted",
              isinstance(totals.get("nServings"), int))

    status, body = call(
        "POST", "/daily-limits",
        {"userId": "00000000-0000-4000-8000-000000000000"}, key=key)
    equals("a userId that does not exist gives 404", status, 404)
    equals("the error code is USER_NOT_FOUND", error_code(body),
           "USER_NOT_FOUND")
    status, body = call(
        "POST", "/daily-limits", {"userId": uid, "date": "25-11-2026"},
        key=key)
    equals("a date this service cannot read is refused rather than read as "
           "today", status, 400)
    status, _ = call("POST", "/daily-limits", {"userId": uid})
    equals("daily limits require the key", status, 401)


    # -- POST /dataset/build --
    print("\n\u00a78.3  POST /dataset/build")
    status, _ = call("POST", "/dataset/build", {})
    equals("building a dataset requires the key", status, 401)

    status, body = call(
        "POST", "/dataset/build", {"version": "v1"}, key=key)
    equals(
        "a dataset_version that already has rows is refused, because "
        "ml_models.n_train and ml_evaluations point at it",
        status, 409)
    equals("the error code is DATASET_EXISTS", error_code(body),
           "DATASET_EXISTS")

    status, _ = call(
        "POST", "/dataset/build", {"version": "x" * 21}, key=key)
    equals(
        "a version wider than the column's 20 characters is refused here "
        "rather than truncated by MySQL",
        status, 422)

    status, _ = call(
        "POST", "/dataset/build", {"negativeRatio": -1}, key=key)
    equals("a negative ratio below zero is refused", status, 422)

    status, _ = call(
        "POST", "/dataset/build", {"negativePool": "nowhere"}, key=key)
    equals("an unknown negative pool is refused", status, 422)


    # -- POST /train --
    print("\n§8.4  POST /train")
    status, body = call(
        "POST",
        "/train",
        {"datasetVersion": "does-not-exist-abc",
         "algorithm": "random_forest"},
        key=key,
    )
    equals("a datasetVersion with no samples gives 404", status, 404)
    equals("the error code is DATASET_NOT_FOUND", error_code(body),
           "DATASET_NOT_FOUND")
    status, body = call(
        "POST", "/train",
        {"datasetVersion": "v1", "algorithm": "no-such-algorithm"}, key=key
    )
    equals("an unknown algorithm gives 422", status, 422)
    status, _ = call("POST", "/train", {"datasetVersion": "v1"})
    equals("train requires the key", status, 401)

    if dataset:
        print(
            f"\n§8.4  a real training run on dataset_version = "
            f"{dataset['v']!r} ({dataset['n']} samples)"
        )
        before_train = _models()
        serving_before = _serving_version()

        # §8.4's lock, tested the way `TrainingRegistry`'s own docstring
        # states the race: **two simultaneous** `POST /train` requests, where
        # without the lock both would read the flag as free and both would
        # write `ml_models`.
        #
        # This used to send the second request only after the first had
        # returned, and assert `409`. That assertion holds only while the
        # first run is still going, and `logistic_regression` over this
        # dataset finishes in well under a second — so the lock was already
        # free and `202` was the honest answer. The check failed for a reason
        # that had nothing to do with the lock, and worse, the accepted
        # second run trained a model nothing cleaned up: one junk
        # `ml_models` row and one orphan `.joblib` per run of this file.
        #
        # Firing both at once removes the dependency on how fast an algorithm
        # trains. Both carry the SAME payload on purpose: whichever one wins
        # the lock, the model that gets written is the one the checks below
        # expect, and the loser writes nothing.
        payload = {
            "datasetVersion": dataset["v"],
            "algorithm": "logistic_regression",
            "activate": False,
        }
        answers: list[tuple[int, dict | None]] = []
        answers_lock = threading.Lock()

        def fire_train() -> None:
            got = call("POST", "/train", payload, key=key)
            with answers_lock:
                answers.append(got)

        racers = [threading.Thread(target=fire_train) for _ in range(2)]
        for racer in racers:
            racer.start()
        for racer in racers:
            racer.join()

        equals(
            "two simultaneous runs: exactly one accepted, exactly one refused",
            sorted(status for status, _ in answers),
            [202, 409],
        )
        accepted = next((b for s, b in answers if s == 202), None) or {}
        refused = next((b for s, b in answers if s == 409), None)
        check("the accepted one carries a jobId", bool(accepted.get("jobId")),
              f"got {accepted!r}")
        equals(
            "and reports `queued` rather than a finished run, because 202 "
            "means accepted, not done",
            accepted.get("status"), "queued")
        check(
            "startedAt carries the +07:00 offset",
            "+07:00" in str(accepted.get("startedAt")),
            f"got {accepted.get('startedAt')!r}",
        )
        equals("the refused one says TRAINING_IN_PROGRESS",
               error_code(refused), "TRAINING_IN_PROGRESS")

        # Wait for the training run to finish, then CLEAN UP the model it
        # produced.
        #
        # This has to be checked, because `202 Accepted` only says "received",
        # not "done". A `/train` that accepts the request and then dies
        # quietly in its background thread passes every check above.
        #
        # And it has to be cleaned up, because unlike `smoke_backend.py` —
        # which creates one account and deletes it — a run here adds an
        # `ml_models` row and a `.joblib` file. Ten runs of the checker leave
        # ten junk models, and `load_active_model` refuses to serve when more
        # than one row has `is_active = 1`.
        print("\n§8.4  the training run must really run, then be cleaned up")
        created = _wait_for_new_model(before_train, seconds=90)
        check(
            "a new model appeared in ml_models — the 202 was not an empty "
            "promise",
            created is not None,
            "no new row after 90 seconds",
        )
        if created is not None:
            equals("the algorithm is the one that was requested",
                   created["algorithm"], "logistic_regression")
            equals("activate=false so it must NOT be switched on",
                   int(created["is_active"]), 0)
            check(
                "the model being served did not change",
                _serving_version() == serving_before,
                f"before {serving_before!r}, after {_serving_version()!r}",
            )
            check("the model the checker created was cleaned up",
                  _delete_model(created))
    else:
        print("\n§8.4  skipping the real training run — no ml_training_samples")

    # -- §7.11.8's dry run -------------------------------------------------
    print("\n§8.11  POST /condition-rules/preview")
    rules_before = _count("SELECT COUNT(*) FROM condition_rules")

    status, body = call("POST", "/condition-rules/preview",
                        {"conditionId": 1, "ruleType": "exclude_tag",
                         "tagId": 1, "evidenceLevel": "definitional"})
    equals("a missing key gives 401", status, 401)

    status, body = call(
        "POST", "/condition-rules/preview",
        {"conditionId": 999999, "ruleType": "exclude_tag", "tagId": 1,
         "evidenceLevel": "definitional"},
        key=key)
    equals("an unknown condition gives 404", status, 404)
    equals("the code is CONDITION_NOT_FOUND", error_code(body),
           "CONDITION_NOT_FOUND")

    # The schema's CHECKs are the only statement of a rule's shape, so the
    # preview finds out from them rather than from a second copy in Python.
    status, body = call(
        "POST", "/condition-rules/preview",
        {"conditionId": 2, "ruleType": "nutrient_limit", "tagId": 1,
         "nutrient": "sodium_mg", "comparator": "lte", "threshold": 600,
         "evidenceLevel": "derived"},
        key=key)
    equals("a nutrient_limit carrying a tagId gives 400", status, 400)
    equals("VALIDATION_FAILED", error_code(body), "VALIDATION_FAILED")

    status, body = call(
        "POST", "/condition-rules/preview",
        {"conditionId": 2, "ruleType": "exclude_tag", "tagId": 1,
         "evidenceLevel": "published"},
        key=key)
    equals("a tag rule that is not `definitional` gives 400", status, 400)

    # A workable threshold: it leaves dishes in every required role.
    status, body = call(
        "POST", "/condition-rules/preview",
        {"conditionId": 2, "ruleType": "nutrient_limit",
         "nutrient": "sodium_mg", "comparator": "lte", "threshold": 2000,
         "scope": "per_serving", "severityMin": "severe", "isHard": True,
         "evidenceLevel": "derived"},
        key=key)
    equals("200 for a workable rule", status, 200)
    body = body or {}
    check("it reports the dishes left per role", bool(body.get("byRole")),
          f"{body}")
    equals("no required role is emptied", body.get("emptyRequiredRoles"), [])
    check("nFoods is at most the catalogue",
          0 < body.get("nFoods", -1) <= body.get("nFoodsTotal", 0),
          f"{body.get('nFoods')}/{body.get('nFoodsTotal')}")
    check("affectedUsers is a count",
          isinstance(body.get("affectedUsers"), int),
          f"{body.get('affectedUsers')}")

    # A 1 mg sodium limit is the case the endpoint exists for. It must name
    # the roles it empties, because the total alone hides them: a few
    # hundred dishes left with none of them `main` still assembles nothing.
    status, body = call(
        "POST", "/condition-rules/preview",
        {"conditionId": 2, "ruleType": "nutrient_limit",
         "nutrient": "sodium_mg", "comparator": "lte", "threshold": 1,
         "scope": "per_serving", "severityMin": "severe", "isHard": True,
         "evidenceLevel": "derived"},
        key=key)
    equals("200 — an unworkable rule is still a valid question", status, 200)
    body = body or {}
    check("and it names the roles it empties",
          "main" in (body.get("emptyRequiredRoles") or []),
          f"{body.get('emptyRequiredRoles')}")

    # The whole design rests on this: the rule is applied inside a
    # transaction that always rolls back. A leak would be a live medical
    # rule nobody asked for, narrowing the catalogue for real users.
    equals("six previews left the rule table exactly as it was",
           _count("SELECT COUNT(*) FROM condition_rules"), rules_before)

    # -- Conclusion --
    print("\n" + "=" * 68)
    if _failures:
        print(f"{len(_failures)}/{_checks} checks FAILED:")
        for x in _failures:
            print("  -", x)
        return 1
    print(f"{_checks}/{_checks} checks passed — the 11 internal endpoints "
          f"behave per the specification.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
