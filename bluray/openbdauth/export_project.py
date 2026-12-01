#!/usr/bin/env python3
"""Headless export of an OpenBDAuth disc project (JSON) to a BDMV folder or an ISO.

Usage: export_project.py <OpenBDAuth dir> <project.json> <output dir> [folder|iso]
Needs tsMuxeR and ffmpeg on PATH (or in OpenBDAuth's tools/<platform>/).
"""
import os
import sys

obda_dir, project_json, out_dir, fmt = sys.argv[1], sys.argv[2], sys.argv[3], (sys.argv[4] if len(sys.argv) > 4 else "folder")
sys.path.insert(0, obda_dir)

from core.disc_adapter import build_export_plan  # noqa: E402
from core.disc_model import load_disc_project  # noqa: E402
from modules.disc_export import export_disc  # noqa: E402

project = load_disc_project(project_json)
os.makedirs(out_dir, exist_ok=True)
project.settings.output_path = out_dir
project.settings.export_format = fmt
plan = build_export_plan(project)
ok, message = export_disc(plan.project_state, lambda m: print("  ", m), lambda p: None, plan.pages_specs)
print("OK" if ok else f"FAILED: {message}")
sys.exit(0 if ok else 1)
