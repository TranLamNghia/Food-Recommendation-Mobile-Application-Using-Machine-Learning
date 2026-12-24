#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Can ONE Gemini call take audio and return a transcript plus a function call?

Measured against Vertex AI, not assumed. Three scores, kept apart because
they fail for different reasons:

    transcript   word error rate against the sentence that was spoken
    intent       a separate structured-output call: which of the three
                 functions, or none, is this person asking for
    function     the function actually called, then its arguments

and two pipelines, on the same clips:

    one-shot     audio -> transcript + function call, one request
    two-step     audio -> transcript + intent, then text -> function call

The function declarations and the instructions are the backend's own files
under `Api.Application/Assistant/Prompt`, so what is measured is what runs.

Without `--audio-dir` the clips are SYNTHETIC speech. That is a floor, not a
result to quote for real users: no regional accent, no hesitation, no phone
microphone. To repeat the run on real recordings, put `01.m4a`, `02.m4a`, ...
in a folder, numbered like `assistant_cases.json`, and pass that folder.

Run:
    python tools/smoke/poc_gemini_audio.py               # about 4 minutes
    python tools/smoke/poc_gemini_audio.py --every 5     # under a minute
    python tools/smoke/poc_gemini_audio.py --audio-dir <folder>
    python tools/smoke/poc_gemini_audio.py --text-only --repeat 3
