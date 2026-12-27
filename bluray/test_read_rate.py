# SPDX-License-Identifier: MIT
# Copyright (C) 2026 Pedro Manso. MIT licence, see bluray/LICENSE-MIT.txt (this script imports OpenBDAuth).
"""Tests of the read rate of a disc: python3 bluray/test_read_rate.py (needs OpenBDAuth importable: MUNINN_OBDA or ~/projects/photostory-tools/OpenBDAuth)."""
import contextlib
import io
import os
import sys
import tempfile
import unittest
from types import SimpleNamespace

here = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(here, "openbdauth"))
sys.path.insert(0, os.environ.get("MUNINN_OBDA", os.path.expanduser("~/projects/photostory-tools/OpenBDAuth")))

import read_rate  # noqa: E402

read_rate.apply()

import modules.disc_export as disc_export  # noqa: E402
import modules.menu_author as menu_author  # noqa: E402
from core.meta_builder import MetaBuilder  # noqa: E402


class ReadRateTests(unittest.TestCase):
    def test_every_film_is_held_to_what_a_player_has_to_supply(self):
        title = SimpleNamespace(video_base="film.264", fps="25", audio_tracks=[{"path": "a.ac3", "lang": "spa"}], chapters=["00:00:00.000"], subtitle_tracks=[])
        first = MetaBuilder(SimpleNamespace(project_name="Trip", titles=[title], fps="25")).generate_title_meta_content(title).split("\n")[0]
        self.assertTrue(first.startswith("MUXOPT --blu-ray --maxbitrate=48000 "), first)
        self.assertIn("--custom-chapters=", first)

    def test_the_menu_clips_too(self):
        with tempfile.TemporaryDirectory() as folder:
            meta = os.path.join(folder, "bg.meta")
            with open(meta, "w", encoding="utf-8") as f:
                f.write('MUXOPT --vbr --blu-ray\nV_MPEG4/ISO/AVC, "é.264"\n')
            done = menu_author.subprocess.run([sys.executable, "-c", "import sys; print(open(sys.argv[1], encoding='utf-8').read())".replace("sys.argv[1]", repr(meta))], stdout=menu_author.subprocess.PIPE)
            self.assertNotIn(b"maxbitrate", done.stdout)
            menu_author.subprocess.run([sys.executable, meta, folder], stderr=menu_author.subprocess.PIPE)
            with open(meta, encoding="utf-8") as f:
                self.assertEqual(f.read(), 'MUXOPT --vbr --blu-ray --maxbitrate=48000\nV_MPEG4/ISO/AVC, "é.264"\n')

    def test_what_the_muxer_says_of_late_pictures_is_told_for_every_clip(self):
        # tsMuxeR warns on the error output, and OpenBDAuth keeps to itself all the output of the menu clips and of every film but the first
        late = "Warning: with --maxbitrate=48000, 54 of 72 video pictures arrive after they are due, up to 2.18 s late."
        command = [sys.executable, "-c", f"import sys; print('Mux successful complete'); print({late!r}, file=sys.stderr)"]
        for module in (menu_author, disc_export):
            for options in ({}, {"text": True}):
                told = io.StringIO()
                with contextlib.redirect_stdout(told):
                    module.subprocess.run(command, stdout=module.subprocess.PIPE, stderr=module.subprocess.PIPE, check=True, **options)
                self.assertEqual(told.getvalue().strip(), late)


if __name__ == "__main__":
    unittest.main()
