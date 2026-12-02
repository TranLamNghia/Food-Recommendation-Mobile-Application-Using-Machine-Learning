#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Draft dish recipes from published web recipes, for a person to review.

Composing a dish needs a recipe: ingredients with grams, mapped to codes in
the Vietnamese Food Composition Table 2007. Writing those by hand is the slow
part of growing the catalogue. Recipe sites already publish the ingredient
list with quantities, as schema.org `Recipe` JSON-LD, so this tool reads that
and does the mechanical part:

    1. search the site for a dish name and pick the matching recipe page
    2. read `recipeIngredient` lines such as "Thịt ba chỉ 300 gr"
    3. turn each quantity into grams (weight, volume, spoons, counted units)
    4. map each ingredient name to an FCT code via `ingredient_aliases.json`
       plus every label already used in `data/foods/recipes/*.json`
    5. scale the whole recipe to one serving
    6. derive the allergen, vegetarian and high-purine tags from the codes
    7. compose it with `compose_dishes.compose`, the same code the real
       pipeline uses, and record kcal and warnings

The result is a **draft**, never a finished recipe. Each one carries a
`_review` block: `issues` are the problems that stop it from being promoted
(an ingredient with no code, a quantity with no grams), `notes` are what a
reviewer should know (an approximate mapping, a capped frying oil). The
source lines are kept next to the mapped ingredients so a reviewer can check
one against the other without opening the page.

Why scale to a serving instead of dividing by the page's `recipeYield`: on
the site that field is often wrong (one serving for 2.5 kg of meat). The
yield is used only when it gives a plausible serving; otherwise the recipe is
scaled to the median serving weight of the same group and role in the
existing catalogue, so new dishes are sized like the old ones.

Only Điện máy XANH (`dienmayxanh.com/vao-bep`) is read for now: its pages
carry clean JSON-LD and robots.txt allows the recipe section. Pages are
cached on disk, and requests are spaced out, so a re-run after editing the
alias file costs no network at all.

Run:
    python tools/scrape_recipes.py draft dishes.csv            # search, draft
    python tools/scrape_recipes.py draft dishes.csv --limit 10
    python tools/scrape_recipes.py draft --name "Bò kho" --file mon_kho \\
        --role side_protein --url https://www.dienmayxanh.com/vao-bep/...
    python tools/scrape_recipes.py promote                     # approved only
    python tools/scrape_recipes.py promote --include-clean     # + no issues

`dishes.csv` needs the columns `name`, `suggested_file` (or `file`) and
`dish_role`; `query`, `url` and `target_g` are optional per row.

Drafts are written to `data/foods/recipes/drafts/<file>.json`. A reviewer
edits a draft and sets `"approved": true` inside its `_review`; re-running
`draft` never overwrites an approved draft. `promote` appends approved
drafts to `data/foods/recipes/<file>.json` without the `_review` block, and
the usual `compose_dishes.py --write` then turns them into CSV rows.

