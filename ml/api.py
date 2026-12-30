# -*- coding: utf-8 -*-
"""ML Service — the internal endpoints of `API_SPECIFICATION.md` §8.

Before this file, `ml/steps/serve.py` was a **Python library**: runnable from the
command line, but with no way for a C# backend to reach it. That was one of
the two missing seams between the system's three layers, and it blocked
backend waves 4, 5 and 6 — taste survey, meal plan, recommendations — rather
than any shortage of public endpoints.

    POST /predict                     Step 3 — score the catalogue
    POST /plan                        Step 4 — assemble one day's plan
    POST /survey-deck                 the taste-survey deck of §7.4.1
    POST /candidates/count            how many foods a condition set leaves
    POST /condition-rules/preview     what an UNSAVED rule would leave
    POST /foods/safety                which foods F1 excludes for a user, and why
    POST /profiles/{userId}/rebuild   rebuild the preference vector
    POST /train                       retrain, asynchronously
    GET  /health                      which model is serving

Run:   python tools/run/run_ml_service.py        -> http://localhost:8000
Check: python tools/smoke/smoke_ml_api.py

## Shared-secret authentication, and why there is no default

Every endpoint requires an `X-Internal-Key` header matching the
`ML_INTERNAL_KEY` environment variable. Missing or wrong gives `401`.

**There is deliberately no default key in the source** — the same reasoning
as the backend's `JWT_SIGNING_KEY`: this is a public repository, and a key
committed to a file lets anyone who can read the repo call this service. And
this service reads the database directly, including the `users` table.

The server **stops at startup** if the key is missing, rather than running
wide open. Running wide open looks completely normal until somebody tries.

## One connection per request

The endpoints are plain `def`, not `async`, so FastAPI runs them in a thread
pool. A PyMySQL connection is **not thread-safe**, so each request opens and
closes its own. A single global connection produces "Packet sequence number
wrong" under load — a failure that only appears with concurrent requests,
which is to say never during manual testing.

## Degradation happens INSIDE this service, not in the backend

`serve.recommend` falls back by itself: with no active model it drops to
Stage 1 and still returns content-based scores, as a `200` carrying `stage`
and `warnings`. So this service answers `503` only when **nothing can be
scored at all**, and a missing model alone is not that case.

The distinction matters: answering `503` whenever a model is missing would
make the caller drop Stage 1 as well — dropping the personalisation that
**does** work. Measured on the simulated set, that is the difference between
0.862 and 0.694 nDCG@5.

What the backend does when it cannot reach this service at all is a separate
decision, and it is **not** soft degradation: the backend shows the user an
error and asks them to try again, rather than quietly serving a plan built
from the rules alone. Specification §8.1 describes the older, softer
behaviour; `backend/Api.Application/Ml/MlResult.cs` is where the current rule lives, and
`db/schema.sql` still accepts `generation_source = 'rule_based'` for it.

The one case the backend must NOT treat as "the ML service is down" is
`422 NO_SCOREABLE_CANDIDATE`. That answer means the F1 safety layer removed
every food — retrying cannot help, and scoring the foods anyway is the
safety layer failing open.
"""

from __future__ import annotations

import hmac
import os
import contextlib
import sys
import threading
import time
import uuid
from datetime import date as dt_date
from pathlib import Path
from typing import Any, Literal

import pymysql.err
from fastapi import Depends, FastAPI, Header, HTTPException, Request
from fastapi.responses import JSONResponse
from pydantic import BaseModel, Field

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT))

from ml.core.db import connect  # noqa: E402
from ml.steps.f1_filter import (  # noqa: E402
    conditions_for_user,
    SEVERITY_ORDER,
    Condition,
    allowed_foods,
    exclusion_reasons,
)
from ml.steps.daily_limits import (  # noqa: E402
    NutrientTotals,
    status as limit_status,
)
from ml.core.features import FEATURE_VERSION, FeatureSpace, load_foods  # noqa: E402
from ml.steps.plan import PlanInputError, build_daily_plan  # noqa: E402
from ml.core.rocchio import alpha, stage as stage_for  # noqa: E402
from ml.steps.serve import (  # noqa: E402
    load_active_model,
    rebuild_profile,
    recommend,
    warm_model,
)
from ml.steps.survey import (  # noqa: E402
    DECK_DEFAULT,
    DECK_MAX,
    DECK_MIN,
    build_deck,
    candidate_counts,
)
from ml.core.time_vn import now_vn  # noqa: E402

KEY_ENV = "ML_INTERNAL_KEY"

#: The algorithms accepted by `POST /train`, exactly the three `ml/training/train.py`
#: implements.
ALGORITHMS = ("logistic_regression", "random_forest", "gradient_boosting")


# ── Authentication ────────────────────────────────────────────────────


def require_key() -> str:
    key = os.environ.get(KEY_ENV, "").strip()
    if not key:
        raise SystemExit(
            f"{KEY_ENV} is missing. This service reads the database directly, "
            f"so it does not run wide open.\nSet {KEY_ENV} in .env and start "
            "it with python tools/run/run_ml_service.py"
        )
    return key


def check_key(x_internal_key: str | None = Header(default=None)) -> None:
    """The shared dependency for every endpoint. Returns `401` in the §2.5
    error envelope."""
    expected = os.environ.get(KEY_ENV, "")
    # Constant-time comparison: `!=` leaks the length of the matching prefix
    # through response time.
    if not x_internal_key or not hmac.compare_digest(x_internal_key, expected):
        raise HTTPException(
            status_code=401,
            detail={
                "code": "UNAUTHORIZED",
                "message": "Missing or incorrect X-Internal-Key header.",
            },
        )


# ── Request and response schemas ──────────────────────────────────────


class UserFeatures(BaseModel):
    """The `userFeatures` block from §8.1.

    **Accepted but not used for scoring, deliberately.** This service reads
    the health profile straight from `health_profiles` — the same database
    the backend writes — so the data in the request body is a copy of
    something already available. Scoring from the copy means that when the
    two drift apart, the scores and the profile shown to the user no longer
    describe the same person, and nothing reports it.

    Kept in the schema to match the specification and to spare the backend a
    change, but `/predict` **cross-checks** it against the database and
    returns any mismatch in `warnings` instead of ignoring it silently.
    """

    age: int | None = None
    gender: str | None = None
    bmi: float | None = None
    activityLevel: str | None = None
    goal: str | None = None
    remainingCaloriesKcal: float | None = None


class PredictRequest(BaseModel):
    """The `/predict` body.

    ## Why `candidateFoodIds` is optional

    It used to be required, and the backend was expected to assemble a
    candidate set and ask for scores on it. That put the catalogue behind two
    gatekeepers: the backend decided which foods were even considered, and
    this service decided which of those were safe. Two layers choosing foods
    means two places to disagree about the catalogue, and the disagreement is
    invisible — a food the backend forgot to send is indistinguishable from a
    food the F1 filter removed.

    So the default is now **the whole catalogue**: omit `candidateFoodIds`
    and this service reads every active food itself, applies F1, and scores
    what remains. The backend keeps exactly one say in the candidate set,
    `excludeFoodIds`, which is information this service does not have.
    """

    userId: str = Field(min_length=1)

    #: Omit it — or send `null` — to score the entire active catalogue, which
    #: is what the backend does. A list restricts scoring to those foods, for
    #: debugging and for the command line; an **empty** list is rejected,
    #: because "score nothing" is never a question worth asking and is far
    #: more likely to be a bug upstream.
    candidateFoodIds: list[str] | None = Field(default=None, min_length=1)

    #: The foods already used today, so a plan does not repeat a dish. This
    #: is the one part of the candidate set the backend knows and this
    #: service does not.
    excludeFoodIds: list[str] = Field(default_factory=list)

    contextMealType: Literal["breakfast", "lunch", "dinner", "snack"] | None = None
    userFeatures: UserFeatures | None = None


class FoodScore(BaseModel):
    foodId: str
    score: float
    scoreContent: float
    scoreMl: float | None
    scoreRule: float


class PredictResponse(BaseModel):
    modelVersion: str | None
    featureVersion: str
    stage: str
    alpha: float
    generationSource: str
    scores: list[FoodScore]

    #: Candidates that were asked for and came back unscored. Empty when no
    #: `candidateFoodIds` was sent, because then nothing specific was asked
    #: for — use the two counts below instead.
    skippedFoodIds: list[str]

    #: How many active foods existed before F1, and how many survived it.
    #:
    #: Sent because the backend can no longer work this out for itself: it
    #: does not assemble the candidate set any more. The pair is what a
    #: `422 RULE_TOO_RESTRICTIVE` answer to the user is built from — "2
    #: foods left of the whole catalogue" is an explanation, while "no
    #: feasible plan" is not. It
    #: is NOT the per-role breakdown of §7.6 (`foodsRemaining`); Step 4 knows
    #: the roles, this service does not.
    nFoodsBeforeF1: int
    nFoodsAfterF1: int

    warnings: list[str]
    elapsedMs: int


