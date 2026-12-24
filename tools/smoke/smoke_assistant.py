#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""End-to-end test of `POST /ai/text-command` and `/ai/voice-command`: the
real backend, the real model, the real database.

Two halves, scored differently on purpose:

    1. Vietnamese sentences. The model is not deterministic, so this half is
       a SCORE with a floor (`--min-score`), and every miss is printed.
    2. Writes: retries, double taps, confirmations, forged tokens. These are
       guarantees, so one failure fails the run. Where a sentence is needed
       it is one the model has no room to misread.

A fresh account is made, given a diary and three days of plans, and deleted
at the end — on the LOCAL database only. It refuses any other, because it
writes ratings.

Run (the backend must be running, with AI_PROJECT set):
    python tools/run/run_backend.py          # in another window
    python tools/smoke/smoke_assistant.py
    python tools/smoke/smoke_assistant.py --voice            # synthetic speech
    python tools/smoke/smoke_assistant.py --audio-dir DIR    # 01.m4a, 02.m4a…

`--voice` needs `gcloud` signed in, for text-to-speech. A file's number in
`--audio-dir` is the sentence's position in `assistant_cases.json`, read with
the substitutions of `SPOKEN`.
"""

from __future__ import annotations

import argparse
import concurrent.futures as cf
import io
import json
import sys
import time
import uuid
import wave
from datetime import date, timedelta
from pathlib import Path

import requests

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
import _env  # noqa: E402

sys.path.insert(0, str(Path(__file__).resolve().parent))
import smoke_backend as sb  # noqa: E402

CASES = Path(__file__).with_name("assistant_cases.json")

#: The dishes of `assistant_cases.json` as the catalogue has them. Two are
#: not in it under that name, so the sentence is changed to match.
CATALOGUE = {"Phở bò": "Phở bò tái", "Bánh mì trứng": "Xôi xéo"}
SPOKEN = {"Bánh mì trứng": "Xôi xéo"}
#: On today's plan and never logged.
UNLOGGED = "Cháo gà"


def say(token: str, text: str, request_id: str | None = None):
    return sb.call("POST", "/ai/text-command", {
        "requestId": request_id or str(uuid.uuid4()), "text": text}, token)


def speak(token: str | None, clip: bytes, request_id: str | None = None,
          name: str = "clip.wav"):
    """As the app sends it: multipart. `sb.call` only speaks JSON."""
    r = requests.post(
        f"{sb._base}/ai/voice-command", timeout=30,
        headers={"Authorization": f"Bearer {token}"} if token else {},
        data={"requestId": request_id or str(uuid.uuid4())},
        files={"audio": (name, clip)})
    return r.status_code, (r.json() if r.content else None)


def sentence(case: dict) -> str:
    text = case["text"]
    for old, new in SPOKEN.items():
        text = text.replace(old, new)
    return text


def recordings(args, cases: list[dict]) -> dict[int, bytes] | None:
    """Clip per sentence index, or None for a run that types."""
    if args.audio_dir:
        found = {int(p.stem) - 1: p.read_bytes()
                 for p in args.audio_dir.iterdir()
                 if p.stem.isdigit() and p.suffix.lower() in (".wav", ".m4a")}
        clips = {i: c for i, c in found.items() if 0 <= i < len(cases)}
        if not clips:
            raise SystemExit(f"Không có 01.m4a, 02.m4a… trong {args.audio_dir}")
        return clips
    if not args.voice:
        return None
    from poc_gemini_audio import VOICES, Google
    google = Google()
    with cf.ThreadPoolExecutor(6) as pool:
        return dict(enumerate(pool.map(
            lambda p: google.speak(sentence(p[1]), VOICES[p[0] % len(VOICES)]),
            enumerate(cases))))


def confirm(token: str, confirmation: str):
    return sb.call("POST", "/ai/text-command",
                   {"confirmationToken": confirmation}, token)


def account(email: str) -> tuple[str, str]:
    status, body = sb.call("POST", "/auth/register", {
        "email": email, "password": "MatKhau123", "displayName": "Trợ lý"})
    if status != 201:
        raise SystemExit(f"Không tạo được tài khoản thử: {status} {body}")
    return body["accessToken"], body["user"]["id"]


def seed(uid: str, meals: list[dict], today: date, base: date) -> dict:
    """The case file's diary, moved to today, plus the plans behind it."""
    def food(name: str) -> str:
        rows = sb.sql("SELECT id FROM foods WHERE name = %s "
                      "AND owner_id IS NULL", (name,))
        if not rows:
            raise SystemExit(f"Danh mục không có món {name!r}")
        return rows[0][0]

    plans, foods = {}, {}
    for back in range(3):
        day = today - timedelta(days=back)
        plans[day] = str(uuid.uuid4())
        sb.sql("INSERT INTO meal_plans (id, user_id, plan_date, "
               "target_calories_kcal, target_protein_g, target_carbs_g, "
               "target_fat_g, generation_source) "
               "VALUES (%s, %s, %s, 2000, 75, 300, 55, 'content_based')",
               (plans[day], uid, day))

    def planned(day: date, food_id: str, meal: str, status: str) -> str:
        item = str(uuid.uuid4())
        sb.sql("INSERT INTO meal_plan_items (id, meal_plan_id, food_id, "
               "meal_type, status) VALUES (%s, %s, %s, %s, %s)",
               (item, plans[day], food_id, meal, status))
        return item

    for m in meals:
        day = today + (date.fromisoformat(m["date"]) - base)
        foods[m["ref"]] = food(CATALOGUE.get(m["name"], m["name"]))
        planned(day, foods[m["ref"]], m["meal"], "eaten")
        sb.sql("INSERT INTO food_diary (user_id, food_id, ate_on, meal_type) "
               "VALUES (%s, %s, %s, %s)",
               (uid, foods[m["ref"]], day, m["meal"]))
    foods["unlogged"] = food(UNLOGGED)
    foods["item"] = planned(today, foods["unlogged"], "snack", "suggested")
    planned(today, foods["m5"], "dinner", "suggested")
    return foods