Note on language: code and output are English; ingredient names, tags and
the alias file stay Vietnamese because they are data.
"""

from __future__ import annotations

import argparse
import csv
import hashlib
import html
import json
import re
import statistics
import sys
import time
import unicodedata
import urllib.error
import urllib.parse
import urllib.request
from collections import Counter, defaultdict
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import compose_dishes as cd  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
RECIPES_DIR = ROOT / "data" / "foods" / "recipes"
DRAFTS_DIR = RECIPES_DIR / "drafts"
FOODS_DIR = ROOT / "data" / "foods"
ALIASES_PATH = ROOT / "data" / "reference" / "ingredient_aliases.json"
CACHE_DIR = ROOT / ".cache" / "recipes"

SITE = "https://www.dienmayxanh.com"
SEARCH_URL = SITE + "/vao-bep/tag-vao-bep?key={query}"
# A generic client name: no personal or project details go to the site.
USER_AGENT = "Mozilla/5.0 (compatible; recipe-research-script/0.1)"
REQUEST_GAP_S = 2.0

# Grams per unit for units that do not depend on the ingredient. Volumes are
# taken at the density of water: the error for oil (0.92) or syrup (1.3) is
# small next to the error in "1 muỗng canh" itself.
UNIT_GRAMS = {
    "g": 1, "gr": 1, "gram": 1, "gam": 1, "grams": 1,
    "kg": 1000, "ký": 1000, "kí": 1000, "kilogram": 1000,
    "mg": 0.001,
    "ml": 1, "l": 1000, "lít": 1000, "lit": 1000,
    "muỗng canh": 15, "thìa canh": 15, "muỗng lớn": 15, "tbsp": 15,
    "muỗng cà phê": 5, "thìa cà phê": 5, "muỗng nhỏ": 5, "tsp": 5,
    "muỗng": 10, "thìa": 10,
    "chén": 200, "bát": 200, "ly": 250, "cốc": 250, "tách": 200,
    "lon": 330,
}

# "1 ít", "1 chút": the page gives no amount. A small fixed weight for the
# whole recipe, by FCT group, is closer to the truth than zero — and every
# use is listed in the draft's notes.
PINCH_UNITS = {"ít", "chút", "nhúm", "tí", "vừa đủ", "tùy thích", "tuỳ thích"}
PINCH_GRAMS_BY_GROUP = {"3": 3, "4": 10, "5": 10, "6": 5, "12": 3, "13": 3}

# "Gia vị thông dụng" (everyday seasoning: salt, sugar, stock powder, MSG,
# pepper) has no amount and no single code. Leaving it out undercounts
# sodium, and an undercount is the dangerous direction for the hypertension
# rule — the dish would look safer than it is. Salt stands in for it, at a
# level close to the other dishes of the catalogue.
EVERYDAY_SEASONING = ("gia vị thông dụng", "gia vị", "gia vị cơ bản", "gia vị nêm")
EVERYDAY_SALT_G_PER_SERVING = 1.5

# Raw rice, dry beans and dry noodles roughly double or triple in weight when
# cooked. The serving target is a weight on the plate, so the dry weight is
# multiplied by these factors when the plate weight is estimated. The grams
# written to the recipe stay the real dry grams.
HYDRATION_BY_CODE = {
    "1001": 2.0, "1002": 2.0, "1003": 2.5, "1004": 2.5, "1005": 2.5,
    "1016": 2.0, "1017": 2.0, "1018": 2.0, "1019": 2.0, "1022": 2.5,
    "2015": 3.0, "2020": 2.0, "2021": 2.0, "2026": 3.0,
    "3003": 2.5, "3004": 2.5, "3005": 2.5, "3006": 2.5, "3007": 2.5,
    "3008": 2.5, "3010": 2.5, "4041": 2.5, "4051": 5.0, "4067": 5.0,
    "4121": 5.0, "4122": 5.0,
}

# Dishes cooked in far more liquid than plain rice. Congee is roughly one
# part rice to eight parts water on the plate.
HYDRATION_BY_DISH_PREFIX = {
    "cháo": {"1001": 8.0, "1002": 8.0, "1003": 8.0, "1004": 8.0, "1005": 8.0},
    "súp": {"1004": 8.0, "2020": 8.0},
}

# Cooking liquids that boil away or soak into the grain (coconut water in a
# braise, in sticky rice). They keep their nutrition in the recipe but do not
# count toward the plate weight used for scaling, or the dish would be
# diluted into too many servings. Drinks and desserts (chè, jelly) are the
# exception: there the liquid is the dish.
COOKING_LIQUIDS = {"14006"}
# In a braise (kho) the liquid reduces to about a third; the rest is steam,
# not food on the plate. Elsewhere (sticky rice, batter) it is absorbed.
LIQUID_KEPT_BY_FILE = {"mon_kho": 0.3}

# Water and ice poured into a drink or a dessert (ignored aliases, so no
# nutrients) still count toward the volume when the recipe is split into
# servings, and are kept per serving as the recipe's "water_g".
DRINK_WATER = {"nước", "nước lọc", "nước sôi", "nước nóng", "nước ấm", "nước đun sôi",
               "nước lạnh", "nước đá", "đá", "đá viên", "đá bào"}
WATER_IS_EATEN = {"do_uong", "trang_mieng"}

# The page's yield is trusted when it gives a plate within this share of the
# catalogue's usual serving; outside it the recipe is rescaled.
YIELD_OK = (0.7, 1.4)

# Fallback serving weights by role, used when a group has no dishes yet.
TARGET_BY_ROLE = {
    "main": 300, "side_protein": 140, "side_veg": 200, "soup": 200,
    "snack": 200, "dessert": 180, "drink": 220,
}

# Plausible kcal per serving by role. Outside the range the draft gets an
# issue: usually a wrong yield, a missed ingredient or a unit read wrongly.
KCAL_RANGE = {
    "main": (250, 900), "side_protein": (90, 550), "side_veg": (25, 350),
    "soup": (20, 350), "snack": (80, 650), "dessert": (60, 550),
    "drink": (20, 400),
}

# Frying oil: the recipe lists the oil in the pan, not the oil in the food.
# Oil above this share of the other ingredients is capped to it.
OIL_CODES = {"6002", "6003", "6004", "6006", "6007", "6008", "6009",
             "6010", "6011", "6012", "6013", "6014"}
OIL_MAX_SHARE = 0.12

# Words that say the weight is already the edible part, so the FCT refuse
# percentage must not be taken off again.
ALREADY_EDIBLE = ("phi lê", "fillet", "bóc vỏ", "lột vỏ", "đã làm sạch",
                  "đã sơ chế", "nõn", "xay", "băm", "bột", "nạo", "cắt sẵn")

# Slugs of pages that are articles, not single recipes.
NOT_A_RECIPE = ("nguyen-lieu", "meo-", "la-gi", "cac-loai", "tong-hop",
                "top-", "-mon-ngon", "cam-nang", "an-gi")

VEGETARIAN_TAGS = ("Món chay", "Món thuần chay")


# --------------------------------------------------------------------------
# Text helpers
# --------------------------------------------------------------------------

def nfc(text: str) -> str:
    return unicodedata.normalize("NFC", text)


def strip_accents(text: str) -> str:
    text = unicodedata.normalize("NFD", text.lower())
    text = "".join(c for c in text if unicodedata.category(c) != "Mn")
    return text.replace("đ", "d")


def words(text: str) -> list[str]:
    return re.findall(r"[0-9a-zà-ỹđ]+", nfc(text.lower()))


def clean_name(name: str) -> str:
    name = re.sub(r"\([^)]*\)", " ", name)
    name = re.sub(r"[,:;*]+", " ", name)
    return " ".join(nfc(name.lower()).split())


# --------------------------------------------------------------------------
# Fetching
# --------------------------------------------------------------------------

LD_JSON_RE = re.compile(r'<script[^>]*application/ld\+json[^>]*>.*?</script>', re.S)
RECIPE_LINK_RE = re.compile(r'href="/vao-bep/[a-z0-9-]+-\d{4,}"')


def slim(page: str) -> str:
    """The parts of a page the tool reads: the title, the JSON-LD blocks and
    the links to other recipes. A page of the site is ~850 KB of which these
    are a few KB, so the cache stays small enough to keep."""
    title = re.search(r"<title>.*?</title>", page, re.S)
    links = list(dict.fromkeys(RECIPE_LINK_RE.findall(page)))
    return "\n".join([title.group(0) if title else "",
                      *LD_JSON_RE.findall(page),
                      *(f"<a {link}></a>" for link in links)])


class Fetcher:
    """A polite, caching HTTP client. A cached page costs no request."""

    def __init__(self, offline: bool = False) -> None:
        self.offline = offline
        self.last = 0.0
        self.requests = 0
        CACHE_DIR.mkdir(parents=True, exist_ok=True)

    def get(self, url: str) -> str | None:
        key = hashlib.sha1(url.encode("utf-8")).hexdigest()
        path = CACHE_DIR / f"{key}.html"
        if path.exists():
            return path.read_text(encoding="utf-8")
        if self.offline:
            return None

        wait = REQUEST_GAP_S - (time.time() - self.last)
        if wait > 0:
            time.sleep(wait)
        request = urllib.request.Request(url, headers={"User-Agent": USER_AGENT})
        for attempt in range(3):
            try:
                with urllib.request.urlopen(request, timeout=40) as response:
                    body = response.read().decode("utf-8", "replace")
                break
            except urllib.error.HTTPError as exc:
                if exc.code in (429, 503) and attempt < 2:
                    time.sleep(int(exc.headers.get("Retry-After") or 10))
                    continue
                print(f"  ! HTTP {exc.code} for {url}")
                return None
            except (urllib.error.URLError, TimeoutError) as exc:
                print(f"  ! {exc} for {url}")
                return None
        self.last = time.time()
        self.requests += 1
        body = slim(body)
        path.write_text(body, encoding="utf-8")
        return body


def recipe_json_ld(page: str) -> dict | None:
    """The schema.org Recipe object on a page, or None."""
    for match in re.finditer(
        r'<script[^>]*application/ld\+json[^>]*>(.*?)</script>', page, re.S
    ):
        try:
            data = json.loads(match.group(1).strip())
        except json.JSONDecodeError:
            continue
        for item in data if isinstance(data, list) else [data]:
            if isinstance(item, dict) and item.get("@type") == "Recipe":
                return item
    return None


def slug_words(url: str) -> list[str]:
    slug = url.rstrip("/").rsplit("/", 1)[-1]
    slug = re.sub(r"-\d{4,}$", "", slug)
    return slug.split("-")


def score_link(query: str, url: str) -> tuple[float, bool]:
    """(score, covers every query word) for a search result URL."""
    wanted = strip_accents(query).split()
    have = slug_words(url)
    covered = sum(1 for w in wanted if w in have) / len(wanted)
    phrase = "-".join(wanted) in "-".join(have)
    score = covered + (0.3 if phrase else 0)
    # A vegetarian version is a different dish unless it was asked for.
    if "chay" in have and "chay" not in wanted:
        score -= 0.6
    # Shorter slugs are closer to the plain dish ("cach-nau-bo-kho" over
    # "cach-nau-bo-kho-bang-goi-gia-vi...").
    score -= 0.01 * max(0, len(have) - len(wanted) - 2)
    return score, covered == 1


TITLE_PREFIX_RE = re.compile(
    r"^(?:\d+\s+)?(?:cách|bí quyết|công thức|hướng dẫn)?\s*"
    r"(?:tự làm|làm|nấu|pha|chế biến|thực hiện|tráng|đổ)?\s*(?:món\s+)?",
)
MULTI_VERSION_RE = re.compile(r"^\s*\d+\s+(?:cách|công thức|món)")


def title_fit(query: str, title: str) -> tuple[int, bool]:
    """How well a page title names the dish, with diacritics kept.

    2: after "Cách làm ..." the title starts with the dish name
    1: every word of the dish name is in the title
    0: neither — "cánh gà" for "canh gà", "nước mắm ăn bún thịt nướng"
       for "bún thịt nướng"
    The second value says the page carries several versions ("2 cách ...").
    """
    title = " ".join(nfc(html.unescape(title).lower()).split())
    wanted = " ".join(words(query))
    rest = " ".join(words(TITLE_PREFIX_RE.sub("", title, count=1)))
    multi = bool(MULTI_VERSION_RE.match(title))
    # A vegetarian version is a different dish unless it was asked for.
    if "chay" in words(title) and "chay" not in wanted.split():
        return 0, multi
    if rest.startswith(wanted):
        return 2, multi
    if set(wanted.split()) <= set(words(title)):
        return 1, multi
    return 0, multi


def find_recipe(fetcher: Fetcher, query: str) -> tuple[str | None, dict | None, list[str]]:
    """Search the site; return (url, recipe JSON-LD, issues).

    Search results are ranked on the URL slug, which has no diacritics, so
    the title of each candidate page is then checked with diacritics: the
    slug cannot tell "canh" (soup) from "cánh" (wing).
    """
    # The site's search wants the words as one phrase of a title: "canh cua
    # mồng tơi" finds nothing although "canh cua mồng tơi mướp" exists. So
    # when nothing fits, search again with the last word dropped, down to two
    # words. Ranking and the title check below still use the full name, so a
    # broader search cannot pick a different dish.
    links: list[str] = []
    terms = query.split()
    for size in range(len(terms), min(2, len(terms)) - 1, -1):
        page = fetcher.get(SEARCH_URL.format(query=urllib.parse.quote(" ".join(terms[:size]))))
        if page is None:
            if not links:
                return None, None, ["search page could not be fetched"]
            break
        found = [SITE + href for href in
                 re.findall(r'href="(/vao-bep/[a-z0-9-]+-\d{4,})"', page)]
        links = list(dict.fromkeys(
            links + [u for u in found if not any(bad in u for bad in NOT_A_RECIPE)]))
        if any(s >= 0.6 and full for s, full in (score_link(query, u) for u in links)):
            break
    if not links:
        return None, None, [f"no search result for '{query}'"]

    ranked = sorted(
        enumerate(links),
        key=lambda pair: (-score_link(query, pair[1])[0], pair[0]),
    )
    best: tuple | None = None
    for _, url in ranked[:6]:
        if score_link(query, url)[0] < 0.6:
            break
        recipe_page = fetcher.get(url)
        recipe = recipe_json_ld(recipe_page) if recipe_page else None
        if not (recipe and recipe.get("recipeIngredient")):
            continue
        fit, multi = title_fit(query, recipe.get("name", ""))
        if fit == 0:
            continue
        rank = (fit, not multi)
        if best is None or rank > best[0]:
            best = (rank, url, recipe)
        if rank == (2, True):
            break
    if best is None:
        return None, None, [f"no recipe page matched '{query}'"]

    (fit, single), url, recipe = best
    issues = []
    if fit < 2:
        issues.append(f"weak match: the page is "
                      f"'{html.unescape(recipe.get('name', ''))}'")
    if not single:
        issues.append("the page title says it has several versions; the "
                      "ingredient list may mix them — check against the page")
    return url, recipe, issues


# --------------------------------------------------------------------------
# Ingredient lines
# --------------------------------------------------------------------------

LINE_RE = re.compile(
    r"^(?P<name>.*?\S)\s+"
    r"(?P<qty>\d+(?:[.,]\d+)?(?:\s*/\s*\d+)?(?:\s*-\s*\d+(?:[.,]\d+)?)?|nửa|một|vài)"
    r"\s*(?P<unit>[^\d]*)$"
)


def parse_qty(text: str) -> float:
    text = text.replace(",", ".").replace(" ", "")
    if text == "nửa":
        return 0.5
    if text in ("một",):
        return 1
    if text == "vài":
        return 3
    if "-" in text:
        low, high = text.split("-", 1)
        return (parse_qty(low) + parse_qty(high)) / 2
    if "/" in text:
        top, bottom = text.split("/", 1)
        return float(top) / float(bottom)
    return float(text)


def parse_line(line: str) -> list[dict]:
    """'Hành tím/ Tỏi 1 ít' -> one entry per name, quantity shared out."""
    line = " ".join(html.unescape(line).split())
    match = LINE_RE.match(line)
    if match:
        names = match.group("name")
        qty = parse_qty(match.group("qty"))
        unit = " ".join(match.group("unit").lower().strip(" .").split())
    else:
        names, qty, unit = line, None, ""

    parts = [p for p in re.split(r"\s*/\s*", names) if p.strip()]
    share = qty / len(parts) if qty is not None and unit not in PINCH_UNITS else qty
    return [{"raw": line, "name": clean_name(p), "qty": share, "unit": unit}
            for p in parts]


def cut_variants(lines: list[str]) -> tuple[list[str], bool]:
    """Keep the first version when a page lists two recipes back to back.

    Detected when one of the first two main ingredients appears again later:
    seasonings repeat across the parts of one dish (a marinade, a sauce),
    main ingredients do not.
    """
    seasonings = ("muối", "đường", "nước mắm", "dầu", "tiêu", "hạt nêm",
                  "bột ngọt", "gia vị", "nước", "tỏi", "hành", "ớt", "mỡ")
    heads = [clean_name(LINE_RE.match(l).group("name")) if LINE_RE.match(l)
             else clean_name(l) for l in lines]
    firsts = [h for h in heads[:2] if not h.startswith(seasonings)]
    for i in range(2, len(heads)):
        if heads[i] in firsts:
            return lines[:i], True
    return lines, False


# --------------------------------------------------------------------------
# Mapping names to codes
# --------------------------------------------------------------------------

def load_aliases() -> dict[str, dict]:
    """Labels already used in the recipes, overlaid by the alias file."""
    seen: dict[str, Counter] = defaultdict(Counter)
    for path in RECIPES_DIR.glob("*.json"):
        for recipe in json.loads(path.read_text(encoding="utf-8")):
            for item in recipe["ingredients"]:
                seen[clean_name(item["label"])][str(item["code"])] += 1
    aliases = {label: {"code": codes.most_common(1)[0][0]}
               for label, codes in seen.items()
               # Compound labels such as "mắm tôm và nước mắm" describe a
               # recipe decision, not a name that appears on a page.
               if " và " not in label}

    data = json.loads(ALIASES_PATH.read_text(encoding="utf-8"))
    for key, entry in data["aliases"].items():
        aliases[clean_name(key)] = entry
    return aliases


def _find_in_order(needle: list[str], hay: list[str]) -> tuple[int, int] | None:
    """(start, span) of needle's words appearing in order in hay, or None."""
    start, pos = None, 0
    for word in needle:
        try:
            pos = hay.index(word, pos)
        except ValueError:
            return None
        start = pos if start is None else start
        pos += 1
    return start, pos - start