class RebuildResponse(BaseModel):
    userId: str
    featureVersion: str
    nSignals: int
    sumAbsWeight: float
    stage: str
    alpha: float
    updatedAt: str


class TrainRequest(BaseModel):
    datasetVersion: str = Field(min_length=1)
    algorithm: Literal[
        "logistic_regression", "random_forest", "gradient_boosting"
    ] = "gradient_boosting"
    activate: bool = False


class TrainResponse(BaseModel):
    jobId: str
    status: str
    startedAt: str


class HealthModel(BaseModel):
    version: str
    algorithm: str
    trainedAt: str | None


class HealthResponse(BaseModel):
    status: str
    activeModel: HealthModel | None
    featureVersion: str
    reason: str | None = None


# ── Step 4 — POST /plan ───────────────────────────────────────────────


class PlanRequest(BaseModel):
    """What the backend has to supply for one day's plan.

    Deliberately short. Everything else — the catalogue, the F1 filter, the
    preference vector, the per-day thresholds, the energy target — this
    service reads for itself, for the same reason `/predict` no longer takes
    a candidate set: two layers deciding the same thing is two places to
    disagree, and the disagreement is invisible.
    """

    userId: str = Field(min_length=1)

    #: The day the plan is for. Omitted means today in Asia/Ho_Chi_Minh —
    #: `meal_plans.plan_date` is a DATE, and the one clock of this system is
    #: Vietnamese local time.
    planDate: str | None = None

    #: Foods not to use: what the user has already eaten today, so the plan
    #: does not repeat a dish.
    #:
    #: **Hard.** Honoured whatever it costs, down to leaving a serving out.
    excludeFoodIds: list[str] = Field(default_factory=list)

    #: Dishes the last few days already offered, **most recently served
    #: first** — the variety rule of `docs/PLAN_VARIETY.md`.
    #:
    #: **Soft**, and that is why it is a field of its own rather than more
    #: entries in `excludeFoodIds`. Where honouring it would leave a dish
    #: role with too few choices, the dishes served longest ago — the tail
    #: of this list — are put back until the role has enough again. So the
    #: rotation closes instead of the meal losing a serving.
    #:
    #: Omitted means no variety rule, which is how this service behaved
    #: before the field existed.
    recentFoodIds: list[str] = Field(default_factory=list)

    #: The 70-30 mechanism's target share. `chk_expl_ratio` caps it at 0.5
    #: in the database and `MenuBuilder` caps it again, because more than
    #: half the plan being a trial dish is not a personalised recommendation.
    explorationRatio: float = Field(default=0.3, ge=0.0, le=0.5)

    #: Fixes the exploration draw, so a checker can compare two runs. A real
    #: request leaves it out and gets a fresh plan.
    seed: int | None = None

    #: Which meals to assemble. Omitted, or all four, builds the whole day.
    #:
    #: A subset rebuilds those meals **inside the plan already stored for
    #: that date** and keeps the rest, which is what §7.6's "sinh lại một
    #: bữa" needs. The day stays the unit of measurement: the kept servings
    #: count towards the day's energy and every `per_day` threshold, so
    #: `calorieDeviationPct` keeps meaning what the column means. Without a
    #: stored plan for that date there is no day to measure, and the answer
    #: is `MEAL_PLAN_REQUIRED`.
    mealTypes: list[str] | None = None


class PlanItemOut(BaseModel):
    foodId: str
    foodName: str
    dishRole: str
    mealType: str

    #: This serving's energy, **portion included** — so the items of a meal
    #: add up to its `actualKcal` and the day's items to
    #: `actualCaloriesKcal`. A float rather than an int because a portion of
    #: 1.5 makes the figure fractional, and nine servings each rounded to a
    #: whole kcal would no longer sum to the total they are checked against.
    kcal: float

    #: Servings on the plate — `meal_plan_items.portion_multiplier`.
    #: Always 1.0 for a serving this service picked: Step 4 chooses dishes,
    #: not portions. Another value belongs to a **kept** serving of a plan
    #: being partly rebuilt, because §7.6.5 lets a user ask for a different
    #: weight.
    portion: float

    predictedScore: float
    #: `null` is an EXPLOITATION serving, a number is an exploration one —
    #: exactly what `meal_plan_items.exploration_delta` means, which is why
    #: there is no `isExploration` flag beside it.
    explorationDelta: float | None
    position: int


class PlanMealOut(BaseModel):
    mealType: str
    targetKcal: float
    actualKcal: float
    deviationPct: float
    items: list[PlanItemOut]


class NutrientCheckOut(BaseModel):
    nutrient: str
    comparator: str
    threshold: float
    actual: float
    condition: str


class PlanResponse(BaseModel):
    userId: str
    planDate: str

    #: Step 1's numbers, echoed back. The backend writes them into the
    #: `meal_plans` row beside the result, so the plan records the target it
    #: was built against rather than one recomputed later.
    targetCaloriesKcal: float
    targetProteinG: float
    targetCarbsG: float
    targetFatG: float

    actualCaloriesKcal: float
    actualProteinG: float
    actualCarbsG: float
    actualFatG: float
    #: What `meal_plans.calorie_deviation_pct` will compute. Sent so the
    #: caller can check the proposal's 10 % commitment without waiting for
    #: the row to exist.
    calorieDeviationPct: float
    withinTolerance: bool

    totalPreferenceScore: float
    explorationRatio: float
    actualExplorationRatio: float

    stage: str
    alpha: float
    generationSource: str
    modelVersion: str | None
    featureVersion: str
    nFoodsBeforeF1: int
    nFoodsAfterF1: int

    meals: list[PlanMealOut]

    #: Day-level thresholds phase 5 could not satisfy. Empty is good; a
    #: non-empty list must reach the user rather than being hidden behind a
    #: plan that looks ordinary.
    nutrientViolations: list[NutrientCheckOut]
    #: Thresholds on a nutrient the catalogue cannot measure — today only
    #: `purine_mg`. Kept apart from the violations so an unchecked plan is
    #: never reported as satisfying them.
    unenforceableTargets: list[str]
    meetsNutrientTargets: bool

    warnings: list[str]
    elapsedMs: int


class SurveyDeckRequest(BaseModel):
    """What §7.4.1 needs: who is being asked, and how many foods."""

    userId: str = Field(min_length=1)

    #: The §7.4.1 range. The backend validates it too and answers `400
    #: VALIDATION_FAILED` before calling here, so a request that reaches this
    #: service with a bad size is a bug on that side, not a user mistake.
    size: int = Field(default=DECK_DEFAULT, ge=DECK_MIN, le=DECK_MAX)


class SurveyDeckResponse(BaseModel):
    """The deck, as ids only.

    No name, image or category label: the backend builds everything the user
    sees from its own tables. Two layers formatting the same food is two
    places for the Vietnamese label to drift, and this service never renders
    anything.
    """

    userId: str

    #: **In the order picked** — the order the app should swipe through. The
    #: first is the most typical food of the catalogue, the later ones
    #: progressively more distinctive; see `ml.survey.pick_deck`.
    foodIds: list[str]

    #: `len(foodIds)`, sent so the caller does not have to count, and
    #: `minRequired` from §7.4.1 — the number of *opinionated* swipes needed.
    #: Never larger than the deck: when F1 leaves fewer foods than 20 the
    #: deck is shorter, and a minimum nobody can reach would lock the user
    #: out of onboarding entirely.
    totalItems: int
    minRequired: int

    nFoodsBeforeF1: int
    nFoodsAfterF1: int
    #: Category coverage. A deck covering 3 of 12 categories still works, but
    #: the vector built from it is lopsided, and that belongs in the log.
    nCategories: int
    nCategoriesTotal: int

    featureVersion: str
    warnings: list[str]
    elapsedMs: int


class ConditionIn(BaseModel):
    """One condition the user has ticked on the filter screen.

    Hypothetical: nothing is saved, and `user_conditions` is not read. That
    is the point of the screen — it answers "what would be left if I declared
    this?" while the user is still deciding.
    """

    conditionId: int = Field(ge=1)

    #: `mild` · `moderate` · `severe`. A rule applies only from its
    #: `severity_min` upwards, so the same condition removes different foods
    #: at different severities.
    #:
    #: Defaults to `severe` — the cautious end, where every rule of the
    #: condition runs. A caller that leaves the field out is saying nothing
    #: about the person, and nothing is not a reason to switch a safety
    #: rule off.
    severity: str = Field(default="severe")


