# -*- coding: utf-8 -*-
"""Step 4's database wiring — what `ml/steps/serve.py` is to Step 3.

`ml/steps/menu_builder.py` is pure: foods, a profile and targets in, a plan out.
This file is what reads those out of MySQL and hands the result to
`POST /plan`.

    load_targets      Step 1's numbers, as the backend computed them
    load_kept_items   the servings of a stored plan that are to stay
    build_daily_plan  Step 3 -> Step 4, for one user and one day

## It consumes Step 3 rather than scoring again

`build_daily_plan` calls `serve.recommend` and feeds its candidates into the
builder. That is deliberate: the alternative is to load the model, build the
feature rows and score them here, which is the fourth place in this
repository that would do the same arithmetic. `tools/check/check_be_parity.py`
exists because three implementations of Step 1 drifted apart in ways nothing
reported, and `recommend` already returns everything Step 4 needs — the
F1-safe set, the per-food model score, the stage, α and the model version.

## It does NOT write anything

No `meal_plans` row is created here. A table should have one owner for
writes, and `meal_plans` belongs to the backend: it carries the `409
MEAL_PLAN_EXISTS` rule, the ownership check and the authentication that go
with a user's own data. This service writes the `ml_*` tables and reads
everything else.

## Step 1 is read, not recomputed

`health_profiles.daily_calories_target` and the three `target_*_pct` columns
hold Step 1's output, computed by the backend. They are read as they stand.
Recomputing the TDEE here would make a **fourth** implementation of Step 1,
and the plan would then be built against a target the user was never shown.

## Note on language

Identifiers and comments are English. The `code` of a `PlanInputError` is a
stable string the backend branches on — the §4 catalogue — and its `message`
is developer-facing English for the log, not text for a user.
"""

from __future__ import annotations

import random
from dataclasses import dataclass
from datetime import date
from typing import Mapping, Sequence

from ml.steps.f1_filter import conditions_for_user, daily_limit_rules, soft_rules
from ml.core.features import FEATURE_VERSION, FeatureSpace, Food, load_foods
from ml.steps.menu_builder import (
    MEAL_STRUCTURE,
    MEAL_TYPES,
    DailyPlan,
    MenuBuilder,
    NutrientTarget,
    PlanItem,
    targets_from_limit_rows,
)

# `ml.steps.serve` is imported inside `build_daily_plan`, not here. It pulls
# in joblib, numpy and the trained model, and nothing above `build_daily_plan`
# needs any of that: the variety rule of `docs/PLAN_VARIETY.md` —
# `servings_needed`, `_floor_for`, `thin_out_recent` — is arithmetic over a
# list of dish roles. `tools/check/check_plan_variety.py` checks exactly those
# three, and the CI job that runs it installs no packages, on purpose, so that
# the rule stays checkable anywhere a Python lives. A module-level import here
# would make that job depend on the whole scoring stack to test three
# functions that never touch it.

#: Energy per gram, for turning a macro percentage into grams. Protein and
#: carbohydrate 4 kcal/g, fat 9 — the Atwater factors the whole project uses.
KCAL_PER_GRAM = {"protein": 4.0, "carb": 4.0, "fat": 9.0}


class PlanInputError(Exception):
    """Something the user has to supply is missing.

    Carries a `code` from the §4 catalogue so the backend can turn it into
    the right answer: this is never "the ML service is broken", it is "this
    person cannot have a plan yet", and the two must not reach the user as
    the same screen.
    """

    def __init__(self, code: str, message: str) -> None:
        super().__init__(message)
        self.code = code
        self.message = message


@dataclass(frozen=True)
class PlanTargets:
    """Step 1's output for one user, in the units Step 4 needs."""

    kcal: float
    protein_g: float
    carb_g: float
    fat_g: float
    #: The three percentages as stored, for the explanation and for the
    #: `meal_plans` row.
    macro_pct: tuple[float, float, float]


def load_targets(cn, user_id: str) -> PlanTargets:
    """Read Step 1's numbers out of `health_profiles`.

    Raises rather than inventing a default. A plan built against a guessed
    energy target is worse than no plan: it looks exactly like a real one,
    the user follows it, and `calorie_deviation_pct` reports a tidy figure
    against a number nobody computed.
    """
    with cn.cursor() as cur:
        cur.execute(
            "SELECT daily_calories_target, target_protein_pct, "
            "       target_carbs_pct, target_fat_pct "
            "FROM health_profiles WHERE user_id = %s",
            (user_id,),
        )
        row = cur.fetchone()

    if row is None:
        raise PlanInputError(
            "PROFILE_REQUIRED",
            f"User {user_id} has no health_profiles row, so Step 1 has "
            "never run: there is no energy target to build a plan against.",
        )
    if row["daily_calories_target"] is None:
        raise PlanInputError(
            "ONBOARDING_REQUIRED",
            f"User {user_id} has a health profile but "
            "daily_calories_target is NULL — Step 1 has not been computed "
            "for them yet.",
        )

    kcal = float(row["daily_calories_target"])
    protein_pct = float(row["target_protein_pct"])
    carb_pct = float(row["target_carbs_pct"])
    fat_pct = float(row["target_fat_pct"])

    return PlanTargets(
        kcal=kcal,
        protein_g=kcal * protein_pct / 100 / KCAL_PER_GRAM["protein"],
        carb_g=kcal * carb_pct / 100 / KCAL_PER_GRAM["carb"],
        fat_g=kcal * fat_pct / 100 / KCAL_PER_GRAM["fat"],
        macro_pct=(protein_pct, carb_pct, fat_pct),
    )