def match_alias(name: str, aliases: dict[str, dict]) -> tuple[str | None, dict | None]:
    """The alias with the most words found, in order, in the name.

    Words may be apart, so "thịt nạm sườn bò" finds "nạm bò" (two words)
    rather than "sườn" (one, and pork). Among equally long aliases the one
    whose words sit together wins, then the one nearest the start of the
    name: "thịt ba chỉ thái lát" is pork belly, "nước cốt chanh" is lemon,
    not water.
    """
    if name in aliases:
        return name, aliases[name]
    tokens = name.split()
    token_set = set(tokens)
    best: tuple | None = None
    for key, entry in aliases.items():
        key_words = key.split()
        if not set(key_words) <= token_set:
            continue
        found = _find_in_order(key_words, tokens)
        if found is None:
            continue
        start, span = found
        rank = (len(key_words), span == len(key_words), -start)
        if best is None or rank > best[0]:
            best = (rank, key, entry)
    if best is None:
        return None, None
    return best[1], best[2]


def to_grams(item: dict, alias: dict | None) -> float | None:
    """Raw grams for one parsed line, before scaling. None if unknown."""
    qty, unit = item["qty"], item["unit"]
    if qty is None:
        return None
    units = (alias or {}).get("units", {})
    if unit in units:
        return qty * units[unit]
    if unit in UNIT_GRAMS:
        return qty * UNIT_GRAMS[unit]
    # "300 gr thịt" style leftovers: a unit that starts with a known one.
    for known in sorted(UNIT_GRAMS, key=len, reverse=True):
        if unit.startswith(known + " "):
            return qty * UNIT_GRAMS[known]
    return None


