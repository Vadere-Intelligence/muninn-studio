# SPDX-License-Identifier: MIT
# Copyright (C) 2026 Pedro Manso. MIT licence, see bluray/LICENSE-MIT.txt (this script imports OpenBDAuth).
"""Holds a Blu-ray to the rate a player has to read it at, applied at run time (nothing in the OpenBDAuth folder is edited).

A Blu-ray player has to read 48 Mbit/s of transport stream. The films average far less than that, but without a ceiling tsMuxeR writes every picture in
one go, at more than twice the rate, and the big ones (a photo that comes in) can leave a player short. With ``--maxbitrate`` the same bytes are
spread: the pictures still arrive before they are due. An Ultra HD disc has another limit, which ``uhd_patch`` sets.
"""
import subprocess

LIMIT_KBPS = 48000


def pass_on(muxed):
    """Prints what tsMuxeR says of pictures that arrive late: OpenBDAuth writes down only the output of the first film, and Muninn has to know it of all."""
    for said in (muxed.stderr or "", muxed.stdout or ""):
        for line in (said.decode("utf-8", "replace") if isinstance(said, bytes) else said).splitlines():
            if "arrive after they are due" in line:
                print("  ", line.strip(), flush=True)
    return muxed


class Heard:
    """``subprocess`` as a module of OpenBDAuth sees it, with the warnings of the muxer passed on."""

    def __getattr__(self, name):
        return getattr(subprocess, name)

    @staticmethod
    def run(command, *args, **options):
        return pass_on(subprocess.run(command, *args, **options))


class _Held(Heard):
    """The same for ``menu_author``: the menu clips are muxed there with a meta file whose text is fixed."""

    @staticmethod
    def run(command, *args, **options):
        if len(command) == 3 and str(command[1]).endswith(".meta"):
            with open(command[1], encoding="utf-8") as f:
                first, end, rest = f.read().partition("\n")
            with open(command[1], "w", encoding="utf-8") as f:
                f.write(f"{first} --maxbitrate={LIMIT_KBPS}{end}{rest}")
        return Heard.run(command, *args, **options)


def apply():
    import core.meta_builder as meta_builder
    import modules.disc_export as disc_export
    import modules.menu_author as menu_author

    original_meta = meta_builder.MetaBuilder.generate_title_meta_content

    def held_meta(self, title, sup_dir=None):
        return original_meta(self, title, sup_dir=sup_dir).replace("MUXOPT --blu-ray", f"MUXOPT --blu-ray --maxbitrate={LIMIT_KBPS}", 1)

    meta_builder.MetaBuilder.generate_title_meta_content = held_meta
    menu_author.subprocess = _Held()
    disc_export.subprocess = Heard()
