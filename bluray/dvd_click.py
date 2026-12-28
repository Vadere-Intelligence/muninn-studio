#!/usr/bin/env python3
"""Walks a DVD-Video ISO like a person with a remote, using libdvdnav (a software player, nothing is written anywhere).

usage: dvd_click.py --check             says with its exit code whether it could walk one here
       dvd_click.py DISC.iso '<json>'   where <json> is a list of key sequences, each a list of "up|down|left|right|ok".

Every sequence starts from a fresh player (first-play, so the root menu). It prints one JSON object:
  {"titles": N, "chapters": [per title], "outcomes": [{"keys": [...], "outcome": "title 2 chapter 3" | "menu button 4" | "none"}]}
Only libdvdnav's public C API is used; the button structures are never parsed.
"""
import ctypes
import json
import os
import sys

# libdvdnav and libdvdread print notices of their own to the standard output, with no line end: they would break the line of the result. The result keeps
# the real output for itself, and whatever the libraries write there goes to the error output instead.
RESULT = os.fdopen(os.dup(1), "w", encoding="utf-8")
os.dup2(2, 1)

# Homebrew and MacPorts are not where the loader looks. Nothing usual installs it on Windows, but a copy on the PATH serves.
LIBRARIES = {
    "darwin": ["libdvdnav.4.dylib", "/opt/homebrew/lib/libdvdnav.4.dylib", "/usr/local/lib/libdvdnav.4.dylib", "/opt/local/lib/libdvdnav.4.dylib"],
    "win32": ["libdvdnav-4.dll", "libdvdnav.dll"],
}


def library(names):
    for name in names[:-1]:
        try:
            return ctypes.CDLL(name)
        except OSError:
            pass
    return ctypes.CDLL(names[-1])


LIB = library(LIBRARIES.get(sys.platform, ["libdvdnav.so.4"]))
c_void_pp = ctypes.POINTER(ctypes.c_void_p)
c_u8pp = ctypes.POINTER(ctypes.POINTER(ctypes.c_uint8))
i32 = ctypes.c_int32
i32p = ctypes.POINTER(ctypes.c_int32)
u32p = ctypes.POINTER(ctypes.c_uint32)

LIB.dvdnav_open.argtypes = [c_void_pp, ctypes.c_char_p]
LIB.dvdnav_close.argtypes = [ctypes.c_void_p]
LIB.dvdnav_get_next_cache_block.argtypes = [ctypes.c_void_p, c_u8pp, i32p, i32p]
LIB.dvdnav_free_cache_block.argtypes = [ctypes.c_void_p, ctypes.POINTER(ctypes.c_uint8)]
LIB.dvdnav_get_number_of_titles.argtypes = [ctypes.c_void_p, i32p]
LIB.dvdnav_get_number_of_parts.argtypes = [ctypes.c_void_p, i32, i32p]
LIB.dvdnav_current_title_info.argtypes = [ctypes.c_void_p, i32p, i32p]
LIB.dvdnav_get_current_nav_pci.argtypes = [ctypes.c_void_p]
LIB.dvdnav_get_current_nav_pci.restype = ctypes.c_void_p
LIB.dvdnav_get_current_highlight.argtypes = [ctypes.c_void_p, i32p]
for name in ("dvdnav_upper_button_select", "dvdnav_lower_button_select", "dvdnav_left_button_select", "dvdnav_right_button_select", "dvdnav_button_activate"):
    getattr(LIB, name).argtypes = [ctypes.c_void_p, ctypes.c_void_p]
LIB.dvdnav_still_skip.argtypes = [ctypes.c_void_p]
LIB.dvdnav_wait_skip.argtypes = [ctypes.c_void_p]
LIB.dvdnav_set_PGC_positioning_flag.argtypes = [ctypes.c_void_p, i32]
LIB.dvdnav_sector_search.argtypes = [ctypes.c_void_p, ctypes.c_int64, i32]

STILL, NAV, CELL, VTS, WAIT, STOP = 2, 7, 6, 5, 13, 8
KEYS = {"up": "dvdnav_upper_button_select", "down": "dvdnav_lower_button_select", "left": "dvdnav_left_button_select", "right": "dvdnav_right_button_select", "ok": "dvdnav_button_activate"}