class CandidateCountRequest(BaseModel):
    #: Optional. It only widens the food SCOPE — the user's own private
    #: foods become visible. The conditions applied are the ones sent, never
    #: the ones on file.
    userId: str | None = None
    conditions: list[ConditionIn] = Field(default_factory=list)


class CandidateCountResponse(BaseModel):
    nFoodsTotal: int
    nFoods: int

    #: The remainder by `dish_role`. Reported, not enforced: filtering goes
    #: by the hard rules alone. It is here because the total is not the
    #: number that binds — 102 foods with 2 of them in the `side_protein`
    #: role still builds a lunch, with no alternative left to offer.
    byRole: dict[str, int]

    #: Required roles of `MEAL_STRUCTURE` with nothing left in them.
    #: Non-empty means no plan can be assembled at all.
    emptyRequiredRoles: list[str]

    #: Whether a full-size survey deck can still be drawn.
    enoughForDeck: bool
    deckSize: int

    warnings: list[str]
    elapsedMs: int


class RulePreviewRequest(BaseModel):
    """A rule as it WOULD be saved, for the §7.11.8 dry run.

    The field names and the allowed values are `condition_rules`' columns,
    deliberately: this is not a friendlier shape over the table, it is the
    row itself, so a rule the database would refuse is refused here too
    rather than translated into something it accepts.
    """

    conditionId: int = Field(ge=1)

    #: The rule being replaced, when this previews an edit. Omitted means a
    #: new rule, and the preview then measures it ALONGSIDE whatever that
    #: condition already has — which is correct for an addition and wrong
    #: for an edit, hence the field.
    ruleId: str | None = None

    ruleType: Literal["exclude_tag", "require_tag", "nutrient_limit"]
    tagId: int | None = None
    nutrient: str | None = None
    comparator: Literal["lte", "gte"] | None = None
    threshold: float | None = None
    scope: Literal["per_serving", "per_meal", "per_day"] = "per_serving"
    severityMin: Literal["mild", "moderate", "severe"] = "mild"
    isHard: bool = True
    penalty: float | None = None
    evidenceLevel: Literal[
        "definitional", "published", "derived", "unsupported"
    ]
    note: str | None = None


class RulePreviewResponse(BaseModel):
    """What the catalogue would look like under the previewed rule."""

    nFoodsTotal: int
    nFoods: int

    #: Per `dish_role`, which is the figure that binds. A total of 300 with
    #: 0 in `side_protein` cannot assemble lunch, and the total alone hides
    #: that completely.
    byRole: dict[str, int]

    #: Required roles left empty. Non-empty is what makes the backend answer
    #: `422 RULE_TOO_RESTRICTIVE` instead of saving.
    emptyRequiredRoles: list[str]

    #: How many accounts have declared this condition, so "too strict" can
    #: be read as "too strict for this many people".
    affectedUsers: int

    warnings: list[str]
    elapsedMs: int


class FoodSafetyRequest(BaseModel):
    """Which user, and which foods to judge."""

    userId: str = Field(min_length=1)

    #: Omitted means **every active food** this user can see. A list narrows
    #: it, for a detail screen asking about one dish.
    foodIds: list[str] | None = None


class ExclusionReasonOut(BaseModel):
    """One hard rule a food violates.

    The parts, not a sentence. The Vietnamese prose a user reads is composed
    by the backend from these fields — the same split as everywhere else: the
    ML service sends codes and numbers, the layer that talks to the user
    writes the words.
    """

    ruleType: str
    #: `conditions.name_vi` — Vietnamese, because it is data, and it is the
    #: one field here the user sees as it stands.
    condition: str
    severityMin: str

    #: Set for an `exclude_tag` rule: the tag that excluded the food.
    tag: str | None = None

    #: Set for a `nutrient_limit` rule.
    nutrient: str | None = None
    comparator: str | None = None
    threshold: float | None = None
    #: The food's own measurement. `None` means **no data**, not zero — and
    #: at a per-serving threshold, no data is itself the reason for
    #: exclusion, because the food cannot be shown to be safe.
    value: float | None = None

    #: `True` when the food was excluded for a MISSING measurement rather
    #: than for exceeding one. The two need different words on screen:
    #: "vượt ngưỡng" against "chưa có số liệu".
    missingData: bool

    #: How well-founded the threshold is, and whether it may be quoted as a
    #: sourced recommendation.
    evidenceLevel: str
    citable: bool
    note: str = ""

    #: `user_blocked` · `tag` · `serving_threshold` · `missing_data` — the
    #: class of reason, so the backend can group them without parsing the
    #: fields above.
    kind: str = "tag"

    #: `True` when the **user** excluded this dish, not a rule. The one
    #: exclusion a screen may offer to undo, which is why it travels as a flag
    #: of its own rather than being left for the backend to infer from
    #: `ruleType`. `condition` and `severityMin` are empty for it: there is no
    #: condition to name, and inventing one would blame the user's own
    #: decision on a medical rule.
    userChoice: bool = False


class FoodSafetyOut(BaseModel):
    foodId: str
    #: Every rule the food violates, not just the first. Fixing one does not
    #: make the dish acceptable, so the user has to see them all.
    reasons: list[ExclusionReasonOut]


class FoodSafetyResponse(BaseModel):
    userId: str

    #: Of the foods asked about, the ones this user may eat.
    safeFoodIds: list[str]
    #: The rest, each with every rule it breaks. `safeFoodIds` and `unsafe`
    #: together are the asked-about set, minus any id that is inactive or
    #: belongs to another user.
    unsafe: list[FoodSafetyOut]

    nFoodsBeforeF1: int
    nFoodsAfterF1: int

    #: Ids that were asked about and are not in either list: inactive,
    #: deleted, or another user's private food. Reported rather than silently
    #: dropped — a detail screen asking about one food needs to know the
    #: difference between "unsafe" and "not there".
    unknownFoodIds: list[str]

    elapsedMs: int


# ── The training job ──────────────────────────────────────────────────


class TrainingRegistry:
    """Long-job state. One at a time, per §8.3 and §8.4 (`409`).

    Guarded by a `threading.Lock` rather than a boolean flag: two
    simultaneous `POST /train` requests would both read the flag as `False`
    and both set it, and two training runs would then write `ml_models` at
    once — the kind of bug that only appears under load.

    ## Why building a dataset takes the SAME lock

    They look like separate jobs on separate tables, and they are not.
    `build_dataset --apply` begins by deleting every row of the version it
    is writing, and training reads exactly those rows. Run them at once and
    training sees a half-written dataset: it still finishes, still writes
    `ml_models.n_train`, and the number is simply wrong, with nothing
    anywhere to say so.

    One lock for both, therefore, and `kind` so the 409 can say which job
    the caller is waiting on rather than just "busy".
    """

    def __init__(self) -> None:
        self._lock = threading.Lock()
        self.running: dict[str, Any] | None = None

    def acquire(self, job_id: str, started_at: str,
                kind: str = "train") -> bool:
        if not self._lock.acquire(blocking=False):
            return False
        self.running = {"jobId": job_id, "startedAt": started_at, "kind": kind}
        return True

    def release(self) -> None:
        self.running = None
        try:
            self._lock.release()
        except RuntimeError:
            pass


training = TrainingRegistry()


def _run_training(job_id: str, request: TrainRequest) -> None:
    """Run `ml.train` on a background thread. Errors are logged, not fatal."""
    try:
        from ml.training import train as train_module

        args = [
            "--dataset",
            request.datasetVersion,
            "--algorithm",
            request.algorithm,
            "--apply",
        ]
        if request.activate:
            args += ["--activate", request.algorithm]
        code = train_module.main(args)
        print(f"[train {job_id}] finished, exit code {code}", flush=True)
    except Exception as e:  # pragma: no cover
        print(f"[train {job_id}] ERROR: {type(e).__name__}: {e}", flush=True)
    finally:
        training.release()


# ── The application ───────────────────────────────────────────────────