"""

from __future__ import annotations

import argparse
import base64
import collections
import concurrent.futures as cf
import copy
import io
import json
import re
import statistics
import subprocess
import sys
import tempfile
import time
import unicodedata
import wave
from pathlib import Path

import numpy as np
import requests

ROOT = Path(__file__).resolve().parent.parent.parent
sys.path.insert(0, str(ROOT / "tools"))
import _env  # noqa: E402

PROMPT = ROOT / "backend" / "Api.Application" / "Assistant" / "Prompt"
CASES = Path(__file__).with_name("assistant_cases.json")
VOICES = ("vi-VN-Chirp3-HD-Kore", "vi-VN-Chirp3-HD-Charon",
          "vi-VN-Neural2-A", "vi-VN-Wavenet-B")
MIME = {".wav": "audio/wav", ".m4a": "audio/m4a", ".mp3": "audio/mp3",
        ".ogg": "audio/ogg"}
INTENTS = ["rate_food", "get_recent_meals", "get_recommendations", "none"]


def gcloud(*args: str) -> str:
    done = subprocess.run(["gcloud", *args], capture_output=True, text=True,
                          shell=sys.platform == "win32")
    if not done.stdout.strip():
        raise SystemExit("gcloud không trả lời. Chạy: gcloud auth login")
    return done.stdout.strip()


class Google:
    def __init__(self) -> None:
        self.project = gcloud("config", "get-value", "project")
        self.headers = {
            "Authorization": f"Bearer {gcloud('auth', 'print-access-token')}",
            "x-goog-user-project": self.project,
        }

    def post(self, url: str, body: dict) -> tuple[dict, float]:
        for attempt in range(5):
            started = time.perf_counter()
            r = requests.post(url, json=body, headers=self.headers, timeout=60)
            took = time.perf_counter() - started
            if r.status_code not in (429, 500, 503):
                break
            time.sleep(2 * (attempt + 1))
        if not r.ok:
            raise RuntimeError(f"{r.status_code}: {r.text[:300]}")
        # Only the attempt that answered. Counting the backoff would report
        # this script's own quota pressure as the model's latency.
        return r.json(), took

    def speak(self, text: str, voice: str) -> bytes:
        out, _ = self.post(
            "https://texttospeech.googleapis.com/v1/text:synthesize",
            {"input": {"text": text},
             "voice": {"languageCode": "vi-VN", "name": voice},
             "audioConfig": {"audioEncoding": "LINEAR16",
                             "sampleRateHertz": 16000}})
        return base64.b64decode(out["audioContent"])

    def generate(self, model: str, body: dict) -> tuple[list, dict, float]:
        out, took = self.post(
            f"https://aiplatform.googleapis.com/v1/projects/{self.project}"
            f"/locations/global/publishers/google/models/{model}"
            ":generateContent", body)
        parts = (out.get("candidates") or [{}])[0].get(
            "content", {}).get("parts", [])
        return parts, out.get("usageMetadata", {}), took


def noisy(clip: bytes, snr_db: float, seed: int) -> bytes:
    """White noise at a fixed signal-to-noise ratio, seeded."""
    with wave.open(io.BytesIO(clip)) as w:
        params = w.getparams()
        x = np.frombuffer(w.readframes(w.getnframes()), np.int16).astype(float)
    power = np.mean(x ** 2) / 10 ** (snr_db / 10)
    x = x + np.random.default_rng(seed).normal(0, np.sqrt(power), x.size)
    buf = io.BytesIO()
    with wave.open(buf, "wb") as w:
        w.setparams(params)
        w.writeframes(np.clip(x, -32768, 32767).astype(np.int16).tobytes())
    return buf.getvalue()


# Numbers written as digits and numbers written as words are the same speech.
DIGITS = {"1": "một", "2": "hai", "3": "ba", "4": "bốn", "5": "năm",
          "10": "mười"}


def words(text: str) -> list[str]:
    text = unicodedata.normalize("NFC", text).lower()
    return [DIGITS.get(w, w) for w in re.findall(r"\w+", text)]


def edits(ref: list[str], hyp: list[str]) -> int:
    row = list(range(len(hyp) + 1))
    for i, r in enumerate(ref, 1):
        prev, row[0] = row[0], i
        for j, h in enumerate(hyp, 1):
            prev, row[j] = row[j], min(row[j] + 1, row[j - 1] + 1,
                                       prev + (r != h))
    return row[-1]


def context(data: dict) -> str:
    """The same shape `AssistantPrompt.UserMessage` sends."""
    return (f"Hôm nay: {data['today']} ({data['weekday']}), "
            f"{data['now']}.\nDanh sách món: "
            + json.dumps(data["meals"], ensure_ascii=False))


def judge(case: dict, calls: list[dict], today: str) -> tuple[bool, bool]:
    """(right function, right arguments)."""
    names = [c["name"] for c in calls]
    if case["fn"] == "MULTI":
        ok = len(calls) > 1
        return ok, ok
    if case["fn"] is None:
        ok = not calls or names == [case.get("alt")]
        return ok, ok
    if names != [case["fn"]]:
        return False, False
    got = {k: v for k, v in calls[0].get("args", {}).items()
           if k not in ("transcript", "food_name")}
    want = dict(case["args"])
    if case["fn"] == "get_recommendations":
        got.setdefault("date", today)
    if case["fn"] == "rate_food":
        got["meal_refs"] = sorted(got.get("meal_refs") or [])
        want["meal_refs"] = sorted(want["meal_refs"])
    return True, all((got.get(k) or None) == (v or None)
                     for k, v in want.items())


def text_only(g: Google, args, data: dict, functions: list, rules: str) -> int:
    """The sentences as typed text: what `/ai/text-command` asks the model."""
    def one(job):
        model, _, case = job
        parts, _, took = g.generate(model, {
            "systemInstruction": {"parts": [{"text": rules}]},
            "contents": [{"role": "user", "parts": [
                {"text": f"{context(data)}\nCâu lệnh: {case['text']}"}]}],
            "tools": [{"functionDeclarations": functions}],
            "generationConfig": {"maxOutputTokens": 2048}})
        calls = [p["functionCall"] for p in parts if "functionCall" in p]
        return model, case, calls, *judge(case, calls, data["today"]), took

    jobs = [(m, r, c) for m in args.models for r in range(args.repeat)
            for c in data["cases"][::args.every]]
    with cf.ThreadPoolExecutor(args.workers) as pool:
        rows = list(pool.map(one, jobs))
    for m in args.models:
        r = [x for x in rows if x[0] == m]
        times = sorted(x[5] for x in r)
        print(f"{m}: n={len(r)}  đúng hàm {sum(x[3] for x in r)}/{len(r)}  "
              f"đúng tham số {sum(x[4] for x in r)}/{len(r)}  "
              f"p50 {times[len(times) // 2]:.1f}s  max {times[-1]:.1f}s")
        for _, case, calls, _, ok, _ in r:
            if not ok:
                print(f"   SAI {case['text']} -> "
                      f"{json.dumps(calls, ensure_ascii=False)}")
    return 0


def main() -> int:
    _env.use_utf8()
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--models", nargs="+",
                    default=["gemini-3.5-flash-lite", "gemini-3.8-flash"])
    ap.add_argument("--audio-dir", type=Path)
    ap.add_argument("--text-only", action="store_true",
                    help="skip audio: score the sentences as typed text")
    ap.add_argument("--repeat", type=int, default=1,
                    help="with --text-only, ask each sentence this often")
    ap.add_argument("--snr", type=float, default=10.0)
    ap.add_argument("--workers", type=int, default=6)
    ap.add_argument("--every", type=int, default=1,
                    help="only every N-th sentence, for a quick run")
    ap.add_argument("--out", type=Path, default=Path(tempfile.gettempdir())
                    / "poc_gemini_audio.json")
    args = ap.parse_args()

    g = Google()
    data = json.loads(CASES.read_text(encoding="utf-8"))
    cases = data["cases"]
    functions = json.loads((PROMPT / "functions.json").read_text("utf-8"))
    rules = (PROMPT / "instructions.txt").read_text("utf-8")

    if args.text_only:
        return text_only(g, args, data, functions, rules)

    heard = copy.deepcopy(functions)
    for f in heard:
        f["parameters"]["properties"]["transcript"] = {
            "type": "STRING",
            "description": "Chép lại nguyên văn câu người dùng nói."}
        f["parameters"].setdefault("required", []).append("transcript")

    clips: dict[tuple[int, str], tuple[str, bytes]] = {}
    pool = cf.ThreadPoolExecutor(args.workers)
    if args.audio_dir:
        for path in sorted(args.audio_dir.iterdir()):
            if path.suffix in MIME and path.stem.isdigit():
                clips[int(path.stem) - 1, "real"] = (
                    MIME[path.suffix], path.read_bytes())
    else:
        spoken = pool.map(
            lambda p: g.speak(p[1]["text"], VOICES[p[0] % len(VOICES)]),
            enumerate(cases))
        for i, clip in enumerate(spoken):
            clips[i, "clean"] = ("audio/wav", clip)
            clips[i, f"noise{args.snr:g}dB"] = (
                "audio/wav", noisy(clip, args.snr, i))

    def run(model: str, i: int, cond: str) -> dict:
        mime, clip = clips[i, cond]
        audio = {"inlineData": {"mimeType": mime,
                                "data": base64.b64encode(clip).decode()}}
        case, row = cases[i], {"model": model, "case": i, "cond": cond}

        def ask(parts, tools=None, schema=None):
            body = {"systemInstruction": {"parts": [{"text": rules}]},
                    "contents": [{"role": "user", "parts": parts}],
                    "generationConfig": {"maxOutputTokens": 2048}}
            if tools:
                body["tools"] = [{"functionDeclarations": tools}]
            if schema:
                body["generationConfig"] |= {
                    "responseMimeType": "application/json",
                    "responseSchema": schema}
            return g.generate(model, body)

        parts, usage, took = ask(
            [{"text": context(data) + "\nCâu lệnh nằm trong đoạn ghi âm. "
              "Nếu không gọi hàm nào thì chỉ trả về nguyên văn câu nghe "
              "được."}, audio], tools=heard)
        calls = [p["functionCall"] for p in parts if "functionCall" in p]
        said = (calls[0].get("args", {}).get("transcript", "") if calls
                else "".join(p.get("text", "") for p in parts))
        ref = words(case["text"])
        fn, arg = judge(case, calls, data["today"])
        row |= {"one_text": said, "one_edits": edits(ref, words(said)),
                "words": len(ref), "one_fn": fn, "one_args": arg,
                "one_calls": calls, "one_s": took,
                "one_in": usage.get("promptTokenCount", 0),
                "one_out": usage.get("candidatesTokenCount", 0)
                + usage.get("thoughtsTokenCount", 0)}

        parts, _, took = ask(
            [{"text": "Chép lại nguyên văn đoạn ghi âm và cho biết người "
              "nói muốn dùng hàm nào. Các hàm: "
              + json.dumps([{k: f[k] for k in ("name", "description")}
                            for f in functions], ensure_ascii=False)
              + ". Không hàm nào hợp thì `none`; nhiều việc thì liệt kê "
              "đủ."}, audio],
            schema={"type": "OBJECT", "required": ["transcript", "intents"],
                    "properties": {
                        "transcript": {"type": "STRING"},
                        "intents": {"type": "ARRAY", "items": {
                            "type": "STRING", "enum": INTENTS}}}})
        two = json.loads("".join(p.get("text", "") for p in parts) or "{}")
        got = set(two.get("intents", [])) or {"none"}
        want = {"MULTI": {"rate_food", "get_recommendations"},
                None: {"none"}}.get(case["fn"], {case["fn"]})
        row |= {"two_text": two.get("transcript", ""),
                "two_edits": edits(ref, words(two.get("transcript", ""))),
                "intent": got == want or got == {case.get("alt")},
                "intents": sorted(got)}

        parts, _, more = ask(
            [{"text": context(data) + "\nCâu lệnh: " + row["two_text"]}],
            tools=functions)
        calls = [p["functionCall"] for p in parts if "functionCall" in p]
        fn, arg = judge(case, calls, data["today"])
        row |= {"two_fn": fn, "two_args": arg, "two_calls": calls,
                "two_s": took + more}
        return row

    clips = {k: v for k, v in clips.items() if k[0] % args.every == 0}
    jobs = [pool.submit(run, m, i, c) for m in args.models for i, c in clips]
    rows, failed = [], collections.Counter()
    for job in cf.as_completed(jobs):
        try:
            rows.append(job.result())
        except Exception as exc:  # counted and shown, never dropped
            failed[str(exc)[:160]] += 1

    args.out.write_text(json.dumps(rows, ensure_ascii=False, indent=1),
                        encoding="utf-8")
    pct = lambda r, k: f"{100 * sum(x[k] for x in r) / len(r):5.1f}%"
    print(f"{'model':<23}{'clip':<11}{'n':>3} | {'WER':>6}{'func':>8}"
          f"{'args':>8}{'p50':>6}{'max':>6} | {'WER':>6}{'intent':>8}"
          f"{'func':>8}{'args':>8}{'p50':>6}")
    print(f"{'':<37} | {'one-shot':<34} | two-step")
    for m in args.models:
        for c in dict.fromkeys(c for _, c in clips):
            r = [x for x in rows if x["model"] == m and x["cond"] == c]
            if not r:
                continue
            n = sum(x["words"] for x in r)
            wer = lambda k: f"{100 * sum(x[k] for x in r) / n:5.1f}%"
            p50 = lambda k: f"{statistics.median(x[k] for x in r):5.1f}s"
            print(f"{m:<23}{c:<11}{len(r):>3} | {wer('one_edits')}"
                  f"{pct(r, 'one_fn'):>8}{pct(r, 'one_args'):>8}"
                  f"{p50('one_s')}{max(x['one_s'] for x in r):5.1f}s | "
                  f"{wer('two_edits')}{pct(r, 'intent'):>8}"
                  f"{pct(r, 'two_fn'):>8}{pct(r, 'two_args'):>8}"
                  f"{p50('two_s')}")
        r = [x for x in rows if x["model"] == m]
        if r:
            print(f"  tokens per one-shot request: "
                  f"in {statistics.mean(x['one_in'] for x in r):.0f}, "
                  f"out {statistics.mean(x['one_out'] for x in r):.0f}")

    print("\nMisses (either pipeline):")
    for x in sorted(rows, key=lambda x: (x["case"], x["model"], x["cond"])):
        if all(x[k] for k in ("one_args", "two_args", "intent")):
            continue
        brief = lambda cs: "; ".join(
            c["name"] + json.dumps({k: v for k, v in c.get("args", {}).items()
                                    if k != "transcript"},
                                   ensure_ascii=False) for c in cs) or "-"
        print(f"  [{x['case'] + 1:02}] {x['model'][7:]} {x['cond']}: "
              f"{cases[x['case']]['text']}\n"
              f"       one {'ok ' if x['one_args'] else 'MISS'} "
              f"{x['one_text']!r} -> {brief(x['one_calls'])}\n"
              f"       two {'ok ' if x['two_args'] else 'MISS'} "
              f"{x['two_text']!r} -> {brief(x['two_calls'])} "
              f"intent={x['intents']}")
    for why, n in failed.items():
        print(f"  FAILED x{n}: {why}")
    print(f"\nRaw rows: {args.out}")
    return 1 if failed else 0


if __name__ == "__main__":
    raise SystemExit(main())
