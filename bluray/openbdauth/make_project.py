#!/usr/bin/env python3
# SPDX-License-Identifier: MIT
# Copyright (C) 2026 Pedro Manso. MIT licence, see bluray/LICENSE-MIT.txt (this script imports OpenBDAuth).
"""Builds the OpenBDAuth disc project (JSON, "bdauthmax-disc-graph" schema 2) for the test disc.

OpenBDAuth has no CLI, but its project model (core/disc_model.py) is plain Python and serialises to JSON,
so we generate the project with its own classes and export it headlessly (see export_project.py).

Menu tree: Main (PLAY ALL, VIAJE, BODA, CHAPTERS, AUDIO) -> Chapters (thumbnails) / Audio.
The chapter menu is a picture we compose ourselves (thumbnails + labels) with line "shape" buttons placed
over it; this is how OpenBDAuth is meant to be used: the look comes from our own background image.

Usage: make_project.py <OpenBDAuth dir> <work dir> <project.json>
"""
import os
import subprocess
import sys

obda_dir, work, out_json = sys.argv[1:4]
sys.path.insert(0, obda_dir)

from PIL import Image, ImageDraw, ImageFont  # noqa: E402
from core.disc_edit import starter_project, add_film, add_nav_button, add_button, add_menu  # noqa: E402
from core.disc_model import (BUTTON_AUDIO, BUTTON_CHAPTER, STYLE_SHAPE, STYLE_TEXT, Chapter, MenuButton,  # noqa: E402
                             Track, new_id)
from core import menu_layout  # noqa: E402

SRC, ENC, SHOTS = (os.path.join(work, d) for d in ("src", "enc", "thumbs_obda"))
os.makedirs(SHOTS, exist_ok=True)
FONT = "/usr/share/fonts/noto/NotoSans-Bold.ttf"


def thumb(name, second, idx):
    path = os.path.join(SHOTS, f"{name}_{idx}.png")
    subprocess.run(["ffmpeg", "-loglevel", "error", "-y", "-ss", str(second), "-i", os.path.join(SRC, f"{name}.mkv"),
                    "-frames:v", "1", "-vf", "scale=320:180", path], check=True)
    return path


# --- films ---------------------------------------------------------------------------------------------
graph = starter_project("en")
graph.settings.project_name = "MUNINN_TEST"
graph.settings.disc_title = "Muninn test disc"
graph.settings.export_format = "folder"
main = graph.main_menu

viaje = graph.films[0]
viaje.name = "Viaje"
viaje.video_base = os.path.join(ENC, "viaje.264")
viaje.fps = 23.976
viaje.audio_tracks = [Track(id="v_a1", path=os.path.join(ENC, "viaje_a1.ac3"), lang="spa"),
                      Track(id="v_a2", path=os.path.join(ENC, "viaje_a2.ac3"), lang="spa")]
viaje.chapters = [Chapter(id=f"v_c{i}", time=f"00:00:{i * 15:02d}.000", name=f"Viaje {i + 1}") for i in range(4)]

boda = add_film(graph, "Boda", (720.0, 200.0))
boda.video_base = os.path.join(ENC, "boda.264")
boda.fps = 23.976
boda.audio_tracks = [Track(id="b_a1", path=os.path.join(ENC, "boda_a1.ac3"), lang="spa"),
                     Track(id="b_a2", path=os.path.join(ENC, "boda_a2.ac3"), lang="spa")]
boda.chapters = [Chapter(id=f"b_c{i}", time=f"00:00:{i * 15:02d}.000", name=f"Boda {i + 1}") for i in range(3)]

# "Play all" = Viaje, then Boda (film -> film jump). OpenBDAuth has no separate "play all" object, so the
# VIAJE button also continues into Boda when the film ends (see EVALUATION.md).
viaje.end_target = boda.id

# --- main menu -------------------------------------------------------------------------------------------
bg = os.path.join(SRC, "menu_bg.png")
main.name = "Main"
main.background.image = bg
main.background.duration = 30.0
main.button_style.kind = STYLE_TEXT
main.buttons = []
add_nav_button(graph, main.id, "PLAY ALL", viaje.id)
add_nav_button(graph, main.id, "VIAJE", viaje.id)
add_nav_button(graph, main.id, "BODA", boda.id)

# --- chapter menu with thumbnails ------------------------------------------------------------------------
chapters_menu = add_menu(graph, "Chapters", (320.0, 300.0))
chapters_menu.buttons = []   # add_menu() pre-creates a BACK button; we place our own
canvas = Image.open(bg).convert("RGB").resize((1920, 1080))
draw = ImageDraw.Draw(canvas)
font = ImageFont.truetype(FONT, 40)
small = ImageFont.truetype(FONT, 30)
chapters_menu.background.image = os.path.join(SHOTS, "chapters_bg.png")
chapters_menu.background.duration = 30.0
chapters_menu.button_style.kind = STYLE_SHAPE
chapters_menu.button_style.shape = "line"
chapters_menu.button_style.width = 320
chapters_menu.button_style.height = 8
chapters_menu.default_film_id = viaje.id
cells = [(viaje, i) for i in range(4)] + [(boda, i) for i in range(3)]
for n, (film, i) in enumerate(cells):
    row, col = (0, i) if film is viaje else (1, i)
    x, y = 190 + col * 400, 240 + row * 300
    canvas.paste(Image.open(thumb(film.name.lower(), i * 15 + 1, i)), (x, y))
    draw.text((x + 160, y + 205), film.chapters[i].name, font=small, fill="white", anchor="mm")
    add_button(chapters_menu, MenuButton(id=new_id("btn"), kind=BUTTON_CHAPTER, film_id=film.id,
                                         content_ref=film.chapters[i].id, position=[x, y + 220], size=[320, 8]))
draw.text((1700, 990), "Back", font=small, fill="white", anchor="mm")
canvas.save(chapters_menu.background.image)
back = add_nav_button(graph, chapters_menu.id, "Back", main.id)
back.position, back.size = [1540, 1010], [320, 8]
add_nav_button(graph, main.id, "CHAPTERS", chapters_menu.id)

# --- audio menu (text buttons, one per track of each title) ----------------------------------------------
audio_menu = add_menu(graph, "Audio", (320.0, 500.0))
audio_menu.buttons = []
audio_menu.background.image = bg
audio_menu.background.duration = 30.0
audio_menu.button_style.kind = STYLE_TEXT
audio_menu.default_film_id = viaje.id
for film, labels in ((viaje, ("VIAJE: MUSICA", "VIAJE: ORIGINAL")), (boda, ("BODA: MUSICA", "BODA: ORIGINAL"))):
    for track, label in zip(film.audio_tracks, labels):
        add_button(audio_menu, MenuButton(id=new_id("btn"), kind=BUTTON_AUDIO, film_id=film.id,
                                          content_ref=track.id, label=label))
add_nav_button(graph, audio_menu.id, "BACK", main.id)
menu_layout.arrange(audio_menu, audio_menu.buttons)
add_nav_button(graph, main.id, "AUDIO", audio_menu.id)
menu_layout.arrange(main, main.buttons)

graph.save_to_file(out_json)
print("project written:", out_json)