@contextlib.asynccontextmanager
async def lifespan(_app: FastAPI):
    """Load the model before the first caller asks for it.

    scikit-learn is not imported anywhere on the serving path. It enters
    the process only when joblib unpickles the model, because the pickle
    names its classes — and on a cold process that import measured **10.5
    seconds**, against 52 ms to read the model file. Without this, the
    first person to ask for a meal plan after a start waits for all of it,
    and the backend gives up at five seconds and serves a rule-based plan
    without saying so.

    That used to be invisible because everything ran on one machine and
    the process never stopped. A hosting platform lets an idle service
    sleep, which makes "the first caller after a start" a person, over and
    over.

    Failure here is REPORTED, not raised. Having no active model is a
    valid state — Stages 0 and 1 never ask for one — so a service that
    refused to start without a model would take down the meal-plan path
    for the users who need it least. `/health` answers `degraded` and says
    why, which is the same answer it gave before.
    """
    try:
        cn = connect(None)
        try:
            foods, _ = load_foods(cn)
            reason = warm_model(cn, FeatureSpace.from_foods(foods))
        finally:
            cn.close()
        print(
            "ML Service: model ready"
            if reason is None
            else f"ML Service: starting WITHOUT a model — {reason}"
        )
    except Exception as exc:  # noqa: BLE001
        # A database that is not up yet is the ordinary case on a platform
        # where services start in parallel. Say so and serve: the first
        # request will try again, slowly, which is worse than this and
        # better than refusing to start at all.
        print(f"ML Service: could not warm the model at start-up — {exc}")
    yield


app = FastAPI(
    title="ML Service — internal",
    description=__doc__,
    version=FEATURE_VERSION,
    lifespan=lifespan,
)


@app.exception_handler(HTTPException)
def error_envelope(_request: Request, e: HTTPException) -> JSONResponse:
    """The `{"error": {...}}` envelope from §2.5 of the specification."""
    detail = e.detail
    if not isinstance(detail, dict):
        detail = {"code": "ERROR", "message": str(detail)}
    return JSONResponse(status_code=e.status_code, content={"error": detail})


@app.get("/health", response_model=HealthResponse)
def health() -> HealthResponse:
    """No key required: `/health` is what an orchestrator calls, not the
    backend.

    It also reveals nothing beyond a model version name. Requiring the key
    here would force every infrastructure liveness probe to carry an
    application secret.
    """
    cn = connect(None)
    try:
        foods, _ = load_foods(cn)
        space = FeatureSpace.from_foods(foods)
        model, reason = load_active_model(cn, space)
        if model is None:
            return HealthResponse(
                status="degraded",
                activeModel=None,
                featureVersion=FEATURE_VERSION,
                reason=reason,
            )
        with cn.cursor() as cur:
            cur.execute(
                "SELECT trained_at FROM ml_models WHERE id = %s", (model.model_id,)
            )
            row = cur.fetchone()
        return HealthResponse(
            status="healthy",
            activeModel=HealthModel(
                version=model.version,
                algorithm=model.algorithm,
                trainedAt=(
                    row["trained_at"].isoformat()
                    if row and row.get("trained_at")
                    else None
                ),
            ),
            featureVersion=FEATURE_VERSION,
        )
    finally:
        cn.close()


def _cross_check_features(cn, user_id: str, sent: UserFeatures | None) -> list[str]:
    """Compare the `userFeatures` the backend sent against `health_profiles`."""
    if sent is None:
        return []
    with cn.cursor() as cur:
        cur.execute(
            "SELECT gender, activity_level, goal, bmi FROM health_profiles "
            "WHERE user_id = %s",
            (user_id,),
        )
        row = cur.fetchone()
    if row is None:
        return ["userFeatures was sent but the user has no health_profiles row"]

    mismatches: list[str] = []
    for name, sent_value, stored in (
        ("gender", sent.gender, row["gender"]),
        ("activityLevel", sent.activityLevel, row["activity_level"]),
        ("goal", sent.goal, row["goal"]),
    ):
        if sent_value is not None and sent_value != stored:
            mismatches.append(
                f"userFeatures.{name} = {sent_value!r} but the database holds "
                f"{stored!r}"
            )
    if sent.bmi is not None and row["bmi"] is not None:
        if abs(float(sent.bmi) - float(row["bmi"])) > 0.05:
            mismatches.append(
                f"userFeatures.bmi = {sent.bmi} but the database computes "
                f"{float(row['bmi'])}"
            )
    return mismatches


@app.post("/predict", response_model=PredictResponse, dependencies=[Depends(check_key)])
def predict(request: PredictRequest) -> PredictResponse:
    started = time.perf_counter()
    cn = connect(None)
    try:
        with cn.cursor() as cur:
            cur.execute("SELECT id FROM users WHERE id = %s", (request.userId,))
            if cur.fetchone() is None:
                raise HTTPException(
                    status_code=404,
                    detail={
                        "code": "USER_NOT_FOUND",
                        "message": f"No user {request.userId}.",
                    },
                )

        warnings = _cross_check_features(cn, request.userId, request.userFeatures)

        # `limit` must never truncate. With a candidate list it equals the
        # number sent; without one it is `None`, meaning the whole catalogue.
        # `recommend` defaults to 20, and leaving that would return 20 scores
        # for the whole catalogue, with every food past the twentieth
        # treated as if it did not exist — a silent truncation in the
        # middle of Step 3.
        result = recommend(
            cn,
            request.userId,
            limit=(
                None
                if request.candidateFoodIds is None
                else len(request.candidateFoodIds)
            ),
            exclude_foods=request.excludeFoodIds,
            only_candidates=request.candidateFoodIds,
        )

        scored = {c.food.id for c in result.candidates}
        skipped = [
            f for f in (request.candidateFoodIds or []) if f not in scored
        ]

        if not result.candidates:
            # Still a `422`, and still NOT something the backend may fall
            # back from: F1 is the safety layer, and an empty result is it
            # saying this person may eat none of these foods. Now that the
            # default is the whole catalogue, the message has to say which
            # case it is — "all 12 foods you asked about" and "every food
            # that exists" lead to very different answers to the user.
            asked = (
                f"the {len(request.candidateFoodIds)} foods sent"
                if request.candidateFoodIds is not None
                else f"all {result.n_foods_before_f1} active foods"
            )
            excluded_today = (
                ""
                if not request.excludeFoodIds
                else (
                    f" {len(request.excludeFoodIds)} food(s) were also "
                    "excluded as already used today."
                )
            )
            raise HTTPException(
                status_code=422,
                detail={
                    "code": "NO_SCOREABLE_CANDIDATE",
                    "message": (
                        f"The F1 filter removed {asked} — this user may eat "
                        f"none of them.{excluded_today}"
                    ),
                },
            )

        return PredictResponse(
            modelVersion=result.model_version,
            featureVersion=FEATURE_VERSION,
            stage=result.stage,
            alpha=round(result.alpha, 3),
            generationSource=result.generation_source,
            scores=[
                FoodScore(
                    foodId=c.food.id,
                    score=round(c.score, 4),
                    scoreContent=round(c.content_score, 4),
                    scoreMl=(None if c.ml_score is None else round(c.ml_score, 4)),
                    scoreRule=round(c.rule_score, 4),
                )
                for c in result.candidates
            ],
            skippedFoodIds=skipped,
            nFoodsBeforeF1=result.n_foods_before_f1,
            nFoodsAfterF1=result.n_foods_after_f1,
            warnings=warnings + list(result.warnings),
            elapsedMs=int((time.perf_counter() - started) * 1000),
        )
    finally:
        cn.close()


