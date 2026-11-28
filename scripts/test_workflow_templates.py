#!/usr/bin/env python3
"""Check templates pin the supported action and binary versions safely."""

from __future__ import annotations

import json
import re
import sys
from pathlib import Path


ROOT = Path(__file__).resolve().parent.parent
ACTION_REFERENCE = "YELANDAOKONG/CrystalCode.Integrations.GitHub"


def fail(message: str) -> int:
    print(message, file=sys.stderr)
    return 1


def main() -> int:
    compatibility = json.loads((ROOT / "compatibility.json").read_text(encoding="utf-8"))
    integration_revision = compatibility["integrationRevision"]
    crystal_release = compatibility["crystalCodeRelease"]
    integration_release = compatibility["integrationRelease"]
    action = (ROOT / "action.yml").read_text(encoding="utf-8")
    if f"default: {crystal_release}" not in action or f"default: {integration_release}" not in action:
        return fail("Action defaults do not match compatibility.json.")

    templates = sorted((ROOT / "workflow-templates").glob("*.yml"))
    for path in templates:
        contents = path.read_text(encoding="utf-8")
        if "@master" in contents or re.search(r"(?m)^\s*pull_request_target\s*:", contents):
            return fail(f"Unsafe mutable or privileged workflow reference in {path.name}.")

        lines = contents.splitlines()
        action_steps = [index for index, line in enumerate(lines) if f"uses: {ACTION_REFERENCE}@" in line]
        if not action_steps:
            return fail(f"No integration Action found in {path.name}.")

        for index in action_steps:
            line = lines[index]
            if not re.search(r"@[0-9a-f]{40}\s*$", line) or not line.endswith(integration_revision):
                return fail(f"Action ref in {path.name} does not match the tested integration revision.")

            step_indent = len(line) - len(line.lstrip())
            body = []
            for following in lines[index + 1 :]:
                indent = len(following) - len(following.lstrip())
                if following.strip() and indent == step_indent and following.lstrip().startswith("-"):
                    break
                body.append(following)
            block = "\n".join(body)
            if f"crystal-version: {crystal_release}" not in block:
                return fail(f"Crystal Code version is not pinned in {path.name}.")
            if f"integration-version: {integration_release}" not in block:
                return fail(f"Integration package version is not pinned in {path.name}.")

    print(f"Validated pinned Action and binary versions in {len(templates)} workflow templates.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
