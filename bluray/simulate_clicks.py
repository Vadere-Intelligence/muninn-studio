#!/usr/bin/env python3
# SPDX-License-Identifier: MIT
# Copyright (C) 2026 Pedro Manso. MIT licence, see bluray/LICENSE-MIT.txt (this script imports OpenBDAuth).
"""Presses every button of every reachable menu page in OpenBDAuth's HDMV simulator and reports what starts.

Works on any BDMV disc (it only reads index/MovieObject/playlists/IG streams), so it is used for the discs of
all tools. For each button that starts a film it prints the playlist, the start chapter mark and the audio
track selected (PSR1) at that moment; for navigation buttons the menu/page it lands on.

Usage: simulate_clicks.py <OpenBDAuth dir> <iso | BDMV folder>
"""
import os
import sys

obda_dir, disc_path = sys.argv[1:3]
sys.path.insert(0, obda_dir)

from modules.bdsim.disc import load_disc  # noqa: E402
from modules.bdsim.hdmv import PSR_PRIMARY_AUDIO  # noqa: E402
from modules.bdsim.player import Player, STATE_FILM, STATE_MENU  # noqa: E402
from modules.bdsim.source import mounted_iso  # noqa: E402


def explore(disc):
    start = Player(disc, tv_3d=False, player_3d=False)
    start.insert_disc()
    seen = {start.snapshot()}
    queue = [(start, ["disc"])]
    results = []
    while queue:
        player, path = queue.pop(0)
        for button in player.valid_buttons():
            child = player.copy()
            child.activate_button(button.button_id)
            step = path + [f"pl{player.regs.psr[7]:05d}/page{player.regs.psr[11]}/btn{button.button_id}"]
            if child.state == STATE_FILM:
                results.append((" > ".join(step[1:]), f"FILM playlist {child.playlist_id:05d} mark {child.start_mark}"
                                f" audio(PSR1)={child.regs.psr[PSR_PRIMARY_AUDIO]}"))
            elif child.state == STATE_MENU:
                key = child.snapshot()
                if key not in seen:
                    seen.add(key)
                    queue.append((child, step))
                    results.append((" > ".join(step[1:]), f"menu playlist {child.regs.psr[7]:05d} page {child.regs.psr[11]}"))
            else:
                results.append((" > ".join(step[1:]), f"state {child.state}"))
    return results


disc_path = os.path.abspath(disc_path)
if os.path.isfile(disc_path):
    with mounted_iso(disc_path) as folder:
        rows = explore(load_disc(folder))
else:
    rows = explore(load_disc(disc_path))
for path, outcome in rows:
    print(f"{path:60s} -> {outcome}")
