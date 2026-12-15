#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Re-measure every catalogue-dependent figure quoted in `docs/ML_PIPELINE.md`.

Why this file exists
────────────────────
The pipeline document quotes about a dozen measured numbers: how many foods
the `v1` sweetness formula clamped, what the fibre dimension buys, how far a
hard fibre filter empties each dish role, whether the WHO sodium ceiling and
the 25 g fibre floor can hold at once. Every one of them is a statement about
**the catalogue**, and the catalogue grew from 318 to 339 to 771 foods.

Each time it grew, those numbers were edited by hand against whatever could
be reconstructed, and the reconstruction is the problem: the original
experiments were one-off scripts that no longer exist, so "re-measure" meant
"guess what was measured". This file is the measurement, written down. The
next time the catalogue changes, run it and copy the output.

What it does NOT do
───────────────────
It does not write to the database, and it does not edit the document. It
prints. Copying a number into the prose is a decision about what the number
MEANS — whether the conclusion still follows — and that belongs to whoever is
writing the chapter, not to a script. Several figures here changed sign at
771 foods, and a tool that had silently rewritten the prose would have hidden
exactly that.

**The twelve taste profiles are defined HERE, in `taste_profiles`.** The
document's figures came from twelve profiles described only as "deliberately
unrelated to fibre (they like soups and braises)". That is not enough to
reproduce, so this file fixes a definition and the document's numbers are
re-measured against it. The numbers therefore move once, at this commit, for
a reason that is about reproducibility rather than about the catalogue.

Run:
    python tools/data/measure_pipeline_figures.py
    python tools/data/measure_pipeline_figures.py --section sweet
