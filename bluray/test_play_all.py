# SPDX-License-Identifier: MIT
# Copyright (C) 2026 Pedro Manso. MIT licence, see bluray/LICENSE-MIT.txt (this script imports OpenBDAuth).
"""Tests of the "Play all" playlist: python3 bluray/test_play_all.py (needs OpenBDAuth importable: MUNINN_OBDA or ~/projects/photostory-tools/OpenBDAuth)."""
import os
import struct
import sys
import tempfile
import unittest

here = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(here, "openbdauth"))
sys.path.insert(0, os.environ.get("MUNINN_OBDA", os.path.expanduser("~/projects/photostory-tools/OpenBDAuth")))

import play_all  # noqa: E402
from modules.bdsim.disc import read_playlist  # noqa: E402


def item(clip, seconds, rate=3, languages=("spa",), flags=0):
    """A PlayItem with one H.264 1080 video and some AC-3 tracks."""
    streams = struct.pack(">BBH6x", 9, 1, 0x1011) + bytes([5, 0x1B, 0x60 | rate, 0, 0, 0])
    for i, language in enumerate(languages):
        streams += struct.pack(">BBH6x", 9, 1, 0x1100 + i) + bytes([5, 0x81, 0x61]) + language.encode("ascii")
    table = struct.pack(">HBBBBBBB5x", 0, 1, len(languages), 0, 0, 0, 0, 0) + streams
    table = struct.pack(">H", len(table)) + table
    body = clip.encode("ascii") + b"M2TS" + struct.pack(">HBII", flags | 6, 0, 45000, 45000 + seconds * 45000) + bytes(8) + struct.pack(">BBH", 0, 0, 0) + table
    return struct.pack(">H", len(body)) + body


def playlist(items, marks):
    head = b"MPLS0200" + bytes(32) + struct.pack(">I", 14) + bytes(14)
    body = struct.pack(">HHH", 0, len(items), 0) + b"".join(items)
    out = bytearray(head + struct.pack(">I", len(body)) + body)
    out[8:12] = struct.pack(">I", len(head))
    out[12:16] = struct.pack(">I", len(out))
    body = struct.pack(">H", len(marks)) + b"".join(struct.pack(">BBHIHI", 0, 1, i, 45000 + t * 45000, 0xFFFF, 0) for i, t in marks)
    return bytes(out + struct.pack(">I", len(body)) + body)


def as_a_player_reads_it(data):
    with tempfile.TemporaryDirectory() as folder:
        path = os.path.join(folder, "00004.mpls")
        with open(path, "wb") as f:
            f.write(data)
        return read_playlist(path, 4)


class PlayAllTests(unittest.TestCase):
    def setUp(self):
        self.wedding = playlist([item("00000", 60, languages=("spa", "eng"))], [(0, 0), (0, 20)])
        self.trip = playlist([item("00003", 30)], [(0, 0), (0, 5), (0, 9)])

    def test_the_films_in_a_row_with_their_times_and_chapters(self):
        joined = play_all.join_playlists([self.wedding, self.trip])
        read = as_a_player_reads_it(joined)
        self.assertEqual([i.clip for i in read.items], ["00000", "00003"])
        self.assertEqual(read.duration_sec, 90)
        self.assertEqual([[s.lang for s in i.streams if s.kind == "audio"] for i in read.items], [["spa", "eng"], ["spa"]])
        self.assertEqual([(m.item_ref, m.time // 45000 - 1) for m in read.marks], [(0, 0), (0, 20), (1, 0), (1, 5), (1, 9)])
        parts = play_all._Playlist(joined)
        # every film is a clip with its own clock: never joined as if they were one
        self.assertEqual([struct.unpack(">H", i[11:13])[0] & 0xF for i in parts.items], [1, 1])
        # everything else of each film is what it had
        self.assertEqual([i[13:] for i in parts.items], [play_all._Playlist(p).items[0][13:] for p in (self.wedding, self.trip)])

    def test_the_addresses_lead_to_each_part(self):
        joined = play_all.join_playlists([self.wedding, self.trip])
        lists, marks, extension = struct.unpack(">III", joined[8:20])
        self.assertEqual(lists + 4 + struct.unpack(">I", joined[lists:lists + 4])[0], marks)
        self.assertEqual(marks + 4 + struct.unpack(">I", joined[marks:marks + 4])[0], len(joined))
        self.assertEqual(extension, 0)

    def test_too_many_chapters_leave_the_start_of_each_film(self):
        many = playlist([item("00000", 60)], [(0, t % 60) for t in range(600)])
        parts = play_all._Playlist(play_all.join_playlists([many, many]))
        self.assertEqual([struct.unpack(">H", m[2:4])[0] for m in parts.marks], [0, 1])

    def test_films_of_another_rate_are_told_apart(self):
        self.assertTrue(play_all.same_video([self.wedding, self.trip]))
        self.assertFalse(play_all.same_video([self.wedding, playlist([item("00003", 30, rate=2)], [(0, 0)])]))

    def test_playlists_that_cannot_be_joined_are_refused(self):
        with self.assertRaises(ValueError):
            play_all.join_playlists([self.wedding, b"MPLS0300" + self.trip[8:]])
        with self.assertRaises(ValueError):
            play_all.join_playlists([self.wedding, b"INDX" + self.trip[4:]])


if __name__ == "__main__":
    unittest.main()
