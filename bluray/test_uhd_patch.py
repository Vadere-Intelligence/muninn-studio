# SPDX-License-Identifier: MIT
# Copyright (C) 2026 Pedro Manso. MIT licence, see bluray/LICENSE-MIT.txt (this script imports OpenBDAuth).
"""Tests of the UHD file converters: python3 bluray/test_uhd_patch.py (needs OpenBDAuth importable: MUNINN_OBDA or ~/projects/photostory-tools/OpenBDAuth)."""
import os
import struct
import sys
import unittest

here = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(here, "openbdauth"))
sys.path.insert(0, os.environ.get("MUNINN_OBDA", os.path.expanduser("~/projects/photostory-tools/OpenBDAuth")))

import uhd_patch  # noqa: E402
from modules.bdmv.index_generator import build_index_bdmv  # noqa: E402
from modules.mpls.mpls_generator import build_menu_mpls  # noqa: E402


class UhdPatchTests(unittest.TestCase):
    def test_rate_codes(self):
        self.assertEqual(uhd_patch.video_attr_byte(25.0), 0x83)
        self.assertEqual(uhd_patch.video_attr_byte(23.976), 0x81)
        self.assertEqual(uhd_patch.video_attr_byte(59.94), 0x87)
        with self.assertRaises(ValueError):
            uhd_patch.rate_code(30.0)

    def test_menu_playlist_becomes_hevc_2160p_sdr(self):
        src = build_menu_mpls(fps=25.0)
        out = uhd_patch.convert_mpls(src, 25.0)
        self.assertEqual(out[:8], b"MPLS0300")
        self.assertIn(bytes([0x05, 0x24, 0x83, 0x01, 0x00, 0x00]), out)
        self.assertNotIn(b"\x05\x1b", out)
        ext = struct.unpack(">I", out[16:20])[0]
        self.assertEqual(ext, len(src) + (len(src) % 2))
        self.assertEqual(struct.unpack(">I", out[ext:ext + 4])[0], len(out) - ext - 4)
        self.assertEqual(out[ext + 0x18:ext + 0x18 + 4], struct.pack(">I", 0x20))
        self.assertEqual(uhd_patch.convert_mpls(out, 25.0), out)  # version 3 passes through

    def test_index_gets_uhd_extension(self):
        src = build_index_bdmv(num_titles=2)
        out = uhd_patch.convert_index(src)
        self.assertEqual(out[:8], b"INDX0300")
        ext = struct.unpack(">I", out[12:16])[0]
        self.assertEqual(ext % 4, 0)
        self.assertEqual(len(out), ext + 36)
        self.assertEqual(out[ext + 0x1c], 0x51)
        self.assertEqual(out[ext + 0x1e], 0x01)

    def test_other_files_only_change_version(self):
        self.assertEqual(uhd_patch.convert_clpi(b"HDMV0200" + b"x" * 8), b"HDMV0300" + b"x" * 8)
        self.assertEqual(uhd_patch.convert_mobj(b"MOBJ0200" + b"y" * 8), b"MOBJ0300" + b"y" * 8)


    def test_menu_clip_takes_the_language_of_the_disc_sound(self):
        english = {"films": [{"fps": 25.0, "audio_tracks": [{"id": "a1", "path": "a.ac3", "lang": "eng"}]}]}
        self.assertEqual(uhd_patch.disc_language(english), "eng")
        self.assertEqual(uhd_patch.disc_language({"films": [{"audio_tracks": [{"lang": ""}]}]}), "und")
        self.assertEqual(uhd_patch.disc_language({"films": []}), "und")
        meta = uhd_patch.menu_meta("bg.hevc", "bg.ac3", 25.0, uhd_patch.disc_language(english))
        self.assertIn('A_AC3, "bg.ac3", lang=eng', meta)
        self.assertNotIn("spa", meta)
        self.assertIn(" --blu-ray-v3 --maxbitrate=81700\n", meta)


if __name__ == "__main__":
    unittest.main()