def problem(case: dict, status: int, body: dict, foods: dict,
            shift: timedelta, today: date) -> str | None:
    """What is wrong with this answer, or None."""
    if status == 503 or body is None:
        return f"HTTP {status} {sb.error_code(body)}"
    fn = case["fn"]
    if fn == "MULTI":
        return None if (body.get("status") == "clarification_required"
                        and body["intent"] is None) else "không tách được"
    if fn is None:
        ok = body.get("status") == "unsupported" or (
            case.get("alt") == body.get("intent")
            and body["status"] == "clarification_required")
        return None if ok else f"đáng lẽ từ chối, lại {body.get('intent')}"
    # Tomorrow's plan does not exist and needs the ML service and a profile.
    # Without them the refusal is right, and it can only come from there.
    if fn == "get_recommendations" and status in (404, 409):
        return None if case["args"]["date"] > "2026-12-23" else f"HTTP {status}"
    if status != 200:
        return f"HTTP {status} {sb.error_code(body)}"
    if body["intent"] != fn:
        return f"chọn {body['intent']}"

    args = case["args"]
    moved = lambda d: str(date.fromisoformat(d) + shift) if d else None
    if fn == "rate_food":
        want = {foods[r] for r in args["meal_refs"]}
        if len(want) == 1 and args["rating"] in range(1, 6):
            got = body["rating"]
            if not got:
                return f"chưa ghi: {body['message']}"
            if (got["foodId"], got["rating"]) != (*want, args["rating"]):
                return f"GHI SAI: {body['message']}"
            return None
        if body["status"] != "clarification_required":
            return f"đáng lẽ hỏi lại: {body['message']}"
        offered = {o["foodId"] for o in body["options"] or []}
        return None if len(want) < 2 or offered == want else "sai lựa chọn"
    if fn == "get_recent_meals":
        got = body["recentMeals"]
        want = (moved(args["from_date"]) or str(today - timedelta(days=2)),
                moved(args["to_date"]) or str(today))
        if (got["from"], got["to"]) != want:
            return f"sai ngày: {got['from']}..{got['to']}"
        seen = {e["mealType"] for d in got["days"] for e in d["entries"]}
        return (None if not args["meal_type"] or seen <= {args["meal_type"]}
                else "sai bữa")
    got = body["recommendations"]
    if got["date"] != moved(args["date"]):
        return f"sai ngày: {got['date']}"
    seen = {m["mealType"] for m in got["meals"]}
    return (None if not args["meal_type"] or seen <= {args["meal_type"]}
            else "sai bữa")