@app.post("/plan", response_model=PlanResponse, dependencies=[Depends(check_key)])
def plan(request: PlanRequest) -> PlanResponse:
    """Step 4 — assemble one day's plan.

    Returns the plan; it writes nothing. `meal_plans` has one owner for
    writes and that is the backend, which holds the `409 MEAL_PLAN_EXISTS`
    rule and the ownership check that belong with a user's own data.

    The status codes follow §8.1's shape:

    * `404 USER_NOT_FOUND`
    * `422` with the code from `PlanInputError` — `PROFILE_REQUIRED` when
      Step 1 has never run for this user, `ONBOARDING_REQUIRED` when the
      profile exists but carries no energy target. Neither is "the ML
      service is unavailable", and the backend must not retry them.
    * `422 NO_SCOREABLE_CANDIDATE` when the F1 filter leaves nothing. Same
      meaning as in `/predict`: the safety layer removed everything, and
      scoring the foods anyway would be it failing open.
    * `422 MEAL_PLAN_REQUIRED` when `mealTypes` names a subset but no plan
      is stored for that date. The backend checks the plan exists before it
      calls here, so this one reaching a client means a bug on that side —
      which is why it is not in §4's catalogue and maps to a `500` there.
    * `400 VALIDATION_FAILED` for a `mealTypes` that is empty or names
      something that is not one of the four meals.
    """
    started = time.perf_counter()
    cn = connect(None)
    try:
        with cn.cursor() as cur:
            cur.execute("SELECT id FROM users WHERE id = %s", (request.userId,))
            if cur.fetchone() is None:
                raise HTTPException(
                    status_code=404,
                    detail={
                        "code": "USER_NOT_FOUND",
                        "message": f"No user {request.userId}.",
                    },
                )

        if request.planDate is None:
            day = now_vn().date()
        else:
            try:
                day = dt_date.fromisoformat(request.planDate)
            except ValueError:
                raise HTTPException(
                    status_code=400,
                    detail={
                        "code": "VALIDATION_FAILED",
                        "message": (
                            f"planDate {request.planDate!r} is not an "
                            "ISO date (YYYY-MM-DD)."
                        ),
                    },
                )

        try:
            result = build_daily_plan(
                cn,
                request.userId,
                plan_date=day,
                exclude_food_ids=request.excludeFoodIds,
                recent_food_ids=request.recentFoodIds,
                exploration_ratio=request.explorationRatio,
                seed=request.seed,
                meal_types=request.mealTypes,
            )
        except PlanInputError as e:
            # Not a malfunction: something the request depends on is not
            # there. The code is the stable string the backend branches on,
            # and the status says whose problem it is — `400` when the
            # REQUEST is wrong (a meal name that is not one of the four),
            # `422` when the request is fine but the user's data is not
            # ready (no health profile, no plan for that day).
            raise HTTPException(
                status_code=400 if e.code == "VALIDATION_FAILED" else 422,
                detail={"code": e.code, "message": e.message},
            )

        built = result.plan
        if not built.items:
            raise HTTPException(
                status_code=422,
                detail={
                    "code": "NO_SCOREABLE_CANDIDATE",
                    "message": (
                        f"The F1 filter left nothing to build a plan from: "
                        f"{result.n_foods_after_f1} of "
                        f"{result.n_foods_before_f1} active foods are safe "
                        f"for this user."
                    ),
                },
            )

        meals = [
            PlanMealOut(
                mealType=slot.meal_type,
                targetKcal=round(slot.target_kcal, 2),
                actualKcal=round(slot.actual_kcal, 2),
                deviationPct=round(slot.deviation_pct, 2),
                items=[
                    PlanItemOut(
                        foodId=item.food.id,
                        foodName=item.food.name,
                        dishRole=item.food.dish_role,
                        mealType=slot.meal_type,
                        kcal=round(item.kcal, 2),
                        portion=round(item.portion, 2),
                        predictedScore=round(item.score, 4),
                        explorationDelta=(
                            None if item.exploration_delta is None
                            else round(item.exploration_delta, 3)
                        ),
                        position=position,
                    )
                    for position, item in enumerate(slot.items, start=1)
                ],
            )
            for slot in built.slots
        ]

        return PlanResponse(
            userId=request.userId,
            planDate=day.isoformat(),
            targetCaloriesKcal=round(result.targets.kcal, 2),
            targetProteinG=round(result.targets.protein_g, 2),
            targetCarbsG=round(result.targets.carb_g, 2),
            targetFatG=round(result.targets.fat_g, 2),
            actualCaloriesKcal=round(built.actual_kcal, 2),
            actualProteinG=round(built.actual_protein, 2),
            actualCarbsG=round(built.actual_carb, 2),
            actualFatG=round(built.actual_fat, 2),
            calorieDeviationPct=round(built.deviation_pct, 2),
            withinTolerance=built.within_tolerance,
            totalPreferenceScore=round(built.total_preference_score, 4),
            explorationRatio=round(built.exploration_ratio, 3),
            actualExplorationRatio=round(built.actual_exploration_ratio, 3),
            stage=result.stage,
            alpha=result.alpha,
            generationSource=result.generation_source,
            modelVersion=result.model_version,
            featureVersion=result.feature_version,
            nFoodsBeforeF1=result.n_foods_before_f1,
            nFoodsAfterF1=result.n_foods_after_f1,
            meals=meals,
            nutrientViolations=[
                NutrientCheckOut(
                    nutrient=target.nutrient,
                    comparator="gte" if target.is_floor else "lte",
                    threshold=target.amount,
                    actual=round(actual, 2),
                    condition=target.condition,
                )
                for target, actual in built.nutrient_violations
            ],
            unenforceableTargets=[
                t.nutrient for t in built.unenforceable_targets
            ],
            meetsNutrientTargets=built.meets_nutrient_targets,
            warnings=list(result.warnings),
            elapsedMs=int((time.perf_counter() - started) * 1000),
        )
    finally:
        cn.close()


@app.post(
    "/foods/safety",
    response_model=FoodSafetyResponse,
    dependencies=[Depends(check_key)],
)
def foods_safety(request: FoodSafetyRequest) -> FoodSafetyResponse:
    """§7.5 — which foods this user may not eat, and under which rule.

    The browse screen needs two different things from F1 and this answers
    both: `excludeUnsafe=true` drops the unsafe foods, and
    `excludeUnsafe=false` shows them with a warning. The detail screen needs
    the warning itself.

    Why it is here rather than computed by the backend: `exclusion_reasons`
    rebuilds the same three rule clauses `allowed_foods` filters by, and
    `cross_check_f1` exists to catch the two drifting apart. A third
    implementation in C# would be the one nothing compares.

    Status codes: `404 USER_NOT_FOUND`.
    """
    started = time.perf_counter()
    cn = connect(None)
    try:
        with cn.cursor() as cur:
            cur.execute("SELECT id FROM users WHERE id = %s", (request.userId,))
            if cur.fetchone() is None:
                raise HTTPException(
                    status_code=404,
                    detail={
                        "code": "USER_NOT_FOUND",
                        "message": f"No user {request.userId}.",
                    },
                )

        # The two calls take the SAME parameters, which is what their own
        # docstrings require: pass them differently and the pair describes
        # two different food sets.
        safe = allowed_foods(cn, user_id=request.userId)
        reasons = exclusion_reasons(cn, user_id=request.userId)

        safe_ids = {row["id"] for row in safe}
        # Every food this user can see at all, so an id that is in neither
        # list can be reported as unknown rather than guessed at.
        #
        # `use_blocked_marks=False` is why this call is not the same as the
        # one above with the conditions dropped: a dish the user has blocked
        # is not unknown to them — they can open it and unblock it — so
        # leaving it out here would answer "no such food" about a dish this
        # very response holds a reason for.
        visible = {
            row["id"]
            for row in allowed_foods(
                cn,
                user_id=request.userId,
                use_saved_conditions=False,
                use_blocked_marks=False,
            )
        }

        asked = (
            list(visible) if request.foodIds is None
            else list(dict.fromkeys(request.foodIds))
        )

        out_safe: list[str] = []
        out_unsafe: list[FoodSafetyOut] = []
        unknown: list[str] = []
        for food_id in asked:
            if food_id not in visible:
                unknown.append(food_id)
            elif food_id in safe_ids:
                out_safe.append(food_id)
            else:
                out_unsafe.append(
                    FoodSafetyOut(
                        foodId=food_id,
                        reasons=[
                            ExclusionReasonOut(
                                ruleType=r.rule_type,
                                condition=r.condition,
                                severityMin=r.severity_min,
                                tag=r.tag,
                                nutrient=r.nutrient,
                                comparator=r.comparator,
                                threshold=r.threshold,
                                value=r.value,
                                missingData=r.missing_data,
                                evidenceLevel=r.evidence_level,
                                citable=r.is_citable,
                                note=r.note or "",
                                kind=r.kind,
                                userChoice=r.is_user_choice,
                            )
                            for r in reasons.get(food_id, ())
                        ],
                    )
                )

        # Sorted, so two calls for the same user answer in the same order and
        # a client can compare them.
        out_safe.sort()
        out_unsafe.sort(key=lambda u: u.foodId)
        unknown.sort()

        return FoodSafetyResponse(
            userId=request.userId,
            safeFoodIds=out_safe,
            unsafe=out_unsafe,
            nFoodsBeforeF1=len(visible),
            nFoodsAfterF1=len(safe_ids),
            unknownFoodIds=unknown,
            elapsedMs=int((time.perf_counter() - started) * 1000),
        )
    finally:
        cn.close()