# --------------------------------------------------------------------------
# Building one draft
# --------------------------------------------------------------------------

def hydration_for(dish_name: str) -> dict[str, float]:
    hydration = dict(HYDRATION_BY_CODE)
    for prefix, factors in HYDRATION_BY_DISH_PREFIX.items():
        if nfc(dish_name.lower()).startswith(prefix):
            hydration.update(factors)
    return hydration


def plate_weight(items: list[dict], dish_name: str, file_stem: str,
                 water_g: float = 0) -> float:
    """Weight on the plate: dry rice, beans and flour counted as cooked,
    cooking liquids left out (except in drinks and desserts).

    With `water_g` (a drink or a chè) the water is known, and it already
    holds what the beans soaked up: the plate is the ingredients as weighed
    plus that water, without the hydration factors on top.
    """
    if water_g:
        return sum(float(i["g"]) for i in items) + water_g
    hydration = hydration_for(dish_name)
    liquids = set() if file_stem in WATER_IS_EATEN else COOKING_LIQUIDS
    return sum(float(i["g"]) * hydration.get(str(i["code"]), 1)
               for i in items if str(i["code"]) not in liquids)


def serving_targets() -> dict[tuple[str, str], float]:
    """Median plate weight per (recipe file, role) in the current recipes.

    Measured the same way as a new recipe's plate (cooked weight), not as
    serving_size_g, which counts rice dry: "Cơm trắng" is 80 g of rice but a
    200 g bowl. Comparing a cooked plate with a dry target would cut every
    rice dish to half a portion.
    """
    sizes: dict[tuple[str, str], list[float]] = defaultdict(list)
    for path in RECIPES_DIR.glob("*.json"):
        for recipe in json.loads(path.read_text(encoding="utf-8")):
            weight = plate_weight(recipe["ingredients"], recipe["name"], path.stem,
                                  recipe.get("water_g", 0))
            if weight:
                sizes[(path.stem, recipe["dish_role"])].append(weight)
    return {k: statistics.median(v) for k, v in sizes.items()}