def sentences(token: str, foods: dict, data: dict, today: date,
              clips: dict[int, bytes] | None) -> float:
    print("\n1. Câu lệnh tiếng Việt" + (", bằng giọng nói" if clips else ""))
    shift = today - date.fromisoformat(data["today"])

    def one(numbered: tuple[int, dict]):
        i, case = numbered
        text = sentence(case)
        for attempt in range(3):
            started = time.perf_counter()
            status, body = (speak(token, clips[i]) if clips
                            else say(token, text))
            took = time.perf_counter() - started
            if status != 503:
                break
            time.sleep(3 * (attempt + 1))
        if clips and (heard := (body or {}).get("transcript")):
            text += f"\n         nghe: {heard}"
        return text, body, attempt, took, problem(
            case, status, body, foods, shift, today)

    with cf.ThreadPoolExecutor(3) as pool:
        results = list(pool.map(one, [
            (i, c) for i, c in enumerate(data["cases"])
            if clips is None or i in clips]))
    right = sum(p is None for *_, p in results)
    for text, body, retries, took, why in results:
        note = f"  <- {why}" if why else ""
        again = f" (503 x{retries})" if retries else ""
        print(f"  [{'ok' if why is None else 'SAI'}] {took:4.1f}s{again} "
              f"{text}\n         {(body or {}).get('message') or sb.error_code(body)}"
              f"{note}")
    times = sorted(t for _, _, r, t, _ in results if not r)
    if times:
        print(f"  Độ trễ: trung vị {times[len(times) // 2]:.1f}s, "
              f"lớn nhất {times[-1]:.1f}s")
    print(f"  Đúng {right}/{len(results)}")
    return right / len(results)


def writes(token: str, uid: str, other: str, foods: dict, today: date) -> None:
    def ratings(food: str) -> int:
        return sb.sql("SELECT COUNT(*) FROM feedbacks WHERE user_id = %s "
                      "AND food_id = %s", (uid, food))[0][0]

    def lines(food: str) -> int:
        return sb.sql("SELECT COUNT(*) FROM food_diary WHERE user_id = %s "
                      "AND food_id = %s", (uid, food))[0][0]

    print("\n2. Gửi trùng")
    food, before = foods["m4"], ratings(foods["m4"])
    rid = str(uuid.uuid4())
    text = "Chấm bún bò Huế bốn sao"
    with cf.ThreadPoolExecutor(4) as pool:
        got = list(pool.map(lambda _: say(token, text, rid), range(4)))
    done = [b for s, b in got if s == 200 and b["rating"]]
    sb.check("bốn yêu cầu trùng cùng lúc: có câu trả lời", len(done) > 0,
             str([s for s, _ in got]))
    sb.equals("chỉ một dòng được ghi", ratings(food), before + 1)
    status, body = say(token, "Chấm bún bò Huế một sao", rid)
    sb.equals("gửi lại sau: trả kết quả cũ", body.get("replayed"), True)
    sb.equals("vẫn là 4 sao", (body.get("rating") or {}).get("rating"), 4)
    sb.equals("không ghi thêm", ratings(food), before + 1)
    say(token, "Chấm bún bò Huế hai sao")
    sb.equals("đổi ý bằng yêu cầu mới: thêm một dòng",
              ratings(food), before + 2)

    print("\n3. Món chưa có trong nhật ký")
    food = foods["unlogged"]
    status, body = say(token, f"Chấm {UNLOGGED} năm sao")
    sb.equals("hỏi xác nhận", body.get("status"), "confirmation_required")
    sb.equals("chưa ghi nhật ký", lines(food), 0)
    sb.equals("chưa ghi đánh giá", ratings(food), 0)
    if not body.get("confirmation"):
        return
    ticket = body["confirmation"]["token"]
    print(f"      {body['message']}")

    head, signature = ticket.split(".")
    status, body = confirm(token, head[:-2] + "AA." + signature)
    sb.equals("mã bị sửa: từ chối", sb.error_code(body), "CONFIRMATION_INVALID")
    status, body = confirm(other, ticket)
    sb.equals("người khác dùng mã: từ chối",
              sb.error_code(body), "CONFIRMATION_INVALID")
    status, body = sb.call("GET", "/auth/me", token=ticket)
    sb.equals("mã xác nhận không phải accessToken", status, 401)
    sb.equals("vẫn chưa ghi gì", (lines(food), ratings(food)), (0, 0))

    with cf.ThreadPoolExecutor(4) as pool:
        got = list(pool.map(lambda _: confirm(token, ticket), range(4)))
    sb.equals("bấm xác nhận bốn lần cùng lúc: đều thành công",
              [s for s, _ in got], [200] * 4)
    sb.equals("chỉ một lần thực sự ghi",
              sum(not (b or {}).get("replayed", True) for _, b in got), 1)
    sb.equals("một dòng nhật ký, một đánh giá",
              (lines(food), ratings(food)), (1, 1))
    sb.equals("món trong thực đơn chuyển sang đã ăn",
              sb.sql("SELECT status FROM meal_plan_items WHERE id = %s",
                     (foods["item"],))[0][0], "eaten")

    print("\n4. Yêu cầu sai")
    for label, body, want in (
            ("thiếu requestId", {"text": "xin chào"}, 400),
            ("gửi cả hai", {"text": "a", "confirmationToken": "b",
                            "requestId": str(uuid.uuid4())}, 400),
            ("rỗng", {}, 400),
            ("câu quá dài", {"text": "a" * 501,
                             "requestId": str(uuid.uuid4())}, 400)):
        sb.equals(label, sb.call("POST", "/ai/text-command", body, token)[0],
                  want)
    sb.equals("không đăng nhập",
              sb.call("POST", "/ai/text-command", {"text": "a"})[0], 401)