@app.post(
    "/candidates/count",
    response_model=CandidateCountResponse,
    dependencies=[Depends(check_key)],
)
def candidates_count(
    request: CandidateCountRequest,
) -> CandidateCountResponse:
    """§7.4 — how many foods are left after the conditions ticked so far.

    What the onboarding filter screen calls after every answer, so the user
    watches the catalogue narrow with every answer. It writes nothing and
    reads no saved condition; the set is whatever the request carries.

    Only **hard** rules narrow the count, because only they decide whether a
    food is eligible. A soft rule lowers a food's score and leaves it in the
    plan, so counting it here would tell the user a dish is gone while the
    plan can still contain it. Four of the thirteen conditions therefore
    remove nothing at all — hypertension, diabetes, kidney disease and
    dyslipidaemia are entirely soft or per-day — and the response says so in
    `warnings` rather than leaving the user to wonder why the number did not
    move.

    Status codes:

    * `400 VALIDATION_FAILED` — an unknown severity.
    * `404 USER_NOT_FOUND`, `404 CONDITION_NOT_FOUND`.
    """
    started = time.perf_counter()
    cn = connect(None)
    try:
        bad = [c.severity for c in request.conditions
               if c.severity not in SEVERITY_ORDER]
        if bad:
            raise HTTPException(
                status_code=400,
                detail={
                    "code": "VALIDATION_FAILED",
                    "message": (
                        f"severity {bad} is not one of "
                        f"{list(SEVERITY_ORDER)}."
                    ),
                },
            )

        if request.userId is not None:
            with cn.cursor() as cur:
                cur.execute(
                    "SELECT id FROM users WHERE id = %s", (request.userId,)
                )
                if cur.fetchone() is None:
                    raise HTTPException(
                        status_code=404,
                        detail={
                            "code": "USER_NOT_FOUND",
                            "message": f"No user {request.userId}.",
                        },
                    )

        ids = [c.conditionId for c in request.conditions]
        if ids:
            with cn.cursor() as cur:
                cur.execute(
                    "SELECT id FROM conditions WHERE id IN ("
                    + ", ".join(["%s"] * len(ids))
                    + ")",
                    tuple(ids),
                )
                known = {int(r["id"]) for r in cur.fetchall()}
            missing = sorted(set(ids) - known)
            if missing:
                # Refused rather than ignored. A condition id this service
                # does not know would otherwise be silently dropped, and the
                # screen would show a number for a filter the user did not
                # ask for — on the screen whose whole job is to be exact
                # about what has been excluded.
                raise HTTPException(
                    status_code=404,
                    detail={
                        "code": "CONDITION_NOT_FOUND",
                        "message": f"No condition with id {missing}.",
                    },
                )

        counts = candidate_counts(
            cn,
            conditions=[
                Condition(c.conditionId, c.severity)
                for c in request.conditions
            ],
            user_id=request.userId,
        )

        return CandidateCountResponse(
            nFoodsTotal=counts.n_foods_total,
            nFoods=counts.n_foods,
            byRole=dict(sorted(counts.by_role.items())),
            emptyRequiredRoles=list(counts.empty_required_roles),
            enoughForDeck=counts.enough_for_deck,
            deckSize=DECK_DEFAULT,
            warnings=list(counts.warnings),
            elapsedMs=int((time.perf_counter() - started) * 1000),
        )
    finally:
        cn.close()


@app.post(
    "/condition-rules/preview",
    response_model=RulePreviewResponse,
    dependencies=[Depends(check_key)],
)
def condition_rule_preview(
    request: RulePreviewRequest,
) -> RulePreviewResponse:
    """What a rule that has NOT been saved would leave of the catalogue.

    The dry run behind §7.11.8's `422 RULE_TOO_RESTRICTIVE`. The backend
    cannot answer this on its own: F1 is three `NOT EXISTS` clauses reading
    `condition_rules` directly, so evaluating a hypothetical rule means
    either a second implementation of F1 in C# — the thing this service
    exists to prevent — or doing it where F1 already is.

    **It writes the rule, counts, then rolls back.** The transaction is the
    mechanism: `ml/db.connect` opens with `autocommit=False`, so the insert
    is visible to the very next query on this connection and to nothing
    else. Net effect on the database is nothing, and no other session can
    ever see the rule — which matters, because the rule being previewed is
    one that may empty a dish role, and a plan generated while it was
    visible would fail.

    `ruleId` is the rule being replaced, if any. Passing it makes the
    preview measure the *result* of the edit rather than the effect of
    adding a second rule beside the old one — without it, tightening a
    threshold would be measured as two thresholds at once and read as far
    stricter than the edit really is.

    The count is taken at severity `severe`. A rule's `severity_min` gates
    whether it applies, so the strictest level is the only one that shows
    the worst case, and the worst case is what has to be refused.

    Status codes:

    * `400 VALIDATION_FAILED` — the rule violates a schema CHECK. Returned
      as 400 rather than 422: a malformed rule is a different problem from
      a workable rule that is too strict, and §7.11.8 separates them.
    * `404 CONDITION_NOT_FOUND`.
    """
    started = time.perf_counter()
    cn = connect(None)
    try:
        with cn.cursor() as cur:
            cur.execute(
                "SELECT id FROM conditions WHERE id = %s",
                (request.conditionId,),
            )
            if cur.fetchone() is None:
                raise HTTPException(
                    status_code=404,
                    detail={
                        "code": "CONDITION_NOT_FOUND",
                        "message": f"No condition with id {request.conditionId}.",
                    },
                )

        try:
            with cn.cursor() as cur:
                if request.ruleId:
                    # Remove the rule being replaced, so the count measures
                    # the edit rather than old-and-new together.
                    cur.execute(
                        "DELETE FROM condition_rules WHERE id = %s",
                        (request.ruleId,),
                    )
                cur.execute(
                    "INSERT INTO condition_rules "
                    "(id, condition_id, rule_type, tag_id, nutrient, "
                    " comparator, threshold, scope, severity_min, is_hard, "
                    " penalty, evidence_level, note) "
                    "VALUES (%s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, "
                    "        %s, %s)",
                    (
                        request.ruleId or str(uuid.uuid4()),
                        request.conditionId,
                        request.ruleType,
                        request.tagId,
                        request.nutrient,
                        request.comparator,
                        request.threshold,
                        request.scope,
                        request.severityMin,
                        1 if request.isHard else 0,
                        request.penalty,
                        request.evidenceLevel,
                        request.note,
                    ),
                )
        except (pymysql.err.IntegrityError,
                pymysql.err.OperationalError) as exc:
            # `chk_rule_shape`, `chk_rule_penalty`, `chk_rule_evidence` or a
            # foreign key. The database is the one place these are stated
            # once, so it is the one place to find out — rather than a copy
            # of the same four conditions in C#, which would drift.
            #
            # BOTH exception classes, because MySQL does not use one: a
            # foreign key gives `IntegrityError` while a violated CHECK
            # gives `OperationalError` 3819. Catching only the first turned
            # a malformed rule into a 500 with a stack trace, which is the
            # one answer that tells the caller nothing.
            cn.rollback()
            raise HTTPException(
                status_code=400,
                detail={
                    "code": "VALIDATION_FAILED",
                    "message": f"The rule violates a schema constraint: {exc}",
                },
            ) from exc

        counts = candidate_counts(
            cn,
            conditions=[Condition(request.conditionId, "severe")],
        )

        with cn.cursor() as cur:
            cur.execute(
                "SELECT COUNT(*) AS n FROM user_conditions WHERE condition_id = %s",
                (request.conditionId,),
            )
            affected = int(cur.fetchone()["n"])

        return RulePreviewResponse(
            nFoodsTotal=counts.n_foods_total,
            nFoods=counts.n_foods,
            byRole=dict(sorted(counts.by_role.items())),
            emptyRequiredRoles=list(counts.empty_required_roles),
            affectedUsers=affected,
            warnings=list(counts.warnings),
            elapsedMs=int((time.perf_counter() - started) * 1000),
        )
    finally:
        # Always. The rule was never meant to survive this request, and the
        # `finally` is what makes that true on the paths that raise too —
        # `cn.close()` alone would roll back as well, but only by relying on
        # the driver's default, which is not a thing to leave implicit when
        # the alternative is a live rule nobody asked for.
        cn.rollback()
        cn.close()


@app.post(
    "/survey-deck",
    response_model=SurveyDeckResponse,
    dependencies=[Depends(check_key)],
)
def survey_deck(request: SurveyDeckRequest) -> SurveyDeckResponse:
    """§7.4.1 — the deck of foods a new user swipes through.

    Why this is here and not in the backend: the deck is drawn by a
    farthest-point traversal over the **feature space**, the same space Step
    3 scores in, and the F1 filter decides which foods are even eligible.
    Both live in this service. A C# copy would be a second implementation of
    the selection that decides what every new user's preference vector is
    built from.

    It writes nothing. The session id, the `interactions` rows and the
    `onboarding_completed_at` stamp all belong to the backend, which owns a
    user's own data; this service answers "which foods, in which order".

    Status codes:

    * `404 USER_NOT_FOUND`
    * `422 NO_SCOREABLE_CANDIDATE` when the F1 filter removes every food.
      Same meaning as in `/predict` and `/plan`: the safety layer says this
      person may eat none of the catalogue. Not retryable, and not an
      outage — asking them anyway would be the filter failing open.
    """
    started = time.perf_counter()
    cn = connect(None)
    try:
        with cn.cursor() as cur:
            cur.execute("SELECT id FROM users WHERE id = %s", (request.userId,))
            if cur.fetchone() is None:
                raise HTTPException(
                    status_code=404,
                    detail={
                        "code": "USER_NOT_FOUND",
                        "message": f"No user {request.userId}.",
                    },
                )

        result = build_deck(cn, request.userId, size=request.size)

        if not result.food_ids:
            raise HTTPException(
                status_code=422,
                detail={
                    "code": "NO_SCOREABLE_CANDIDATE",
                    "message": (
                        f"The F1 filter removed all "
                        f"{result.n_foods_before_f1} active foods for this "
                        "user, so there is nothing to ask about."
                    ),
                },
            )

        return SurveyDeckResponse(
            userId=request.userId,
            foodIds=list(result.food_ids),
            totalItems=len(result.food_ids),
            # `min`, not the constant: see the field's own note.
            minRequired=min(DECK_MIN, len(result.food_ids)),
            nFoodsBeforeF1=result.n_foods_before_f1,
            nFoodsAfterF1=result.n_foods_after_f1,
            nCategories=result.n_categories,
            nCategoriesTotal=result.n_categories_total,
            featureVersion=FEATURE_VERSION,
            warnings=list(result.warnings),
            elapsedMs=int((time.perf_counter() - started) * 1000),
        )
    finally:
        cn.close()