def category_for(file_stem: str) -> str:
    """The category string the existing recipes of that file use."""
    path = RECIPES_DIR / f"{file_stem}.json"
    if not path.exists():
        sys.exit(f"unknown recipe file '{file_stem}' (no {path.name})")
    recipes = json.loads(path.read_text(encoding="utf-8"))
    return Counter(r["category"] for r in recipes).most_common(1)[0][0]


def derive_tags(ingredients: list[dict]) -> list[str]:
    codes = [str(i["code"]) for i in ingredients]
    tags: set[str] = set()
    for code in codes:
        tags |= cd.allergen_tags(code)
    if any(code in cd.HIGH_PURINE_INGREDIENTS for code in codes):
        tags.add("Giàu purin")

    def group(code: str) -> str:
        return code[:-3] if len(code) > 3 else code

    animal = [c for c in codes
              if group(c) in cd.ANIMAL_GROUPS or c in cd.ANIMAL_SEASONINGS]
    if not animal:
        tags |= set(VEGETARIAN_TAGS)
    elif all(group(c) in ("9", "10") for c in animal):
        tags.add("Món chay")
    # A stable order makes drafts diff cleanly.
    order = ["Món chay", "Món thuần chay", "Có hải sản", "Có trứng",
             "Có sữa / chế phẩm sữa", "Có đậu nành", "Có đậu phộng",
             "Có gluten", "Giàu purin"]
    return sorted(tags, key=lambda t: order.index(t) if t in order else 99)


