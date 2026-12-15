#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Run `smoke_backend.py` against a deployed API, with the database
password taken from Secret Manager rather than typed anywhere.

    python tools/smoke/run_smoke_cloud.py

Why this file exists. `smoke_backend.py` does two things at once: it calls
the API over HTTP, and it reads the database directly with `sql()` -- for
state the API deliberately will not let anybody set, such as disabling an
account. That is fine when everything is on one machine. Pointed at a
deployed API it is not: the HTTP goes to the cloud while `sql()` still
talks to localhost, and the run dies the first time the two have to agree.

So the database variables have to be set too. The password for them is in
Secret Manager, and the point of this file is that getting it from there
costs nobody a copy: it is read into THIS process and handed to the child
through its environment. It is never printed, never written to a file,
never pasted into a terminal, and never enters a shell history.

The alternative -- reading the secret by hand and exporting it -- puts the
value on a screen and in a scrollback. That is not a theoretical worry:
this project has already had one password end up in a chat log that way.
"""

from __future__ import annotations

import argparse
import os
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent.parent

#: The deployed service and the database behind it.
DEFAULT_BASE = (
    "https://datn-api-891395513348.asia-southeast1.run.app/api/v1"
)
DEFAULT_HOST = "35.198.214.125"
DEFAULT_USER = "datn_app"
DEFAULT_SECRET = "app-db-password"


def secret(name: str) -> str:
    """One secret's current value, as a string.

    `capture_output` rather than letting it inherit stdout: the whole
    point is that the value does not reach a terminal. `.strip()` because
    gcloud adds a newline of its own, and a password with a newline on the
    end is a different password -- which is exactly how a day went missing
    here once already.
    """
    done = subprocess.run(
        ["gcloud", "secrets", "versions", "access", "latest",
         f"--secret={name}"],
        capture_output=True,
        text=True,
        shell=sys.platform == "win32",
    )
    if done.returncode != 0:
        raise SystemExit(
            f"Could not read the secret {name!r}:\n{done.stderr.strip()}"
        )
    value = done.stdout.strip()
    if not value:
        raise SystemExit(f"The secret {name!r} is empty.")
    return value


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", default=DEFAULT_BASE)
    parser.add_argument("--db-host", default=DEFAULT_HOST)
    parser.add_argument("--db-user", default=DEFAULT_USER)
    parser.add_argument("--secret", default=DEFAULT_SECRET)
    parser.add_argument(
        "--out",
        default=None,
        help="write the output here as UTF-8; omitted, it goes to stdout",
    )
    args = parser.parse_args(argv)

    env = dict(os.environ)
    env.update(
        MYSQL_HOST=args.db_host,
        MYSQL_PORT="3306",
        MYSQL_USER=args.db_user,
        MYSQL_PASSWORD=secret(args.secret),
        MYSQL_DATABASE="nutrition_rec",
        # The child prints Vietnamese food names. Without this it dies with
        # `UnicodeEncodeError` the moment its output is redirected, which on
        # Windows is every time.
        PYTHONIOENCODING="utf-8",
    )

    command = [
        sys.executable, "-I", "-u",
        str(ROOT / "tools" / "smoke_backend.py"),
        "--base", args.base,
    ]

    print(f"API      {args.base}")
    print(f"database {args.db_user}@{args.db_host}  (password from "
          f"Secret Manager, not shown)")
    print()

    if args.out is None:
        return subprocess.call(command, env=env, cwd=str(ROOT))

    # Written here rather than with a shell redirect, because PowerShell's
    # `>` writes UTF-16 and one run produced a file nothing could read
    # back.
    #
    # Line by line, and flushed each time. The first version of this
    # collected the whole run and wrote it at the end, which meant the
    # file sat at 0 bytes for twenty minutes and there was no way to tell
    # a slow run from a dead one.
    out = Path(args.out)
    with out.open("w", encoding="utf-8", newline="\n") as f:
        child = subprocess.Popen(
            command, env=env, cwd=str(ROOT),
            stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
            text=True, encoding="utf-8", errors="replace", bufsize=1,
        )
        assert child.stdout is not None
        lines = 0
        for line in child.stdout:
            f.write(line)
            f.flush()
            lines += 1
        code = child.wait()
    print(f"Output written to {out} ({lines} lines)")
    return code


if __name__ == "__main__":
    raise SystemExit(main())