@app.post(
    "/profiles/{user_id}/rebuild",
    response_model=RebuildResponse,
    dependencies=[Depends(check_key)],
)
def rebuild(user_id: str) -> RebuildResponse:
    cn = connect(None)
    try:
        with cn.cursor() as cur:
            cur.execute("SELECT id FROM users WHERE id = %s", (user_id,))
            if cur.fetchone() is None:
                raise HTTPException(
                    status_code=404,
                    detail={
                        "code": "USER_NOT_FOUND",
                        "message": f"No user {user_id}.",
                    },
                )

        profile = rebuild_profile(cn, user_id)
        if profile.n_signals == 0:
            # `422` per §8.2. The empty vector is still stored: Stage 0 works
            # with it, and an empty row is very different from a missing one
            # — a missing row leaves `serve` unable to tell whether the
            # profile was ever built.
            raise HTTPException(
                status_code=422,
                detail={
                    "code": "INSUFFICIENT_SIGNALS",
                    "message": (
                        "This user has no usable swipe left after the F1 "
                        "filter — no preference vector could be built."
                    ),
                },
            )
        return RebuildResponse(
            userId=user_id,
            featureVersion=FEATURE_VERSION,
            nSignals=profile.n_signals,
            sumAbsWeight=float(profile.sum_abs_weight),
            stage=stage_for(profile.n_signals),
            alpha=round(alpha(profile.n_signals), 3),
            updatedAt=now_vn().isoformat(),
        )
    finally:
        cn.close()


@app.post(
    "/train",
    response_model=TrainResponse,
    status_code=202,
    dependencies=[Depends(check_key)],
)
def train(request: TrainRequest) -> TrainResponse:
    cn = connect(None)
    try:
        with cn.cursor() as cur:
            cur.execute(
                "SELECT COUNT(*) n FROM ml_training_samples "
                "WHERE dataset_version = %s",
                (request.datasetVersion,),
            )
            n = int(cur.fetchone()["n"])
        if n == 0:
            raise HTTPException(
                status_code=404,
                detail={
                    "code": "DATASET_NOT_FOUND",
                    "message": (
                        f"No sample has dataset_version = "
                        f"{request.datasetVersion!r}. Build it first with "
                        f"`python -m ml.build_dataset --version "
                        f"{request.datasetVersion} --apply`."
                    ),
                },
            )
    finally:
        cn.close()

    now = now_vn()
    job_id = f"train-{now:%Y%m%d-%H%M%S}"
    if not training.acquire(job_id, now.isoformat()):
        current = training.running or {}
        raise HTTPException(
            status_code=409,
            detail={
                "code": "TRAINING_IN_PROGRESS",
                "message": (
                    f"A {current.get('kind', 'train')} job is already in "
                    f"progress "
                    f"({current.get('jobId')}, started "
                    f"{current.get('startedAt')})."
                ),
            },
        )

    threading.Thread(
        target=_run_training, args=(job_id, request), name=job_id, daemon=True
    ).start()
    return TrainResponse(jobId=job_id, status="queued", startedAt=now.isoformat())


class BuildDatasetRequest(BaseModel):
    """The `/dataset/build` body. Every field optional."""

    #: `ml_training_samples.dataset_version`.
    #:
    #: **15 characters, not the column's 20.** Training names its model
    #: `{algorithm}-{dataset}-{n}` into `ml_models.version`, which is also
    #: 20 wide, so a dataset name that fills its own column overflows that
    #: one — and it does so on a background thread, long after this call
    #: answered 202. Refusing it here turns a model that silently never
    #: appears into an error the caller reads immediately.
    #:
    #: Omitted means one named for the minute it was built, which is what
    #: an automated loop wants: a fresh frozen version each time, in an
    #: order anybody reading the table can follow.
    version: str | None = Field(default=None, min_length=1, max_length=15)

    #: Negatives per user as a ratio of that person's signal count.
    negativeRatio: float = Field(default=0.5, ge=0.0, le=10.0)

    #: Where a random negative may come from. `catalogue` is the default and
    #: `shown` restricts it to food somebody has actually seen — a trade,
    #: not a fix; see `random_negatives`.
    negativePool: Literal["catalogue", "shown"] = "catalogue"

    folds: int = Field(default=5, ge=2, le=20)
    seed: int = Field(default=42)


class BuildDatasetResponse(BaseModel):
    jobId: str
    status: str
    startedAt: str

    #: The version the job is writing. Echoed because the caller may not
    #: have chosen it, and it is what `POST /train` needs next.
    datasetVersion: str


def _run_build_dataset(
    job_id: str, version: str, request: BuildDatasetRequest
) -> None:
    """Run `ml.build_dataset` on a background thread, as `/train` does."""
    try:
        from ml.training import build_dataset as build_module

        args = [
            "--version", version,
            "--random-neg-ratio", str(request.negativeRatio),
            "--neg-pool", request.negativePool,
            "--folds", str(request.folds),
            "--seed", str(request.seed),
            "--apply",
        ]
        code = build_module.main(args)
        print(f"[dataset {job_id}] finished, exit code {code}", flush=True)
    except Exception as e:  # pragma: no cover
        print(f"[dataset {job_id}] ERROR: {type(e).__name__}: {e}", flush=True)
    finally:
        training.release()


@app.post(
    "/dataset/build",
    response_model=BuildDatasetResponse,
    status_code=202,
    dependencies=[Depends(check_key)],
)
def build_dataset_endpoint(
    request: BuildDatasetRequest | None = None,
) -> BuildDatasetResponse:
    """Rebuild `ml_training_samples` from every signal now in the database.

    The missing half of the retraining loop. `POST /train` fits a model to
    a dataset version that already exists; nothing over HTTP could create
    one, so an automated loop calling `/train` repeatedly refitted the same
    frozen rows and learned nothing new. Ratings collected since the last
    build never reached the model.

    ## A version is written once and never again

    `build_dataset --apply` opens by deleting every row of the version it
    is about to write. On the command line that is a person's choice. Over
    HTTP it is a silent way to invalidate work: `ml_models.n_train` and
    every row of `ml_evaluations` point at a `dataset_version`, and
    rewriting those rows leaves the recorded numbers describing data that
    no longer exists. Chapter 3 rests on exactly those numbers.

    So an existing version is refused here — `409 DATASET_EXISTS` — and the
    default version name carries the minute, so a loop never has to choose
    one and never collides.
    """
    request = request or BuildDatasetRequest()
    now = now_vn()

    # 13 characters, which leaves `gb-<this>-1` at 18 of the 20 that
    # `ml_models.version` holds, and room for a two-digit counter.
    version = request.version or f"ds-{now:%y%m%d%H%M}"

    cn = connect(None)
    try:
        with cn.cursor() as cur:
            cur.execute(
                "SELECT COUNT(*) n FROM ml_training_samples "
                "WHERE dataset_version = %s",
                (version,),
            )
            if int(cur.fetchone()["n"]) > 0:
                raise HTTPException(
                    status_code=409,
                    detail={
                        "code": "DATASET_EXISTS",
                        "message": (
                            f"dataset_version {version!r} already has rows. "
                            f"A version is frozen once written, because "
                            f"ml_models.n_train and ml_evaluations refer to "
                            f"it. Build a new version instead, or omit "
                            f"`version` to get one named for this minute."
                        ),
                    },
                )

        # Nothing to learn from is worth saying plainly, rather than
        # producing an empty version that `/train` would then reject with a
        # message pointing back here.
        with cn.cursor() as cur:
            cur.execute("SELECT COUNT(*) n FROM feedbacks")
            feedback_rows = int(cur.fetchone()["n"])
            cur.execute("SELECT COUNT(*) n FROM interactions")
            swipe_rows = int(cur.fetchone()["n"])
        if feedback_rows + swipe_rows == 0:
            raise HTTPException(
                status_code=422,
                detail={
                    "code": "NO_SIGNALS",
                    "message": (
                        "There is no rating and no swipe in the database, "
                        "so a dataset built now would hold nothing but "
                        "random negatives."
                    ),
                },
            )
    finally:
        cn.close()

    job_id = f"dataset-{now:%Y%m%d-%H%M%S}"
    if not training.acquire(job_id, now.isoformat(), kind="dataset"):
        current = training.running or {}
        raise HTTPException(
            status_code=409,
            detail={
                "code": "TRAINING_IN_PROGRESS",
                "message": (
                    f"A {current.get('kind', 'train')} job is already in "
                    f"progress ({current.get('jobId')}, started "
                    f"{current.get('startedAt')})."
                ),
            },
        )

    threading.Thread(
        target=_run_build_dataset,
        args=(job_id, version, request),
        name=job_id,
        daemon=True,
    ).start()
    return BuildDatasetResponse(
        jobId=job_id,
        status="queued",
        startedAt=now.isoformat(),
        datasetVersion=version,
    )


