#!/usr/bin/env python3
# SPDX-License-Identifier: MIT
# Copyright (C) 2026 Pedro Manso. MIT licence, see bluray/LICENSE-MIT.txt (this script imports OpenBDAuth).
"""Headless export of an OpenBDAuth disc project (JSON) to a BDMV folder or an ISO.

Usage: export_project.py <OpenBDAuth dir> <project.json> <output dir> [folder|iso]
Needs tsMuxeR and ffmpeg on PATH (or in OpenBDAuth's tools/<platform>/).
"""
import os
import sys

obda_dir, project_json, out_dir, fmt = sys.argv[1], sys.argv[2], sys.argv[3], (sys.argv[4] if len(sys.argv) > 4 else "folder")
# The folder of this script is added by hand: Python leaves it out in isolated mode and in the embeddable build the Windows installer carries.
sys.path[:0] = [obda_dir, os.path.dirname(os.path.abspath(__file__))]

import play_all  # noqa: E402
from core.disc_adapter import build_export_plan  # noqa: E402
from core.disc_model import load_disc_project  # noqa: E402
from modules.disc_export import export_disc  # noqa: E402

project = load_disc_project(project_json)
if os.environ.get("MUNINN_UHD") == "1":
    # Ultra HD Blu-ray: HEVC films and menus, BD-ROM version 3 files (see uhd_patch.py and bluray/UHD.md)
    import uhd_patch  # noqa: E402

    import json  # noqa: E402

    raw = json.load(open(project_json, encoding="utf-8"))
    uhd_patch.apply(float(raw["films"][0]["fps"]), uhd_patch.disc_language(raw))
else:
    import read_rate  # noqa: E402

    read_rate.apply()
play_all.apply(project)
os.makedirs(out_dir, exist_ok=True)
project.settings.output_path = out_dir
project.settings.export_format = fmt
plan = build_export_plan(project)
on_ready = None
if os.environ.get("MUNINN_UHD") == "1" and os.environ.get("MUNINN_UHD_REPORT"):
    # Called when the BDMV folder is complete, before the ISO is made (and the folder removed).
    on_ready = lambda dest: uhd_patch.write_report(os.path.join(dest, "BDMV"), os.environ["MUNINN_UHD_REPORT"])  # noqa: E731
ok, message = export_disc(plan.project_state, lambda m: print("  ", m), lambda p: None, plan.pages_specs, on_ready)
print("OK" if ok else f"FAILED: {message}")
sys.exit(0 if ok else 1)