#: The statuses of a `meal_plan_items` row that is still food on the plate.
#: `replaced` is the record of a swap that already happened — the dish is not
#: being eaten, and counting it would add one dish's energy to the day for
#: every change the user ever made.
ON_PLATE = ("suggested", "kept", "eaten", "skipped")


def load_kept_items(
    cn,
    user_id: str,
    plan_date: date,
    *,
    rebuild: Sequence[str],
    foods: Mapping[str, Food],
) -> tuple[dict[str, list[PlanItem]], list[str]]:
    """The servings of the stored plan that are NOT being rebuilt.

    Returns `({meal: items}, warnings)`.

    Read here rather than sent by the backend. The backend owns the WRITES to
    `meal_plans`, and this service reads whatever it needs — the decision
    that also made `/predict` read the catalogue itself. A kept meal travelling
    through an HTTP body would be a second copy of rows that already exist,
    and a plan whose energy depended on the caller restating it correctly.

    `foods` is the **whole catalogue**, not the F1-safe subset: a dish on the
    plate stays on the plate even if the user has since declared a condition
    that would now exclude it. Dropping it from the day's totals would make
    the energy of a plan depend on when it was read.
    """
    with cn.cursor() as cur:
        cur.execute(
            "SELECT id FROM meal_plans WHERE user_id = %s AND plan_date = %s",
            (user_id, plan_date),
        )
        row = cur.fetchone()

    if row is None:
        raise PlanInputError(
            "MEAL_PLAN_REQUIRED",
            f"User {user_id} has no plan for {plan_date}, so there is no day "
            "to rebuild a meal inside. Build the whole day first.",
        )

    with cn.cursor() as cur:
        cur.execute(
            "SELECT food_id, meal_type, portion_multiplier, predicted_score, "
            "       exploration_delta "
            "FROM meal_plan_items "
            "WHERE meal_plan_id = %s AND status IN "
            + "(" + ", ".join(["%s"] * len(ON_PLATE)) + ") "
            "ORDER BY meal_type, position, id",
            (row["id"], *ON_PLATE),
        )
        rows = cur.fetchall()

    rebuilding = set(rebuild)
    kept: dict[str, list[PlanItem]] = {}
    warnings: list[str] = []
    for r in rows:
        meal = r["meal_type"]
        if meal in rebuilding:
            continue
        food = foods.get(r["food_id"])
        if food is None:
            # Deactivated or deleted since the plan was built. Reported, and
            # left out: there is no nutrition to count. The row stays in the
            # database and the backend still shows it.
            warnings.append(
                f"Kept serving {r['food_id']} in {meal} is not in the active "
                "catalogue, so it does not count towards the day's totals."
            )
            continue
        kept.setdefault(meal, []).append(
            PlanItem(
                food=food,
                # The stored score, not a fresh one. The row is not being
                # rewritten, so the response has to report what the database
                # holds; recomputing it here would show the user a number
                # that is nowhere on disk.
                score=float(r["predicted_score"] or 0.0),
                exploration_delta=(
                    None if r["exploration_delta"] is None
                    else float(r["exploration_delta"])
                ),
                portion=float(r["portion_multiplier"]),
            )
        )

    return kept, warnings


@dataclass(frozen=True)
class PlanResult:
    """The plan, with everything the backend needs to record beside it."""

    plan: DailyPlan
    targets: PlanTargets
    #: Which scoring stage produced the preference scores, and the α used —
    #: `cold`, `content`, `hybrid` or `ml`.
    stage: str
    alpha: float
    generation_source: str
    model_version: str | None
    feature_version: str
    n_signals: int
    n_foods_before_f1: int
    n_foods_after_f1: int
    warnings: tuple[str, ...]


def servings_needed(role: str) -> int:
    """How many servings of `role` a full day can ask for.

    Required and optional both counted: the optional ones are what phase 2
    tops the day up with, and a role whose pool was thinned to the bare
    required count would leave that phase nothing to reach for.
    """
    return sum(
        shape.required.count(role) + shape.optional.count(role)
        for shape in MEAL_STRUCTURE.values()
    )