"""

from __future__ import annotations

import argparse
import pathlib
import random
import statistics as st
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent.parent
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(ROOT / "tools"))

import _env  # noqa: E402

from ml.core.db import connect  # noqa: E402
from ml.core.features import (  # noqa: E402
    FeatureSpace,
    Food,
    cosine_similarity,
    load_foods,
)
from ml.steps.menu_builder import MenuBuilder, NutrientTarget  # noqa: E402
from ml.core.rocchio import build_profile, empty_profile  # noqa: E402

#: The day the plans are built for. Fixed, so a rerun gives the same answer.
DAY = __import__("datetime").date(2026, 12, 2)

#: The seed every plan-building measurement uses. Phase 1 draws 30 % of the
#: day as exploration, so without a fixed seed the tables below would move
#: between runs for reasons that have nothing to do with the catalogue.
SEED = 20261202

ROLE_LABEL = {
    "main": "main",
    "side_protein": "side_protein",
    "side_veg": "side_veg",
    "soup": "soup",
}


def foods_with_tag(tag: str) -> set[str]:
    """The ids of the foods carrying one tag.

    A query rather than a field on `Food`: the feature space has no use for
    tags, so `load_foods` never reads them, and the F1 filter joins
    `food_tags` for itself.
    """
    cn = connect(None)
    try:
        with cn.cursor() as cur:
            cur.execute(
                "SELECT ft.food_id FROM food_tags ft JOIN tags t "
                "ON t.id = ft.tag_id WHERE t.name_vi = %s",
                (tag,),
            )
            return {r["food_id"] for r in cur.fetchall()}
    finally:
        cn.close()


def by_name(foods: list[Food]) -> dict[str, Food]:
    return {f.name: f for f in foods}


# ── 1. The sweetness dimension (ML_PIPELINE §2.1) ──────────────────────


def v1_density(f: Food) -> float:
    """`sugar_g / carbs_g`, the formula v1 used, clamped into [0, 1]."""
    if not f.carb:
        return 1.0 if f.sugar else 0.0
    return min(1.0, max(0.0, f.sugar / f.carb))


def section_sweet(foods: list[Food], space: FeatureSpace) -> None:
    print("§2.1  the sweetness dimension — why the denominator is serving weight")
    clamped = [f for f in foods if v1_density(f) >= 1.0]
    pct = 100 * len(clamped) / len(foods)
    print(f"  v1 (sugar/carbs) clamps {len(clamped)} of {len(foods)} foods "
          f"to exactly 1.000 — {pct:.0f} % of the catalogue")
    print("  the first ten, by name:")
    for f in sorted(clamped, key=lambda f: f.name)[:10]:
        print(f"    1.000  {f.name}  ({f.carb:g} g carbohydrate, "
              f"{f.sugar:g} g sugar)")

    mx = max(f.sugar_density for f in foods)
    top = [f.name for f in foods if f.sugar_density == mx]
    at_max = sum(1 for f in foods if f.sugar_density == mx)
    print(f"  v2 (sugar/serving, min-max normalised) puts {at_max} food at "
          f"1.000: {', '.join(top)}")
    print()
    print("  side by side — v1 against v2, normalised:")
    names = ["Nước ép lựu", "Chuối tiêu", "Chuối sứ", "Dưa hấu", "Cơm trắng",
             "Canh hẹ đậu phụ", "Trứng luộc", "Phở gà"]
    index = by_name(foods)
    print(f"    {'dish':20} {'v1':>7} {'v2':>7}")
    for name in names:
        f = index.get(name)
        if f is None:
            print(f"    {name:20}   (not in the catalogue)")
            continue
        print(f"    {name:20} {v1_density(f):7.3f} "
              f"{f.sugar_density / mx:7.3f}")
    print()


# ── 2. What the fibre dimension buys (ML_PIPELINE §2.2) ────────────────


def section_fibre_dimension(foods: list[Food], space: FeatureSpace) -> None:
    print("§2.2  what the fibre dimension buys")
    liked = sorted(foods, key=lambda f: -f.fiber)[:10]
    rest = [f for f in foods if f not in liked]

    fibre_index = space.nutrient_dimension("fiber_g")
    profile = build_profile(space, [(f, "like") for f in liked])

    def mean_fibre_of_top(drop_fibre: bool) -> float:
        weights = list(profile.weights)
        vectors = {f.id: list(space.encode(f)) for f in rest}
        if drop_fibre and fibre_index is not None:
            weights[fibre_index] = 0.0
            for v in vectors.values():
                v[fibre_index] = 0.0
        ranked = sorted(
            rest,
            key=lambda f: -cosine_similarity(weights, vectors[f.id]),
        )
        return st.fmean(f.fiber for f in ranked[:20])

    floor = st.fmean(f.fiber for f in foods)
    ceiling = st.fmean(f.fiber for f in sorted(foods, key=lambda f: -f.fiber)[:20])
    without = mean_fibre_of_top(drop_fibre=True)
    with_dim = mean_fibre_of_top(drop_fibre=False)

    def narrowed(value: float) -> float:
        if ceiling == floor:
            return 0.0
        return 100 * (value - floor) / (ceiling - floor)

    print(f"  {'vector':34} {'mean fibre of top-20':>22} {'narrowed':>10}")
    print(f"  {'whole catalogue (floor)':34} {floor:19.2f} g {'—':>10}")
    print(f"  {'WITHOUT the fibre dimension':34} {without:19.2f} g "
          f"{narrowed(without):9.1f} %")
    print(f"  {'WITH the fibre dimension':34} {with_dim:19.2f} g "
          f"{narrowed(with_dim):9.1f} %")
    print(f"  {'the 20 highest-fibre foods (ceiling)':34} {ceiling:19.2f} g "
          f"{100.0:9.1f} %")
    print()


# ── 3. A hard fibre filter against each role (ML_PIPELINE §2.3) ────────


def section_hard_filter(foods: list[Food], space: FeatureSpace) -> None:
    print("§2.3  a HARD fibre filter, by dish role")
    roles = list(ROLE_LABEL)
    header = f"  {'threshold':16} {'remaining':>9}" + "".join(
        f" {r:>14}" for r in roles)
    print(header)

    def row(label: str, kept: list[Food]) -> None:
        counts = "".join(
            f" {sum(1 for f in kept if f.dish_role == r):>14}" for r in roles)
        print(f"  {label:16} {len(kept):>9}{counts}")

    row("no filter", foods)
    for threshold in (1.0, 2.0, 3.0, 5.0):
        row(f"fiber >= {threshold:g} g",
            [f for f in foods if f.fiber >= threshold])

    tagged = foods_with_tag("Có hải sản")
    seafood = [f for f in foods if f.id in tagged]
    left = [f for f in foods if f.id not in tagged]
    empty = [r for r in roles if not any(f.dish_role == r for f in left)]
    print()
    print(f"  for comparison, a seafood allergy excludes {len(seafood)} of "
          f"{len(foods)} foods, leaving {len(left)}")
    print(f"  roles emptied by it: {', '.join(empty) if empty else 'none'}")
    print()


# ── 4. Is the 25 g fibre floor reachable at all (ML_PIPELINE §2.4) ─────


def section_feasible(foods: list[Food], space: FeatureSpace) -> None:
    print("§2.4  is a 25 g/day fibre floor reachable with this catalogue")
    #: 14 servings is the day `MEAL_STRUCTURE` describes when every optional
    #: slot is filled, which is the most fibre a day can carry.
    n = 14
    best = sorted(foods, key=lambda f: -f.fiber)[:n]
    total = sum(f.fiber for f in best)
    mean_day = st.fmean(f.fiber for f in foods) * n
    print(f"  a {n}-serving day of the highest-fibre foods  "
          f"{total:6.1f} g  ({100 * total / 25:.0f} % of target)")
    print(f"  a {n}-serving day of catalogue-average foods   "
          f"{mean_day:6.1f} g  ({100 * mean_day / 25:.0f} %)")
    print(f"  the WHO target                                "
          f"{25.0:6.1f} g")
    for threshold in (3.0, 5.0):
        k = sum(1 for f in foods if f.fiber >= threshold)
        print(f"  foods at >= {threshold:g} g, for phase 5 to reach for: {k}")
    print()


# ── 5. The twelve taste profiles, and the plans they get ───────────────


def taste_profiles(foods: list[Food], space: FeatureSpace) -> list[tuple]:
    """Twelve simulated people who like **soups and braises**, not fibre.

    Fixed here because the document's figures came from twelve profiles that
    were never written down. Each profile likes six dishes drawn from the
    soup/braise end of the catalogue and dislikes six drawn from the rest, so
    `p_u` leans the way the document says it does while staying unrelated to
    fibre.

    The draw is seeded per person, so profile 7 is the same person on every
    run and across catalogue changes, as far as the catalogue allows.
    """
    liked_pool = [
        f for f in foods
        if f.dish_role == "soup" or f.category in ("Món canh", "Món kho",
                                                   "Món nước")
    ]
    other_pool = [f for f in foods if f not in liked_pool]
    out = []
    for i in range(12):
        rng = random.Random(SEED + i)
        likes = rng.sample(liked_pool, min(6, len(liked_pool)))
        dislikes = rng.sample(other_pool, min(6, len(other_pool)))
        swipes = [(f, "like") for f in likes] + [(f, "dislike") for f in dislikes]
        out.append((f"P{i + 1:02d}", build_profile(space, swipes)))
    return out


def build_day(
    foods: list[Food],
    space: FeatureSpace,
    profile,
    targets: list[NutrientTarget],
    kcal: float = 2000.0,
):
    builder = MenuBuilder(
        candidates=foods,
        space=space,
        profile=profile,
        nutrient_targets=targets,
        rng=random.Random(SEED),
    )
    return builder.build(
        plan_date=DAY,
        target_kcal=kcal,
        target_protein=kcal * 0.20 / 4,
        target_carb=kcal * 0.50 / 4,
        target_fat=kcal * 0.30 / 9,
    )


def section_constraints(foods: list[Food], space: FeatureSpace) -> None:
    print("§7.0  day-level nutrient constraints over the twelve profiles")
    people = taste_profiles(foods, space)
    sodium = NutrientTarget.at_most("sodium_mg", 2000.0, "Tăng huyết áp")
    fibre = NutrientTarget.at_least("fiber_g", 25.0, "WHO 2023")
    protein = NutrientTarget.at_most("protein_g", 48.0, "KDIGO")

    rows = [
        ("none", []),
        ("sodium <= 2000", [sodium]),
        ("fiber >= 25", [fibre]),
        ("both at once", [sodium, fibre]),
        ("protein <= 48 + sodium", [protein, sodium]),
    ]
    base = [build_day(foods, space, p, []) for _, p in people]

    def moved(plan, b) -> int:
        was = sorted(i.food.id for i in b.items)
        now = sorted(i.food.id for i in plan.items)
        return max(len(was), len(now)) - len(set(was) & set(now))

    print(f"  {'constraints':24} {'sodium':>9} {'fiber':>8} {'protein':>9} "
          f"{'met':>6} {'moved':>7} {'taste':>8}")
    for label, targets in rows:
        plans = [build_day(foods, space, p, targets) for _, p in people]
        na = st.fmean(pl.total_of("sodium_mg") for pl in plans)
        fi = st.fmean(pl.total_of("fiber_g") for pl in plans)
        pr = st.fmean(pl.total_of("protein_g") for pl in plans)
        # With no target there is nothing to satisfy, so a count here would
        # read as 12/12 success for the row that is the control.
        met = ("—" if not targets
               else f"{sum(1 for pl in plans if not pl.nutrient_violations)}/12")
        taste = st.fmean(
            st.fmean([i.score for i in pl.items]) for pl in plans
        )
        swaps = st.fmean(moved(pl, b) for pl, b in zip(plans, base))
        print(f"  {label:24} {na:7.0f}mg {fi:6.1f}g {pr:7.0f}g "
              f"{met:>6} {swaps:7.1f} {taste:8.4f}")
    print()


def section_goal_placement(foods: list[Food], space: FeatureSpace) -> None:
    print("§2.5  where to put a self-declared fibre goal")
    people = taste_profiles(foods, space)
    fibre = NutrientTarget.at_least("fiber_g", 25.0, "WHO 2023")

    def nudged(profile):
        """`p_u` with the fibre dimension pushed up, as §2.5 describes."""
        i = space.nutrient_dimension("fiber_g")
        if i is None:
            return profile
        w = list(profile.weights)
        w[i] = max(w[i], 0.0) + 0.5
        return type(profile)(tuple(w), profile.sum_abs_weight,
                             profile.n_signals)

    #: The plans the twelve get with no goal anywhere. Every other row is
    #: compared against these, serving by serving, to say how far the goal
    #: moved the day away from what taste alone would have chosen.
    baseline = [build_day(foods, space, p, []) for _, p in people]

    def servings_changed(plan, base) -> int:
        """How many of the day's servings differ from the no-goal plan.

        `MenuBuilder` does not count its own swaps, and instrumenting it for
        one table would put measurement code in the builder. This is the
        quantity the table actually argues about anyway: how much the plan
        had to be dragged off the dishes taste alone would have picked.
        """
        was = sorted(i.food.id for i in base.items)
        now = sorted(i.food.id for i in plan.items)
        kept = len(set(was) & set(now))
        return max(len(was), len(now)) - kept

    rows = [
        ("nowhere", False, []),
        ("in p_u only", True, []),
        ("in Step 4 only", False, [fibre]),
        ("both", True, [fibre]),
    ]
    print(f"  {'goal placed':20} {'fiber/day':>11} {'met':>6} "
          f"{'servings moved':>15} {'taste':>8}")
    for label, nudge, targets in rows:
        plans = [
            build_day(foods, space, nudged(p) if nudge else p, targets)
            for _, p in people
        ]
        fi = st.fmean(pl.total_of("fiber_g") for pl in plans)
        met = sum(1 for pl in plans if pl.total_of("fiber_g") >= 25.0)
        moved = st.fmean(
            servings_changed(pl, b) for pl, b in zip(plans, baseline)
        )
        taste = st.fmean(
            st.fmean([i.score for i in pl.items]) for pl in plans
        )
        print(f"  {label:20} {fi:8.1f} g {100 * fi / 25:3.0f}% {met:4}/12 "
              f"{moved:15.1f} {taste:8.4f}")
    print()


# ── 6. Coverage figures quoted in prose ────────────────────────────────


def section_coverage(foods: list[Food], space: FeatureSpace) -> None:
    print("§7.0.2 and §8  coverage figures quoted in the prose")
    cn = connect(None)
    try:
        with cn.cursor() as cur:
            cur.execute("SELECT COUNT(*) c FROM food_nutrition "
                        "WHERE purine_mg IS NOT NULL")
            purine = cur.fetchone()["c"]
            cur.execute("SELECT COUNT(*) c FROM foods")
            total = cur.fetchone()["c"]
            cur.execute("SELECT COUNT(*) c FROM foods WHERE spice_level > 0")
            spicy = cur.fetchone()["c"]
            cur.execute("SELECT COUNT(*) c FROM foods "
                        "WHERE popularity_score = 0")
            zero_pop = cur.fetchone()["c"]
    finally:
        cn.close()
    high_purine = len(foods_with_tag("Giàu purin"))
    print(f"  purine published for          {purine}/{total} foods "
          f"({100 * purine / total:.0f} %)")
    print(f"  carrying the 'Giàu purin' tag {high_purine} foods")
    print(f"  spice level above 0           {spicy}/{total} foods")
    print(f"  popularity_score = 0          {zero_pop}/{total} foods")
    print()


def section_kdigo(foods: list[Food], space: FeatureSpace) -> None:
    """§7.0.1 — the KDIGO protein ceiling: the hard floor, then the search."""
    print("§7.0.1  the KDIGO 48 g protein ceiling")
    #: The servings `MEAL_STRUCTURE` asks for across a day, by role. The
    #: floor is what the day weighs when every one of them is filled with
    #: the lightest food of that role, so no plan can come in under it.
    per_role = {"main": 3, "side_protein": 2, "side_veg": 3, "soup": 2,
                "snack": 1, "dessert": 2, "drink": 1}
    floor = 0.0
    print(f"  {'role':14} {'servings':>8} {'min protein':>12}  lightest dish")
    for role, n in per_role.items():
        pool = [f for f in foods if f.dish_role == role]
        if not pool:
            print(f"  {role:14} {n:>8}      (no food in this role)")
            continue
        lightest = min(pool, key=lambda f: f.protein)
        floor += n * lightest.protein
        print(f"  {role:14} {n:>8} {n * lightest.protein:10.1f} g  "
              f"{lightest.name} {lightest.protein:g} g")
    print(f"  {'FLOOR':14} {'':>8} {floor:10.1f} g")
    print(f"  the KDIGO ceiling for a 60 kg person is 48 g — "
          f"{'reachable' if floor <= 48 else 'BELOW the floor, impossible'}")
    print()

    people = taste_profiles(foods, space)
    protein = NutrientTarget.at_most("protein_g", 48.0, "KDIGO")
    sodium = NutrientTarget.at_most("sodium_mg", 2000.0, "Tăng huyết áp")
    base = [build_day(foods, space, p, []) for _, p in people]
    print(f"  {'repair rounds':14} {'protein':>9} {'sodium':>9} {'met':>6} "
          f"{'moved':>7}")
    for rounds in (12, 20, 30, 50):
        plans = []
        for _, p in people:
            b = MenuBuilder(
                candidates=foods, space=space, profile=p,
                nutrient_targets=[protein, sodium],
                nutrient_repair_rounds=rounds,
                rng=random.Random(SEED),
            )
            plans.append(b.build(
                plan_date=DAY, target_kcal=2000.0,
                target_protein=100.0, target_carb=250.0, target_fat=66.7,
            ))
        pr = st.fmean(pl.total_of("protein_g") for pl in plans)
        na = st.fmean(pl.total_of("sodium_mg") for pl in plans)
        met = sum(1 for pl in plans if not pl.nutrient_violations)
        moved = st.fmean(
            max(len(a.items), len(b2.items))
            - len({i.food.id for i in a.items} & {i.food.id for i in b2.items})
            for a, b2 in zip(plans, base)
        )
        print(f"  {rounds:14} {pr:7.0f} g {na:7.0f}mg {met:4}/12 {moved:7.1f}")
    print()


SECTIONS = {
    "sweet": section_sweet,
    "fibre": section_fibre_dimension,
    "filter": section_hard_filter,
    "feasible": section_feasible,
    "goal": section_goal_placement,
    "constraints": section_constraints,
    "kdigo": section_kdigo,
    "coverage": section_coverage,
}


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--section", choices=sorted(SECTIONS),
        help="run one section instead of all of them",
    )
    args = parser.parse_args(argv)

    _env.load_env()
    _env.use_utf8()

    cn = connect(None)
    try:
        foods, report = load_foods(cn)
    finally:
        cn.close()
    space = FeatureSpace.from_foods(foods)

    print(f"{len(foods)} foods · {space.length}-dimensional vector · "
          f"seed {SEED}")
    print(f"imputed: {report.imputed}")
    print("=" * 72)
    print()
    for name, fn in SECTIONS.items():
        if args.section and name != args.section:
            continue
        fn(foods, space)
    print("=" * 72)
    print("Nothing was written. Copy a figure into `docs/ML_PIPELINE.md` only "
          "after checking the conclusion beside it still follows.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