class DailyLimitsRequest(BaseModel):
    """The `/daily-limits` body."""

    userId: str = Field(min_length=1)

    #: `yyyy-MM-dd`. The day whose diary and plan are measured. Omitted means
    #: today in Asia/Ho_Chi_Minh, which is the one clock this system keeps.
    date: str | None = None


class DailyLimitOut(BaseModel):
    """One per-day threshold, with how much of it is used up.

    The parts, not a sentence: the backend writes the Vietnamese, as it does
    for every other figure that reaches a user.
    """

    #: `conditions.name_vi` — Vietnamese, because it is data and the one
    #: field here a user sees as it stands.
    condition: str

    #: A `food_nutrition` column name, shared with
    #: `condition_rules.nutrient`.
    nutrient: str

    #: `lte` for a ceiling, `gte` for a floor. Both exist: sodium
    #: <= 2 000 mg/day is a ceiling, fibre >= 25 g/day is a floor, and a
    #: client that assumed ceilings would report the second one backwards.
    comparator: str

    threshold: float

    #: Already eaten, from `food_diary`. Not changeable.
    eaten: float

    #: In the day's plan and not eaten yet. Still swappable.
    planned: float

    #: Servings counted above that have **no measurement** for this
    #: nutrient.
    #:
    #: Sent because the two figures are a **lower bound** without it. A day
    #: whose purine is unknown for twenty of its dishes is not a day under
    #: the limit, and a screen that showed "còn 250 mg" would be stating
    #: something nobody measured. `ml/steps/daily_limits.py` adds 0 for a missing
    #: value and raises this count instead of excluding the dish, because
    #: blocking on absent data would exclude 611 of 771 foods.
    missingEaten: int
    missingPlanned: int

    #: A hard threshold **blocks** a dish; a soft one only **costs score**.
    #: Merging them turns a recommendation into a prohibition — WHO's sugar
    #: <= 25 g/day is advice, sodium <= 2 000 mg is a limit.
    isHard: bool

    #: The multiplier applied when a soft threshold is exceeded; `null` on a
    #: hard one. See `ml/scoring.penalty`.
    penalty: float | None

    #: How well-founded the threshold is — `definitional` · `published` ·
    #: `derived` · `unsupported`. The 2 000 mg sodium bar can cite WHO; the
    #: 300 mg cholesterol bar cannot, because that threshold was withdrawn.
    #: An interface quoting both in the same voice would be dishonest.
    evidenceLevel: str

    #: The threshold's provenance, verbatim from `condition_rules.note`.
    note: str


class NutrientTotalsOut(BaseModel):
    """Per-nutrient totals for a group of servings, **with** what is unknown.

    `totals` sums only the cells that hold a number, so it is a **lower
    bound**; `missing` says how many servings have no measurement for each
    nutrient. Sending the sum without the count would be a falsely certain
    figure, and this is a health application — the certainty is the part
    that would mislead.
    """

    totals: dict[str, float]
    missing: dict[str, int]
    nServings: int


class DailyLimitsResponse(BaseModel):
    userId: str
    date: str

    #: Every per-day threshold that applies to this user at their declared
    #: severities, hard and soft. Empty for someone with no condition that
    #: sets one, which is most people.
    limits: list[DailyLimitOut]

    #: What the day has taken in, and what is still planned, for **every**
    #: nutrient — not only the ones with a threshold. The interface shows
    #: energy and macronutrients from these for a user with no condition at
    #: all.
    eaten: NutrientTotalsOut
    planned: NutrientTotalsOut

    elapsedMs: int


@app.post(
    "/daily-limits",
    response_model=DailyLimitsResponse,
    dependencies=[Depends(check_key)],
)
def daily_limits_for(request: DailyLimitsRequest) -> DailyLimitsResponse:
    """The per-day thresholds of one person for one day — §4.3's `scope =
    'per_day'` rules, with how much of each is used up.

    ## Why this is an endpoint and not arithmetic in the backend

    These thresholds live in `condition_rules` as **data**, and three things
    read them: the F1 filter does not (per-day rules filter no dish), Step 4
    phase 5 repairs a plan against them, and this is the third — a screen
    telling someone with hypertension how much sodium is left today. Adding a
    fourth reader in C# would be a second implementation of `severity_min`,
    of the hard/soft split and of the missing-measurement rule, and
    `cross_check_f1` exists because even two SQL statements in one file can
    drift.

    ## What it does NOT do

    It filters nothing and refuses nothing. A per-day threshold cannot
    exclude a dish — a salty dish is fine if the day's total stays under the
    bar — which is why `ml/f1_filter.daily_limit_rules` hands these to Step 4
    rather than dropping foods, and why this answer is a report rather than a
    verdict.

    Status codes: `404 USER_NOT_FOUND`.
    """
    started = time.perf_counter()
    day = _parse_day(request.date)
    cn = connect(None)
    try:
        with cn.cursor() as cur:
            cur.execute("SELECT id FROM users WHERE id = %s", (request.userId,))
            if cur.fetchone() is None:
                raise HTTPException(
                    status_code=404,
                    detail={
                        "code": "USER_NOT_FOUND",
                        "message": f"No user {request.userId}.",
                    },
                )

        # The conditions have to be READ and passed. `daily_limits.status`
        # takes an empty list as "this person has no threshold" rather than
        # looking them up — unlike `f1_filter.allowed_foods`, which does —
        # so calling it without them answers 200 with an empty list for a
        # user with gout. The severities travel with them, which is what
        # makes a `severity_min` comparison possible at all: gout's purine
        # rule applies from `moderate`, and hypertension tightens its sodium
        # bar at `severe`.
        state = limit_status(
            cn,
            request.userId,
            conditions=conditions_for_user(cn, request.userId),
            day=day,
        )

        return DailyLimitsResponse(
            userId=request.userId,
            date=day.isoformat(),
            limits=[
                DailyLimitOut(
                    condition=limit.condition,
                    nutrient=limit.nutrient,
                    comparator=limit.comparator,
                    threshold=limit.threshold,
                    eaten=limit.eaten,
                    planned=limit.planned,
                    missingEaten=limit.missing_eaten,
                    missingPlanned=limit.missing_planned,
                    isHard=limit.is_hard,
                    penalty=limit.penalty,
                    evidenceLevel=limit.evidence_level,
                    note=limit.note or "",
                )
                for limit in state.limits
            ],
            eaten=_totals_out(state.eaten),
            planned=_totals_out(state.planned),
            elapsedMs=int((time.perf_counter() - started) * 1000),
        )
    finally:
        cn.close()


def _parse_day(value: str | None) -> dt_date:
    """`yyyy-MM-dd`, or today in the one time zone this system keeps.

    Rejected rather than guessed: a date this service could not read would
    otherwise become "today" silently, and the answer would be about the
    wrong day with nothing saying so.
    """
    if value is None:
        return now_vn().date()
    try:
        return dt_date.fromisoformat(value)
    except ValueError:
        raise HTTPException(
            status_code=400,
            detail={
                "code": "VALIDATION_FAILED",
                "message": f"`date` must be yyyy-MM-dd, got {value!r}.",
            },
        ) from None


def _totals_out(totals: NutrientTotals) -> NutrientTotalsOut:
    return NutrientTotalsOut(
        totals=dict(totals.totals),
        missing=dict(totals.missing),
        nServings=totals.n_servings,
    )
