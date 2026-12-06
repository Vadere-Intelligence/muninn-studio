#!/usr/bin/env python3
# SPDX-License-Identifier: MIT
# Copyright (C) 2026 Pedro Manso. MIT licence, see bluray/LICENSE-MIT.txt (this script imports OpenBDAuth).
"""Renders every HDMV menu page of a finished disc to PNG, using OpenBDAuth's disc reader.

For each menu playlist it grabs a video frame and draws the IG buttons on top (normal state, the
default-selected button in its "selected" state). It lets us review a menu without a player.

Usage: render_menu_pages.py <OpenBDAuth dir> <iso | BDMV folder> <output dir>
"""
import os
import subprocess
import sys

openbdauth_dir, disc_path, out_dir = sys.argv[1:4]
sys.path.insert(0, openbdauth_dir)

from PIL import Image  # noqa: E402
from modules.bdsim.disc import load_disc  # noqa: E402
from modules.bdsim.graphics import ButtonImages  # noqa: E402
from modules.bdsim.source import mounted_iso  # noqa: E402


def render(disc, out_dir):
    os.makedirs(out_dir, exist_ok=True)
    for playlist_id, comp in sorted(disc.compositions.items()):
        playlist = disc.playlists[playlist_id]
        clip = os.path.join(disc.bdmv_dir, "STREAM", f"{playlist.items[0].clip}.m2ts")
        frame_path = os.path.join(out_dir, f"frame_{playlist_id:05d}.png")
        subprocess.run(["ffmpeg", "-loglevel", "error", "-y", "-ss", "1", "-i", clip, "-frames:v", "1",
                        "-vf", "scale=1920:1080", frame_path], check=False)
        images = ButtonImages(comp)
        for page in comp.pages:
            base = Image.open(frame_path).convert("RGBA") if os.path.exists(frame_path) \
                else Image.new("RGBA", (comp.width, comp.height), (40, 40, 40, 255))
            for button in page.buttons():
                state = button.selected if button.button_id == page.default_selected_button else button.normal
                rgba = images.rgba(state[0], page.palette_id)
                if rgba is None:
                    continue
                width, height, data = rgba
                layer = Image.frombytes("RGBA", (width, height), data)
                base.alpha_composite(layer, (button.x, button.y))
            target = os.path.join(out_dir, f"menu_{playlist_id:05d}_page{page.page_id}.png")
            base.convert("RGB").save(target)
            print(f"{target}: {len(page.buttons())} buttons")


disc_path = os.path.abspath(disc_path)
if os.path.isfile(disc_path):
    with mounted_iso(disc_path) as folder:
        render(load_disc(folder), out_dir)
else:
    render(load_disc(disc_path), out_dir)
