# SPDX-License-Identifier: MIT
# Copyright (C) 2026 Pedro Manso. MIT licence, see bluray/LICENSE-MIT.txt (this script imports OpenBDAuth).
"""The "Play all" title of a disc with several films, without storing any film twice (OpenBDAuth 1.40.1, patched at run time: nothing in its folder is edited).

A film of OpenBDAuth is always a video of its own, and its end leads to one place only, so on its own it can only play all the films in a row
from a second copy of them. Muninn's project carries instead one more film, last, called ``play_all`` and **without a video**: OpenBDAuth gives
it a title, a menu button and nothing to mux. ``apply()`` writes the playlist of that title just before the menus are made (when the clips and
playlists of the films are already there), so OpenBDAuth copies it to BACKUP and corrects it like the others:

* the films have the same video format (the usual case): one playlist with a PlayItem per film, all of them pointing at the clips of the films, and
  the chapter marks of every film. The player shows one long title, and the chapter keys go from one film to the next;
* the formats differ (24 and 25 frames per second, say): how players take that inside one playlist is not known, so the title plays the playlists of
  the films one after the other.
"""
import os
import struct

PLAY_ALL_ID = "play_all"  # ObdaProject.PlayAllId

_CONNECTION_NOT_SEAMLESS = 1  # every film is a clip with its own clock (and perhaps other audio tracks): the next one starts afresh
_MAX_MARKS = 999
_MARK_BYTES = 14


class _Playlist:
    """The parts of an MPLS file that joining needs. ``items`` and ``marks`` are the raw records, a PlayItem with its two length bytes."""

    def __init__(self, data):
        if data[:4] != b"MPLS":
            raise ValueError(f"unexpected playlist header {data[:8]!r}")
        start, marks_start, ext_start = struct.unpack(">III", data[8:20])
        self.version = data[4:8]
        self.head = data[:start]  # header and AppInfoPlayList
        count, subpaths = struct.unpack(">HH", data[start + 6:start + 10])
        if subpaths:
            raise ValueError("a film playlist with sub paths cannot be joined")
        self.items = []
        pos = start + 10
        for _ in range(count):
            end = pos + 2 + struct.unpack(">H", data[pos:pos + 2])[0]
            self.items.append(data[pos:end])
            pos = end
        count = struct.unpack(">H", data[marks_start + 4:marks_start + 6])[0]
        first = marks_start + 6
        self.marks = [data[first + i * _MARK_BYTES:first + (i + 1) * _MARK_BYTES] for i in range(count)]
        self.extension = b""  # its addresses are relative to its own start, so it can be moved
        if ext_start:
            self.extension = data[ext_start:ext_start + 4 + struct.unpack(">I", data[ext_start:ext_start + 4])[0]]


def video_attributes(data):
    """The attributes (codec, picture size, frame rate, colour) of the main video of each PlayItem."""
    result = []
    for item in _Playlist(data).items:
        entry = 2 + 32 + 16  # length, fixed part of the PlayItem, head of its STN_table: the first stream entry is the video
        attributes = entry + 1 + item[entry]
        result.append(item[attributes + 1:attributes + 1 + item[attributes]])
    return result


def same_video(playlists):
    return len({attributes for data in playlists for attributes in video_attributes(data)}) == 1


def join_playlists(playlists):
    """One playlist (MPLS file) that plays the given ones in a row: their PlayItems, with their in and out times and streams, and their chapter marks."""
    parts = [_Playlist(data) for data in playlists]
    if len({p.version for p in parts}) != 1:
        raise ValueError("playlists of different BD-ROM versions cannot be joined")

    items, marks, film_starts = [], [], []
    for part in parts:
        moved = [mark[:2] + struct.pack(">H", struct.unpack(">H", mark[2:4])[0] + len(items)) + mark[4:] for mark in part.marks]
        marks += moved
        film_starts += moved[:1]
        for item in part.items:
            item = bytearray(item)
            flags = struct.unpack(">H", item[11:13])[0]
            item[11:13] = struct.pack(">H", (flags & 0xFFF0) | _CONNECTION_NOT_SEAMLESS)
            items.append(bytes(item))
    if len(marks) > _MAX_MARKS:
        marks = film_starts

    body = struct.pack(">HHH", 0, len(items), 0) + b"".join(items)
    out = bytearray(parts[0].head)
    out += struct.pack(">I", len(body)) + body
    out[12:16] = struct.pack(">I", len(out))
    body = struct.pack(">H", len(marks)) + b"".join(marks)
    out += struct.pack(">I", len(body)) + body
    out[16:20] = bytes(4)
    if parts[0].extension:
        out += bytes(-len(out) % 4)
        out[16:20] = struct.pack(">I", len(out))
        out += parts[0].extension
    return bytes(out)


def _read(path):
    with open(path, "rb") as f:
        return f.read()


def apply(project):
    """Patch the OpenBDAuth modules already importable on sys.path when the project (core.disc_model) has a "Play all" title; without one nothing changes."""
    films = len(project.films) - 1
    if films < 1 or project.films[-1].id != PLAY_ALL_ID:
        return
    if project.films[-1].video_base:
        raise ValueError(f"the film {PLAY_ALL_ID} must not have a video")

    import modules.menu_author as menu_author
    from modules.bdmv.movie_object_generator import cmd_jump_object, cmd_play_playlist

    title = films + 1
    original = menu_author.inject_menu_into_bdmv

    def inject(bdmv_dir, *args, **kwargs):
        folder = os.path.join(bdmv_dir, "PLAYLIST")
        # OpenBDAuth renames the playlist of the first film to 00001 while it makes the menus
        playlists = [_read(os.path.join(folder, f"{0 if film == 1 else film:05d}.mpls")) for film in range(1, title)]
        joined = same_video(playlists)
        with open(os.path.join(folder, f"{title:05d}.mpls"), "wb") as f:
            f.write(join_playlists(playlists if joined else playlists[:1]))
        if not joined:
            rest = [cmd_play_playlist(film) for film in range(2, title)]
            kwargs["title_ends"] = {**(kwargs.get("title_ends") or {}), title: rest + [cmd_jump_object(1)]}
        kwargs["num_titles"] = title  # OpenBDAuth counts only the films with a video
        print(f"   Play all: {films} films, " + ("one playlist" if joined else "their playlists in a row (the video formats differ)"))
        return original(bdmv_dir, *args, **kwargs)

    menu_author.inject_menu_into_bdmv = inject