def _floor_for(role: str) -> int:
    """How many dishes of a role must stay available, whatever the rule says.

    Exactly what a full day can ask for — the point at which the role has
    **run out**, not the point at which it gets thin. That is the rule as it
    was asked for: a dish may come back only once there is nothing else
    left.

    An earlier draft kept twice this many, reasoning that phase 3's local
    search needs spares to swap with. It cost more than it bought. With two
    `Món rau` dishes in the offline catalogue and one needed a day, a floor
    of two meant neither could ever be held back, so the same vegetable
    appeared every single day — the exact complaint this change exists to
    answer. At this floor they alternate.

    The trade is real but small: where the valve bites, the user's safe
    catalogue was already too thin to be choosy, and a day that repeats a
    dish is better than a day missing a serving.
    """
    return max(1, servings_needed(role))


def thin_out_recent(
    candidates: Sequence[Food],
    recent_food_ids: Sequence[str],
) -> tuple[list[Food], list[str]]:
    """Drop recently served dishes, but never to the point of starving a role.

    The variety rule of `docs/PLAN_VARIETY.md`. Measured before it existed,
    one real account had been shown 52 different dishes over 39 days out of
    a catalogue of 771: every day was built from the same profile against
    the same catalogue, `_greedy_pick` is an argmax, and nothing remembered
    yesterday. So the same breakfast came back six days in seven.

    `recent_food_ids` arrives **most recently served first**, and that order
    is the whole mechanism. Per role, as many as possible are dropped from
    the front; once the role is down to `_floor_for` dishes the rest — the
    ones served longest ago — are put back. The rotation therefore closes on
    itself rather than a meal losing a serving, which is what the person who
    asked for this called "một vòng loop".

    Per **role**, not over the catalogue as a whole: 300 spare main dishes
    cannot fill a drinks slot, and a single global count would let a role
    with four safe dishes be emptied while the total still looked healthy.

    Returns the candidates to build from, and a warning per role that had to
    put something back — those are worth seeing in the log, because they say
    this user's safe catalogue is close to too small for the rule.
    """
    if not recent_food_ids:
        return list(candidates), []

    # Position in the recency order. Dishes not in it sort last and are
    # never dropped.
    rank = {food_id: i for i, food_id in enumerate(recent_food_ids)}

    by_role: dict[str, list[Food]] = {}
    for food in candidates:
        by_role.setdefault(food.dish_role, []).append(food)

    drop: set[str] = set()
    warnings: list[str] = []
    for role, pool in by_role.items():
        recent_here = sorted(
            (f.id for f in pool if f.id in rank), key=lambda i: rank[i]
        )
        if not recent_here:
            continue
        room = max(0, len(pool) - _floor_for(role))
        drop.update(recent_here[:room])
        if room < len(recent_here):
            warnings.append(
                f"variety: role {role} has {len(pool)} safe dishes and "
                f"{len(recent_here)} of them were served in the window, so "
                f"{len(recent_here) - room} of the oldest were offered again "
                f"to keep {_floor_for(role)} to choose from."
            )

    return [f for f in candidates if f.id not in drop], warnings


