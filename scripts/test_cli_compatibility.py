#!/usr/bin/env python3
"""Check the supported Crystal Code release exposes the CLI contract we use."""

from __future__ import annotations

import json
import os
import subprocess
import sys
from pathlib import Path


def main() -> int:
    compatibility = json.loads(Path("compatibility.json").read_text(encoding="utf-8"))
    expected_revision = compatibility["crystalCodeRevision"]
    executable = os.environ.get("CRYSTAL_CODE_EXECUTABLE")
    if not executable:
        print("CRYSTAL_CODE_EXECUTABLE is required.", file=sys.stderr)
        return 1

    version = subprocess.run(
        [executable, "--version"], check=False, capture_output=True, text=True
    )
    if version.returncode != 0 or expected_revision not in version.stdout + version.stderr:
        print(f"Expected Crystal Code build {expected_revision}.", file=sys.stderr)
        return 1

    help_result = subprocess.run(
        [executable, "run", "--help"], check=False, capture_output=True, text=True
    )
    help_text = help_result.stdout + help_result.stderr
    if help_result.returncode != 0:
        print("Could not read the crystal run CLI help.", file=sys.stderr)
        return 1

    options = (
        "--format",
        "--home",
        "--workspace",
        "--workspace-trust",
        "--duration",
        "--model-calls",
        "--tool-calls",
        "--bash-timeout",
        "--skills",
        "--plugins",
        "--external-tools",
        "--rules",
        "--prompt-set",
        "--prompt-attachments",
        "--prompt-attachment",
        "--plan",
        "--work",
        "--disable-tool",
    )
    missing = [option for option in options if option not in help_text]
    if missing:
        print(f"Crystal Code CLI is missing required options: {', '.join(missing)}", file=sys.stderr)
        return 1

    smoke = subprocess.run(
        [executable, "run", "--format", "json"],
        check=False,
        capture_output=True,
        input="",
        text=True,
        timeout=30,
    )
    if smoke.returncode != 1 or smoke.stdout.strip() or "Pass a task" not in smoke.stderr:
        print("Crystal Code did not reject a missing task using the expected CLI contract.", file=sys.stderr)
        return 1

    print(f"Crystal Code {compatibility['crystalCodeRelease']} CLI contract is compatible.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