class Player:
    def __init__(self, path):
        self.nav = ctypes.c_void_p()
        if LIB.dvdnav_open(ctypes.byref(self.nav), path.encode()) != 1:
            raise SystemExit("MUNINN_CANNOT_OPEN " + path)
        LIB.dvdnav_set_PGC_positioning_flag(self.nav, 1)

    def close(self):
        LIB.dvdnav_close(self.nav)

    def pump(self, until, limit=4000):
        """Read blocks until `until(event)` or a still frame; returns the last event seen."""
        mem = (ctypes.c_uint8 * 2048)()
        event = i32()
        length = i32()
        last = -1
        for _ in range(limit):
            buf = ctypes.cast(mem, ctypes.POINTER(ctypes.c_uint8))
            if LIB.dvdnav_get_next_cache_block(self.nav, ctypes.byref(buf), ctypes.byref(event), ctypes.byref(length)) != 1:
                return -1
            e = event.value
            if ctypes.addressof(buf.contents) != ctypes.addressof(mem):
                LIB.dvdnav_free_cache_block(self.nav, buf)
            last = e
            if e == WAIT:
                LIB.dvdnav_wait_skip(self.nav)
            if e == STOP:
                return e
            if e == STILL:
                return e
            if until(e):
                return e
        return last

    def where(self):
        title, part = i32(), i32()
        LIB.dvdnav_current_title_info(self.nav, ctypes.byref(title), ctypes.byref(part))
        return title.value, part.value

    def highlight(self):
        b = i32()
        LIB.dvdnav_get_current_highlight(self.nav, ctypes.byref(b))
        return b.value

    def press(self, key):
        pci = LIB.dvdnav_get_current_nav_pci(self.nav)
        if not pci:
            return False
        getattr(LIB, KEYS[key])(self.nav, ctypes.c_void_p(pci))
        return True


def settle_menu(p):
    """Run first-play until the root menu holds still."""
    p.pump(lambda e: False)
    # a NAV packet must have been seen so that the button information exists
    for _ in range(3):
        if LIB.dvdnav_get_current_nav_pci(p.nav):
            break
        p.pump(lambda e: e == NAV)


def walk(path, keys):
    p = Player(path)
    try:
        settle_menu(p)
        for key in keys:
            if not p.press(key):
                return "none"
            if key == "ok":
                before = p.where()
                # play on until a title cell shows up or a menu holds still again
                seen = {"title": None}

                def title_seen(e):
                    if e in (CELL, NAV, VTS):
                        t, part = p.where()
                        if t > 0:
                            seen["title"] = (t, part)
                            return True
                    return False

                e = p.pump(title_seen)
                if seen["title"]:
                    t, part = seen["title"]
                    return f"title {t} chapter {part}"
                # still a menu: let the new page settle
                for _ in range(3):
                    if LIB.dvdnav_get_current_nav_pci(p.nav):
                        break
                    p.pump(lambda ev: ev == NAV)
                _ = (before, e)
            else:
                p.pump(lambda e: e in (NAV, 9), limit=50)
        return f"menu button {p.highlight()}"
    finally:
        p.close()


def main():
    path = sys.argv[1]
    if path == "--check":
        # it got here, so libdvdnav was found
        return
    sequences = json.loads(sys.argv[2]) if len(sys.argv) > 2 else []
    probe = Player(path)
    titles = i32()
    LIB.dvdnav_get_number_of_titles(probe.nav, ctypes.byref(titles))
    chapters = []
    for t in range(1, titles.value + 1):
        n = i32()
        LIB.dvdnav_get_number_of_parts(probe.nav, t, ctypes.byref(n))
        chapters.append(n.value)
    probe.close()
    outcomes = [{"keys": keys, "outcome": walk(path, keys)} for keys in sequences]
    print("MUNINN_JSON " + json.dumps({"titles": titles.value, "chapters": chapters, "outcomes": outcomes}), file=RESULT, flush=True)


if __name__ == "__main__":
    main()