def voice_writes(token: str, uid: str, clip: bytes) -> None:
    """`clip` is the first sentence of the case file: a four-star rating."""
    def ratings() -> int:
        return sb.sql("SELECT COUNT(*) FROM feedbacks WHERE user_id = %s",
                      (uid,))[0][0]

    print("\n5. Giọng nói")
    before, rid = ratings(), str(uuid.uuid4())
    with cf.ThreadPoolExecutor(3) as pool:
        got = list(pool.map(lambda _: speak(token, clip, rid), range(3)))
    sb.check("ba lần gửi trùng cùng lúc: có câu trả lời",
             any(s == 200 and b["rating"] for s, b in got), str(got))
    sb.equals("chỉ một dòng được ghi", ratings(), before + 1)
    status, body = speak(token, clip, rid)
    sb.equals("gửi lại sau: trả kết quả cũ",
              (body.get("replayed"), ratings()), (True, before + 1))

    quiet = io.BytesIO()
    with wave.open(quiet, "wb") as w:
        w.setparams((1, 2, 16000, 0, "NONE", ""))
        w.writeframes(bytes(2 * 16000 * 2))
    status, body = speak(token, quiet.getvalue())
    sb.equals("im lặng: mời nói lại", body.get("status"),
              "clarification_required")
    sb.equals("im lặng: không bịa ra lời nào", body.get("transcript"), None)
    sb.equals("không phải audio", speak(token, b"<html>" * 9)[0], 400)
    sb.equals("audio quá lớn", speak(token, clip + bytes(2 << 20))[0], 400)
    sb.equals("không đăng nhập", speak(None, clip)[0], 401)
    sb.equals("không ghi thêm gì", ratings(), before + 1)


def main() -> int:
    _env.use_utf8()
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--base", default=sb.BASE)
    ap.add_argument("--min-score", type=float, default=0.9)
    ap.add_argument("--voice", action="store_true",
                    help="speak the sentences instead of typing them")
    ap.add_argument("--audio-dir", type=Path)
    args = ap.parse_args()
    if _env.get("MYSQL_HOST", "localhost") not in ("localhost", "127.0.0.1") \
            or not any(h in args.base for h in ("//localhost", "//127.0.0.1")):
        raise SystemExit("Script này ghi đánh giá thật, chỉ chạy trên máy local.")
    sb._base = args.base

    data = json.loads(CASES.read_text(encoding="utf-8"))
    clips = recordings(args, data["cases"])
    today = date.today()
    tag = uuid.uuid4().hex[:8]
    emails = [f"assistant-{tag}-{n}@example.com" for n in "ab"]
    try:
        token, uid = account(emails[0])
        other, _ = account(emails[1])
        status, body = say(token, "Xin chào")
        if status != 200:
            raise SystemExit(f"Trợ lý không trả lời: {status} {body}. "
                             "Xem log của backend.")
        foods = seed(uid, data["meals"], today,
                     date.fromisoformat(data["today"]))
        score = sentences(token, foods, data, today, clips)
        writes(token, uid, other, foods, today)
        if clips and 0 in clips:
            voice_writes(token, uid, clips[0])
    finally:
        sb.delete_accounts(*emails)
    print("\n" + "=" * 60)
    sb.check(f"điểm câu lệnh đạt ít nhất {args.min_score:.0%}",
             score >= args.min_score, f"{score:.0%}")
    print(f"{sb._checks - len(sb._failures)}/{sb._checks} kiểm tra đạt")
    return 1 if sb._failures else 0


if __name__ == "__main__":
    raise SystemExit(main())