def spice_level(lines: list[str]) -> int:
    text = " ".join(strip_accents(l) for l in lines)
    if re.search(r"\bsa te\b|\bot hiem\b|\bot bot\b", text):
        return 2
    if re.search(r"\bot\b|\btuong ot\b", text):
        return 1
    return 0


def build_draft(spec: dict, url: str, recipe: dict, aliases: dict,
                fct: dict, targets: dict) -> dict:
    issues: list[str] = list(spec.get("_issues", []))
    notes: list[str] = []

    lines = [html.unescape(l) for l in recipe.get("recipeIngredient", [])]
    lines, cut = cut_variants(lines)
    if cut:
        issues.append("page lists more than one version; kept the first — "
                      "check the lines below against the page")

    items: list[dict] = []      # mapped, raw grams for the whole recipe
    everyday_seasoning = False
    drink_water = 0.0           # water poured into a drink, in grams

    for line in lines:
        for part in parse_line(line):
            name = part["name"]
            if name in EVERYDAY_SEASONING:
                everyday_seasoning = True
                continue
            key, alias = match_alias(name, aliases)
            if alias is None:
                where = "issues" if part["unit"] not in PINCH_UNITS else "notes"
                (issues if where == "issues" else notes).append(
                    f"no FCT code for '{part['raw']}' — add it to "
                    f"ingredient_aliases.json or leave it out on purpose")
                continue
            if "ignore" in alias:
                # In a drink, a chè or a jelly the water stays in the cup: it
                # carries no nutrients, but a litre of ginger tea is several
                # glasses, not one glass holding all the sugar.
                if spec["file"] in WATER_IS_EATEN and key in DRINK_WATER:
                    drink_water += to_grams(part, alias) or 0
                continue

            code = str(alias["code"])
            source = fct.get(code)
            if source is None:
                issues.append(f"alias '{key}' points at unknown code {code}")
                continue

            if part["unit"] in PINCH_UNITS:
                grams = PINCH_GRAMS_BY_GROUP.get(code[:-3])
                if grams is None:
                    issues.append(f"'{part['raw']}' has no amount")
                    continue
                notes.append(f"'{part['raw']}' has no amount; assumed {grams} g")
            else:
                grams = to_grams(part, alias)
                if grams is None:
                    issues.append(
                        f"unit '{part['unit']}' unknown for '{part['raw']}' — "
                        f"add it under \"units\" for '{key}'")
                    continue

            grams *= alias.get("factor", 1)
            # A converted quantity (coconut milk as coconut flesh, cooked rice
            # as dry rice) is already the edible part of the target entry: the
            # coconut's shell refuse does not apply to coconut milk.
            waste = 0 if "factor" in alias else source.get("waste_pct") or 0
            if waste and not any(w in name for w in ALREADY_EDIBLE):
                grams *= 1 - waste / 100
                if waste >= 20:
                    notes.append(f"'{name}': took off {waste:g}% refuse (FCT)")
            if alias.get("approx"):
                notes.append(f"'{name}' -> {code}: {alias['approx']}")
            if alias.get("check"):
                issues.append(f"'{part['raw']}' -> {code}: {alias['check']}")

            # The alias, not the page's wording, becomes the label: it goes
            # into the description users read ("hành tím", not "hành tím cỡ
            # bự băm nhuyễn").
            label = alias.get("label", key)
            items.append({"code": code, "g": grams, "label": label, "raw": part["raw"]})

    kept = LIQUID_KEPT_BY_FILE.get(spec["file"])
    if kept:
        for item in items:
            if item["code"] in COOKING_LIQUIDS:
                item["g"] *= kept
                notes.append(f"'{item['label']}': kept {kept:.0%}, the rest "
                             f"boils off while braising")

    # Merge repeats (a marinade and a sauce both using fish sauce). Keyed on
    # the label too, so salt standing in for stock powder stays visible.
    merged: dict[tuple[str, str], dict] = {}
    for item in items:
        slot = (item["code"], item["label"])
        if slot in merged:
            merged[slot]["g"] += item["g"]
        else:
            merged[slot] = dict(item)
    items = list(merged.values())

    # Cap frying oil to what the food plausibly absorbs.
    solids = sum(i["g"] for i in items if i["code"] not in OIL_CODES)
    oil = sum(i["g"] for i in items if i["code"] in OIL_CODES)
    if solids and oil > OIL_MAX_SHARE * solids:
        ratio = OIL_MAX_SHARE * solids / oil
        for item in items:
            if item["code"] in OIL_CODES:
                item["g"] *= ratio
        notes.append(f"oil {oil:.0f} g capped to {OIL_MAX_SHARE:.0%} of the "
                     f"other ingredients (the rest stays in the pan)")

    # Servings: the page's yield if it gives a plausible plate, else the
    # catalogue's median serving for this group and role.
    plate = plate_weight(items, spec["name"], spec["file"], drink_water)
    target = float(spec.get("target_g") or targets.get(
        (spec["file"], spec["dish_role"]),
        TARGET_BY_ROLE.get(spec["dish_role"], 200)))
    try:
        page_yield = float(re.findall(r"\d+(?:\.\d+)?", str(recipe.get("recipeYield")))[0])
    except (IndexError, ValueError):
        page_yield = 0
    if page_yield >= 2 and YIELD_OK[0] * target <= plate / page_yield <= YIELD_OK[1] * target:
        servings = page_yield
    else:
        servings = max(plate / target, 1) if plate else 1
        if page_yield:
            notes.append(f"page says {page_yield:g} servings; scaled to "
                         f"{servings:.1f} servings of ~{target:.0f} g instead")

    ingredients = []
    for item in items:
        grams = item["g"] / servings
        # Whole grams from 10 g up, as in the hand-written recipes.
        grams = int(round(grams)) if grams >= 10 else round(grams, 1)
        if grams == int(grams):
            grams = int(grams)
        if grams <= 0:
            continue
        ingredients.append({"code": item["code"], "g": grams, "label": item["label"]})

    if everyday_seasoning and not any(i["code"] in ("13005", "13017", "13010")
                                      for i in ingredients):
        ingredients.append({"code": "13005", "g": EVERYDAY_SALT_G_PER_SERVING,
                            "label": "muối (gia vị thông dụng)"})
        notes.append(f"'gia vị thông dụng' -> {EVERYDAY_SALT_G_PER_SERVING} g "
                     f"salt per serving, so sodium is not undercounted")

    ingredients.sort(key=lambda i: -i["g"])
    water_g = round(drink_water / servings)
    draft = {
        "name": spec["name"],
        "category": category_for(spec["file"]),
        "dish_role": spec["dish_role"],
        "spice_level": spice_level(lines),
        "tags": derive_tags(ingredients),
        "ingredients": ingredients,
        **({"water_g": water_g} if water_g else {}),
        "note": "",
        "ref": url,
    }

    if not ingredients:
        issues.append("no ingredient could be mapped")
        row, warnings = {}, []
    else:
        row, warnings = cd.compose(draft, fct)
    kcal = float(row.get("calories_kcal") or 0)
    low, high = KCAL_RANGE.get(spec["dish_role"], (0, 10_000))
    if ingredients and not low <= kcal <= high:
        issues.append(f"{kcal:.0f} kcal per serving is outside {low}-{high} "
                      f"for {spec['dish_role']}")
    if recipe.get("recipeCategory") == "Món chay" and "Món chay" not in draft["tags"]:
        issues.append("the page is a vegetarian recipe but the mapping found "
                      "animal ingredients")
    notes.extend(f"compose: {w}" for w in warnings)
    if draft["spice_level"]:
        notes.append(f"spice_level {draft['spice_level']} guessed from the "
                     f"ingredient names — check")

    draft["_review"] = {
        "approved": False,
        "issues": list(dict.fromkeys(issues)),
        "notes": list(dict.fromkeys(notes)),
        "kcal": round(kcal),
        "serving_g": round(sum(i["g"] for i in ingredients)),
        "servings_from_page": page_yield or None,
        "page_title": html.unescape(recipe.get("name", "")),
        "source_lines": lines,
    }
    return draft


