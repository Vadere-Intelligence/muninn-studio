#!/usr/bin/env python3
# SPDX-License-Identifier: MIT
# Copyright (C) 2026 Pedro Manso. MIT licence, see bluray/LICENSE-MIT.txt (this script imports OpenBDAuth).
"""For every button of the main menu that starts a film, plays the film "to its end" in OpenBDAuth's HDMV simulator and follows
what happens next (end-of-playlist jumps) until the disc is back in a menu. Shows the chain of playlists, each with the clips it plays
(one per PlayItem), e.g. "Reproducir todo" playing the clips of the two films from playlist 3 before returning to the menu.

Usage: simulate_chain.py <OpenBDAuth dir> <iso | BDMV folder>
Prints one line per film-starting button: "btn1: pl3[00000 00003] > menu", "btn2: pl1[00000] > menu"...
"""
import os
import sys

obda_dir, disc_path = sys.argv[1:3]
sys.path.insert(0, obda_dir)

from modules.bdsim.disc import load_disc  # noqa: E402
from modules.bdsim.player import Player, STATE_FILM, STATE_MENU  # noqa: E402
from modules.bdsim.source import mounted_iso  # noqa: E402


def playlist(disc, player):
    return f"pl{player.playlist_id}[" + " ".join(item.clip for item in disc.playlists[player.playlist_id].items) + "]"


def chains(disc):
    start = Player(disc, tv_3d=False, player_3d=False)
    start.insert_disc()
    for button in start.valid_buttons():
        player = start.copy()
        player.activate_button(button.button_id)
        if player.state != STATE_FILM:
            continue
        steps = [playlist(disc, player)]
        for _ in disc.playlists:
            player.playlist_end()
            if player.state == STATE_FILM:
                steps.append(playlist(disc, player))
            else:
                steps.append("menu" if player.state == STATE_MENU else f"state{player.state}")
                break
        print(f"btn{button.button_id}: " + " > ".join(steps))


disc_path = os.path.abspath(disc_path)
if os.path.isfile(disc_path):
    with mounted_iso(disc_path) as folder:
        chains(load_disc(folder))
else:
    chains(load_disc(disc_path))