def build_daily_plan(
    cn,
    user_id: str,
    *,
    plan_date: date,
    exclude_food_ids: Sequence[str] = (),
    recent_food_ids: Sequence[str] = (),
    exploration_ratio: float = 0.3,
    seed: int | None = None,
    meal_types: Sequence[str] | None = None,
) -> PlanResult:
    """Steps 3 and 4 for one user and one day.

    `exclude_food_ids` are the foods not to use — what the user has already
    eaten today, so the plan does not repeat a dish. It comes from the
    backend because the request is the backend's: this service could read
    `food_diary` itself, and `ml/steps/daily_limits.py` does, but then two callers
    would disagree about what "today" means for a user in another time zone.
    **Hard**: honoured whatever it costs.

    `recent_food_ids` are the dishes the last few days already offered, most
    recently served first — the variety rule of `docs/PLAN_VARIETY.md`.
    **Soft**: see `thin_out_recent`, which puts the oldest back when a role
    would be left with too few. It comes from the backend for the same
    reason as the list above — the window is measured in days, and days are
    the backend's clock.

    `seed` makes the exploration group reproducible. `None` is a fresh plan
    each time, which is what a user wants; a fixed seed is for the checkers,
    which cannot compare a plan that changes on every run.

    `meal_types` rebuilds only those meals of an existing plan, keeping the
    rest — what §7.6's "sinh lại một bữa" needs. `None` builds the whole day.
    A subset requires a stored plan for that date: the day is the unit the
    ±10 % commitment and every `per_day` threshold are measured over, so
    there has to be a day to measure. Without one, `MEAL_PLAN_REQUIRED`.
    """
    # Step 3's scorer, imported here rather than at the top of the module —
    # see the note beside the import block.
    from ml.steps.serve import load_preference_profile, recommend

    targets = load_targets(cn, user_id)

    # Step 3, over the whole F1-safe catalogue. `limit=None` so nothing is
    # truncated: Step 4 has to see every food it is allowed to choose from,
    # and `recommend`'s default of 20 would quietly hand it a shortlist.
    scored = recommend(
        cn,
        user_id,
        limit=None,
        exclude_foods=exclude_food_ids,
    )

    foods, _ = load_foods(cn)
    space = FeatureSpace.from_foods(foods)
    profile, profile_warning = load_preference_profile(cn, user_id, space)

    # The meals to rebuild, and the servings that stay.
    kept: dict[str, list[PlanItem]] = {}
    kept_warnings: list[str] = []
    if meal_types is not None:
        unknown = sorted(set(meal_types) - set(MEAL_TYPES))
        if unknown:
            raise PlanInputError(
                "VALIDATION_FAILED",
                f"Not a meal of a plan: {unknown}. The four are "
                f"{list(MEAL_TYPES)}.",
            )
        if not meal_types:
            raise PlanInputError(
                "VALIDATION_FAILED",
                "mealTypes is empty: there would be nothing to build. Omit "
                "it to build the whole day.",
            )
        if set(meal_types) != set(MEAL_TYPES):
            kept, kept_warnings = load_kept_items(
                cn,
                user_id,
                plan_date,
                rebuild=meal_types,
                foods={f.id: f for f in foods},
            )

    conditions = conditions_for_user(cn, user_id)
    # The hard per-day thresholds are what phase 5 repairs against. Soft
    # per-day rules are `ml/steps/daily_limits.py`'s business, not Step 4's.
    day_targets: list[NutrientTarget] = targets_from_limit_rows(
        daily_limit_rules(cn, conditions, hard_only=True)
    )
    # The per-meal soft rules — the scope that had no enforcing layer until
    # Step 4 existed. `MenuBuilder` filters by scope again, so a wrong one
    # cannot slip through, but filtering here keeps the intent visible.
    per_meal = [r for r in soft_rules(cn, conditions) if r.scope == "per_meal"]

    # The variety rule, applied to the candidate list and NOT inside
    # `MenuBuilder`. That is deliberate: Step 4 has a second implementation
    # in `mobile/lib/data/recommender/menu_builder.dart` and
    # `tools/check/check_step4_parity.py` compares the two number by number,
    # so a change inside the builder is a change to both plus a rebuilt
    # fixture. Thinning the pool beforehand leaves every one of those
    # numbers where it was.
    pool, variety_warnings = thin_out_recent(
        [c.food for c in scored.candidates], recent_food_ids
    )

    builder = MenuBuilder(
        candidates=pool,
        space=space,
        profile=profile,
        exploration_ratio=exploration_ratio,
        nutrient_targets=day_targets,
        per_meal_rules=per_meal,
        ml_scores={
            c.food.id: c.ml_score
            for c in scored.candidates
            if c.ml_score is not None
        },
        rng=random.Random(seed) if seed is not None else random.Random(),
    )
    plan = builder.build(
        plan_date=plan_date,
        target_kcal=targets.kcal,
        target_protein=targets.protein_g,
        target_carb=targets.carb_g,
        target_fat=targets.fat_g,
        only_meals=meal_types,
        kept=kept or None,
    )

    warnings = (
        list(scored.warnings)
        + list(plan.warnings)
        + kept_warnings
        + variety_warnings
    )
    if profile_warning:
        warnings.append(profile_warning)
    pct_sum = sum(targets.macro_pct)
    if abs(pct_sum - 100.0) > 0.5:
        # Not fatal: the grams are still computed from the stored
        # percentages, which is what the user was shown. Reported because
        # the three columns are meant to sum to 100, and a plan built
        # against 90 % of an energy target will look mysteriously light.
        warnings.append(
            f"health_profiles target_*_pct sums to {pct_sum:g}, not 100, for "
            f"user {user_id}: the macro targets are off by that much."
        )

    return PlanResult(
        plan=plan,
        targets=targets,
        stage=scored.stage,
        alpha=round(scored.alpha, 3),
        generation_source=scored.generation_source,
        model_version=scored.model_version,
        feature_version=FEATURE_VERSION,
        n_signals=profile.n_signals,
        n_foods_before_f1=scored.n_foods_before_f1,
        n_foods_after_f1=scored.n_foods_after_f1,
        warnings=tuple(warnings),
    )