# --------------------------------------------------------------------------
# Draft files
# --------------------------------------------------------------------------

def key_of(name: str) -> str:
    return strip_accents(" ".join(name.split()))


def existing_dish_keys() -> set[str]:
    keys = set()
    for path in RECIPES_DIR.glob("*.json"):
        keys |= {key_of(r["name"]) for r in json.loads(path.read_text(encoding="utf-8"))}
    return keys


def read_drafts(stem: str) -> list[dict]:
    path = DRAFTS_DIR / f"{stem}.json"
    return json.loads(path.read_text(encoding="utf-8")) if path.exists() else []


def write_json(path: Path, data: list[dict]) -> None:
    # Same layout as the hand-written recipe files: indent 2, no trailing
    # newline, Vietnamese kept readable.
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding="utf-8")


def read_specs(args: argparse.Namespace) -> list[dict]:
    if args.name:
        if not (args.file and args.role):
            sys.exit("--name needs --file and --role")
        return [{"name": args.name, "file": args.file, "dish_role": args.role,
                 "query": args.query or args.name, "url": args.url,
                 "target_g": args.target_g}]
    if not args.csv:
        sys.exit("give a CSV of dishes, or --name/--file/--role")
    specs = []
    with open(args.csv, encoding="utf-8-sig") as handle:
        for row in csv.DictReader(handle):
            name = (row.get("name") or "").strip()
            if not name:
                continue
            specs.append({
                "name": name,
                "file": (row.get("suggested_file") or row.get("file") or "").strip(),
                "dish_role": (row.get("dish_role") or "").strip(),
                "query": (row.get("query") or "").strip() or name,
                "url": (row.get("url") or "").strip() or None,
                "target_g": (row.get("target_g") or "").strip() or None,
            })
    return specs


