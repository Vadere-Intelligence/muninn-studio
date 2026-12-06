#!/usr/bin/env python3
# SPDX-License-Identifier: MIT
# Copyright (C) 2026 Pedro Manso. MIT licence, see bluray/LICENSE-MIT.txt (this script imports OpenBDAuth).
"""Runs OpenBDAuth's disc simulator (2D television) on an ISO or BDMV folder and prints one JSON line:
{"states", "titles", "titles_reached", "errors", "warnings", "hints"}. Exit code: 0 = no errors, 1 = errors, 2 = disc unreadable.

Usage: simulate.py <OpenBDAuth dir> <iso | BDMV folder>
"""
import json
import os
import sys

obda_dir, disc_path = sys.argv[1:3]
sys.path.insert(0, obda_dir)

from modules.bdsim.disc import DiscReadError, load_disc  # noqa: E402
from modules.bdsim.explore import explore  # noqa: E402
from modules.bdsim.source import mounted_iso  # noqa: E402


def run(folder):
    disc = load_disc(folder)
    report = explore(disc, tv_3d=False)
    by_level = {"fehler": [], "warnung": [], "hinweis": []}
    for finding in report.findings:
        text = finding.text + (("  [" + " > ".join(finding.path) + "]") if finding.path else "")
        by_level.setdefault(finding.level, []).append(text)
    return {
        "states": report.states,
        "titles": len(disc.index.titles),
        "titles_reached": sorted(report.titles_reached),
        "errors": by_level["fehler"],
        "warnings": by_level["warnung"],
        "hints": by_level["hinweis"],
    }


try:
    disc_path = os.path.abspath(disc_path)
    if os.path.isfile(disc_path):
        with mounted_iso(disc_path) as folder:
            result = run(folder)
    else:
        result = run(disc_path)
except DiscReadError as ex:
    print(json.dumps({"states": 0, "titles": 0, "titles_reached": [], "errors": [str(ex)], "warnings": [], "hints": []}))
    sys.exit(2)
print(json.dumps(result, ensure_ascii=False))
sys.exit(1 if result["errors"] else 0)