def cmd_draft(args: argparse.Namespace) -> int:
    fetcher = Fetcher(offline=args.offline)
    aliases = load_aliases()
    fct = cd.load_ingredients()
    targets = serving_targets()
    existing = existing_dish_keys()

    specs = read_specs(args)
    if args.limit:
        specs = specs[: args.limit]

    by_file: dict[str, list[dict]] = defaultdict(list)
    for stem in {s["file"] for s in specs}:
        by_file[stem] = read_drafts(stem)

    summary = []
    unmapped: Counter = Counter()
    for spec in specs:
        name = spec["name"]
        if key_of(name) in existing:
            summary.append((name, "skip", "already in the catalogue"))
            continue
        drafts = by_file[spec["file"]]
        old = next((d for d in drafts if key_of(d["name"]) == key_of(name)), None)
        if old and old.get("_review", {}).get("approved"):
            summary.append((name, "kept", "approved draft is not overwritten"))
            continue

        print(f"- {name}")
        if spec.get("url"):
            page = fetcher.get(spec["url"])
            recipe = recipe_json_ld(page) if page else None
            url, search_issues = spec["url"], ([] if recipe else ["no Recipe JSON-LD on the page"])
        else:
            url, recipe, search_issues = find_recipe(fetcher, spec["query"])
        if recipe is None:
            summary.append((name, "not found", "; ".join(search_issues)))
            continue

        draft = build_draft({**spec, "_issues": search_issues}, url, recipe,
                            aliases, fct, targets)
        for issue in draft["_review"]["issues"]:
            hit = re.match(r"no FCT code for '(.+?)'", issue)
            if hit:
                unmapped[parse_line(hit.group(1))[0]["name"]] += 1

        if old:
            drafts[drafts.index(old)] = draft
        else:
            drafts.append(draft)
        status = "clean" if not draft["_review"]["issues"] else "review"
        summary.append((name, status,
                        f"{draft['_review']['kcal']} kcal, "
                        f"{draft['_review']['serving_g']} g, "
                        f"{len(draft['_review']['issues'])} issues"))

    for stem, drafts in by_file.items():
        if drafts:
            write_json(DRAFTS_DIR / f"{stem}.json", drafts)

    print(f"\n{'dish':<32} {'status':<10} detail")
    for name, status, detail in summary:
        print(f"{name:<32} {status:<10} {detail}")
    counts = Counter(s for _, s, _ in summary)
    print("\n" + ", ".join(f"{v} {k}" for k, v in counts.most_common()))
    if unmapped:
        print("\nIngredient names with no code (add to ingredient_aliases.json):")
        for name, n in unmapped.most_common():
            print(f"  {n:>3}  {name}")
    print(f"\n{fetcher.requests} requests to the site; drafts in {DRAFTS_DIR}")
    return 0


def cmd_promote(args: argparse.Namespace) -> int:
    existing = existing_dish_keys()
    moved = 0
    for path in sorted(DRAFTS_DIR.glob("*.json")):
        drafts = json.loads(path.read_text(encoding="utf-8"))
        keep, promote = [], []
        for draft in drafts:
            review = draft.get("_review", {})
            ready = review.get("approved") or (
                args.include_clean and not review.get("issues"))
            if ready and key_of(draft["name"]) not in existing:
                promote.append({k: v for k, v in draft.items() if k != "_review"})
                existing.add(key_of(draft["name"]))
            else:
                keep.append(draft)
        if not promote:
            continue
        target = RECIPES_DIR / path.name
        recipes = json.loads(target.read_text(encoding="utf-8"))
        write_json(target, recipes + promote)
        write_json(path, keep) if keep else path.unlink()
        moved += len(promote)
        print(f"{len(promote):>3} -> {target.relative_to(ROOT)}: "
              + ", ".join(d["name"] for d in promote))
    print(f"\nPromoted {moved} dishes. Next: python tools/compose_dishes.py "
          f"data/foods/recipes/*.json --write")
    return 0


def main() -> int:
    cd._use_utf8()
    parser = argparse.ArgumentParser(
        description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = parser.add_subparsers(dest="command", required=True)

    draft = sub.add_parser("draft", help="search, read and draft recipes")
    draft.add_argument("csv", nargs="?", help="CSV with name, suggested_file, dish_role")
    draft.add_argument("--name")
    draft.add_argument("--file", help="recipe file stem, e.g. mon_kho")
    draft.add_argument("--role", help="dish_role, e.g. side_protein")
    draft.add_argument("--query", help="search text, if not the name")
    draft.add_argument("--url", help="recipe page to read instead of searching")
    draft.add_argument("--target-g", dest="target_g", type=float)
    draft.add_argument("--limit", type=int)
    draft.add_argument("--offline", action="store_true",
                       help="use cached pages only, send no request")

    promote = sub.add_parser("promote", help="move approved drafts into the recipes")
    promote.add_argument("--include-clean", action="store_true",
                         help="also promote drafts that have no issues")

    args = parser.parse_args()
    return cmd_draft(args) if args.command == "draft" else cmd_promote(args)


if __name__ == "__main__":
    sys.exit(main())
