# SPDX-License-Identifier: MIT
# Copyright (C) 2026 Pedro Manso. MIT licence, see bluray/LICENSE-MIT.txt (this script imports OpenBDAuth).
"""Ultra HD Blu-ray (BD-ROM version 3) mode for OpenBDAuth 1.40.1, applied at run time (nothing in the OpenBDAuth folder is edited).

OpenBDAuth 1.40.1 writes BD-ROM version 2 discs with H.264 only. The films of a UHD disc are muxed by the tsMuxeR fork 4.0.0 (``--blu-ray-v3``,
HEVC), which already writes version 3 files for them. What is left to change are the files OpenBDAuth writes itself, for the menus:

* the menu background clip: HEVC 3840x2160 10-bit SDR (x265 ``--uhd-bd``) muxed with ``--blu-ray-v3`` instead of H.264;
* the menu playlists (``MPLS0200``): version 0300, video stream attributes of HEVC 2160p (coding type 0x24, format 8, BT.709 SDR) and the
  UHD extension data block the fork writes for an SDR HEVC playlist;
* the clip information of the interactive-graphics sub clip (``HDMV0200`` -> ``HDMV0300``), ``MovieObject.bdmv`` (``MOBJ0300``);
* ``index.bdmv`` (``INDX0300``) plus the 36-byte UHD extension (disc kind, SDR flag), laid out like the fork's ``BlurayHelper::writeBluRayFiles``.

The byte layouts were taken from files written by the fork (see bluray/UHD.md). Only SDR is supported (HDR10 would need the mastering-display
metadata and a different flag value).

Switched on by ``apply()``, which ``export_project.py`` calls when ``MUNINN_UHD=1``.
"""
import os
import re
import shutil
import struct
import subprocess
import sys
import tempfile

import read_rate

# Frame rate code of the BD-ROM video attribute byte (low nibble); the high nibble is the video format (8 = 2160p).
_RATE_CODE = {23.976: 1, 24.0: 2, 25.0: 3, 29.97: 4, 50.0: 6, 59.94: 7}
VIDEO_FORMAT_2160P = 8
HEVC_CODING_TYPE = 0x24
# Dynamic range / colour space byte of the stream attributes: 0 = SDR (high nibble), 1 = BT.709 (low nibble). 2 would be BT.2020.
SDR_BT709 = 0x01

_MAXRATE_KBPS = int(os.environ.get("MUNINN_UHD_MAXRATE", "81700"))


def rate_code(fps: float) -> int:
    for known, code in _RATE_CODE.items():
        if abs(fps - known) < 0.01:
            return code
    raise ValueError(f"{fps} fps is not a frame rate of an Ultra HD Blu-ray (23.976, 24, 25, 29.97, 50, 59.94)")


def video_attr_byte(fps: float) -> int:
    return (VIDEO_FORMAT_2160P << 4) | rate_code(fps)


# ---------------------------------------------------------------------------------------------- file converters

def _uhd_playlist_extension() -> bytes:
    """ExtensionData of an MPLS with SDR HEVC video: one entry (id 3/5) holding the dynamic range block (SDR, no mastering metadata)."""
    data = struct.pack(">II", 0x20, 1 << 24) + struct.pack(">I", 0) + b"\x00" * 24  # 36 bytes
    entries = struct.pack(">HHII", 3, 5, 0x18, len(data))
    return struct.pack(">I", 0x18 - 4 + len(data)) + struct.pack(">II", 0x18, 1) + entries + data


def convert_mpls(data: bytes, fps: float) -> bytes:
    """MPLS0200 written by OpenBDAuth (H.264 attributes) -> MPLS0300 with HEVC 2160p attributes and the UHD extension. Version 3 files pass through."""
    if data[:8] == b"MPLS0300":
        return data
    if data[:8] != b"MPLS0200":
        raise ValueError(f"unexpected playlist header {data[:8]!r}")
    out = bytearray(data)
    out[4:8] = b"0300"
    # stream_entry (9 bytes, type 1, PID 0x1011) followed by stream_attributes (length 5: 0x1B + format/rate + padding)
    pattern = re.compile(rb"\x09\x01\x10\x11\x00{6}\x05\x1b(.)\x00{3}", re.S)
    count = 0
    for m in pattern.finditer(bytes(data)):
        pos = m.start() + 11
        out[pos:pos + 5] = bytes([HEVC_CODING_TYPE, video_attr_byte(fps), SDR_BT709, 0x00, 0x00])
        count += 1
    if count == 0:
        raise ValueError("no H.264 video stream entry found in the playlist")
    if len(out) % 2:
        out.append(0)
    ext_offset = len(out)
    out[16:20] = struct.pack(">I", ext_offset)
    out.extend(_uhd_playlist_extension())
    return bytes(out)


def convert_clpi(data: bytes) -> bytes:
    """Clip information of the interactive-graphics sub clip: only the version changes (the fork's own video clips are already 0300)."""
    if data[:8] == b"HDMV0200":
        return b"HDMV0300" + data[8:]
    return data


def convert_mobj(data: bytes) -> bytes:
    return b"MOBJ0300" + data[8:] if data[:8] == b"MOBJ0200" else data


def convert_index(data: bytes) -> bytes:
    """INDX0200 -> INDX0300 with the 36-byte UHD extension (flag bytes as the fork writes them for 4K SDR HEVC)."""
    if data[:8] != b"INDX0200":
        return data
    out = bytearray(data)
    out[4:8] = b"0300"
    while len(out) % 4:
        out.append(0)
    ext_offset = len(out)
    out[12:16] = struct.pack(">I", ext_offset)
    ext = bytearray(
        b"\x00\x00\x00\x20\x00\x00\x00\x18\x00\x00\x00\x01"
        b"\x00\x03\x00\x01\x00\x00\x00\x18\x00\x00\x00\x0C"
        b"\x00\x00\x00\x08\x20\x00\x00\x00\x00\x00\x00\x00"
    )
    ext[0x94 - 0x78] = 0x51  # 4K: 66/100 GB class, 109 Mbit/s recording rate
    ext[0x96 - 0x78] = 0x01  # SDR
    out.extend(ext)
    return bytes(out)


def uhdify_bdmv(bdmv_dir: str, fps: float) -> int:
    """Convert every version 2 file OpenBDAuth wrote in a BDMV folder (also BACKUP). Returns the number of files changed."""
    changed = 0
    jobs = [
        ("PLAYLIST", ".mpls", lambda d: convert_mpls(d, fps)),
        ("CLIPINF", ".clpi", convert_clpi),
    ]
    for base in ("", "BACKUP"):
        root = os.path.join(bdmv_dir, base) if base else bdmv_dir
        for sub, ext, fn in jobs:
            folder = os.path.join(root, sub)
            if not os.path.isdir(folder):
                continue
            for name in sorted(os.listdir(folder)):
                if name.lower().endswith(ext):
                    path = os.path.join(folder, name)
                    original = open(path, "rb").read()
                    converted = fn(original)
                    if converted != original:
                        open(path, "wb").write(converted)
                        changed += 1
        for name, fn in (("index.bdmv", convert_index), ("MovieObject.bdmv", convert_mobj)):
            path = os.path.join(root, name)
            if os.path.isfile(path):
                original = open(path, "rb").read()
                converted = fn(original)
                if converted != original:
                    open(path, "wb").write(converted)
                    changed += 1
    return changed


# ---------------------------------------------------------------------------------------------- run-time patches

def disc_language(project):
    """The ISO 639-2 language of the disc's sound (the one the films' tracks carry), for the menu clip's silent track: "und" when none is set."""
    for film in project.get("films") or []:
        for track in film.get("audio_tracks") or []:
            lang = str(track.get("lang") or "").strip().lower()
            if len(lang) == 3 and lang.isalpha():
                return lang
    return "und"


def menu_meta(hevc, ac3, fps, lang):
    """tsMuxeR meta of the menu background clip."""
    return (f"MUXOPT --no-pcr-on-video-pid --new-audio-pes --vbr --disc-cdb --blu-ray-v3 --maxbitrate={_MAXRATE_KBPS}\n"
            f'V_MPEGH/ISO/HEVC, "{hevc}", fps={fps}, insertSEI, contSPS\n'
            f'A_AC3, "{ac3}", lang={lang}\n')


def _hevc_menu_background(tool_path, ffmpeg_name, find_tsmuxer, fps, bg_image_path, output_m2ts_path, output_clpi_path, duration_sec, bg_audio_path, lang="und"):
    """Menu background clip as 2160p HEVC Main10 SDR + silent AC-3, muxed as a UHD disc clip. Returns True when it worked."""
    ffmpeg = tool_path(ffmpeg_name)
    tsmuxer = find_tsmuxer()
    if not tsmuxer:
        return False
    with tempfile.TemporaryDirectory(dir=os.environ.get("MUNINN_TMP") or None) as tmp:
        hevc = os.path.join(tmp, "menu_bg.hevc")
        cmd = [
            ffmpeg, "-y", "-loglevel", "error", "-loop", "1", "-framerate", str(fps), "-i", bg_image_path, "-t", str(duration_sec),
            "-vf", "scale=3840:2160:force_original_aspect_ratio=decrease:flags=lanczos,pad=3840:2160:(ow-iw)/2:(oh-ih)/2,format=yuv420p10le,setsar=1",
            "-r", str(fps), "-c:v", "libx265", "-preset", "medium", "-profile:v", "main10", "-crf", "20",
            "-x265-params", f"uhd-bd=1:level-idc=5.1:high-tier=1:vbv-maxrate=40000:vbv-bufsize=40000:keyint={int(round(fps))}:min-keyint={int(round(fps))}:open-gop=0:aud=1:repeat-headers=1:hrd=1:"
                            "colorprim=bt709:transfer=bt709:colormatrix=bt709:range=limited:info=0:log-level=error",
            "-f", "hevc", hevc,
        ]
        subprocess.run(cmd, check=True, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
        ac3 = os.path.join(tmp, "menu_audio.ac3")
        if bg_audio_path and os.path.exists(bg_audio_path) and bg_audio_path.lower().endswith(".ac3"):
            ac3 = bg_audio_path
        else:
            src = ["-i", bg_audio_path] if bg_audio_path and os.path.exists(bg_audio_path) else ["-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo"]
            subprocess.run([ffmpeg, "-y", "-loglevel", "error", *src, "-t", str(duration_sec), "-c:a", "ac3", "-b:a", "192k", "-ar", "48000", "-ac", "2", ac3],
                           check=True, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
        meta = os.path.join(tmp, "bg.meta")
        with open(meta, "w", encoding="utf-8") as f:
            f.write(menu_meta(hevc, ac3, fps, lang))
        out = os.path.join(tmp, "mux_out")
        read_rate.pass_on(subprocess.run([tsmuxer, meta, out], check=True, stdout=subprocess.PIPE, stderr=subprocess.PIPE))
        stream_dir = os.path.join(out, "BDMV", "STREAM")
        clip_dir = os.path.join(out, "BDMV", "CLIPINF")
        shutil.copy2(os.path.join(stream_dir, sorted(os.listdir(stream_dir))[0]), output_m2ts_path)
        shutil.copy2(os.path.join(clip_dir, sorted(os.listdir(clip_dir))[0]), output_clpi_path)
    return True


def apply(fps: float, lang: str = "und") -> None:
    """Patch the OpenBDAuth modules already importable on sys.path for a UHD export at the given frame rate; ``lang`` is the disc's sound language (see disc_language)."""
    rate_code(fps)  # fail early for a frame rate the format does not have
    import core.meta_builder as meta_builder
    import modules.menu_author as menu_author
    import modules.disc_export as disc_export

    # 1. tsMuxeR meta of the films: HEVC and --blu-ray-v3 (and a read-rate ceiling) instead of AVC and --blu-ray.
    original_meta = meta_builder.MetaBuilder.generate_title_meta_content

    def uhd_meta(self, title, sup_dir=None):
        text = original_meta(self, title, sup_dir=sup_dir)
        text = text.replace("MUXOPT --blu-ray", f"MUXOPT --blu-ray-v3 --maxbitrate={_MAXRATE_KBPS}", 1)
        return text.replace("V_MPEG4/ISO/AVC", "V_MPEGH/ISO/HEVC")

    meta_builder.MetaBuilder.generate_title_meta_content = uhd_meta

    # 2. Menu background clip as HEVC.
    original_bg = menu_author.render_background_video

    def uhd_bg(bg_image_path, output_m2ts_path, output_clpi_path, duration_sec=30.0, fps=23.976, bg_video_path=None, bg_audio_path=None):
        if bg_image_path and os.path.exists(bg_image_path) and not bg_video_path:
            if _hevc_menu_background(menu_author.tool_path, menu_author.FFMPEG, menu_author.find_tsmuxer, fps, bg_image_path, output_m2ts_path,
                                     output_clpi_path, duration_sec, bg_audio_path, lang):
                return True
        raise RuntimeError("the UHD menu background needs a still image, ffmpeg with libx265 and tsMuxeR")

    menu_author.render_background_video = uhd_bg
    _ = original_bg

    # 3. The clip-information readers of menu_author only know 0100 / 0200 files.
    original_range = menu_author.get_clpi_stc_range

    def uhd_range(clpi_path):
        try:
            data = open(clpi_path, "rb").read()
            if data[:8] == b"HDMV0300":
                tmp = tempfile.NamedTemporaryFile(suffix=".clpi", delete=False)
                try:
                    tmp.write(b"HDMV0200" + data[8:])
                    tmp.close()
                    return original_range(tmp.name)
                finally:
                    os.unlink(tmp.name)
        except OSError:
            pass
        return original_range(clpi_path)

    menu_author.get_clpi_stc_range = uhd_range

    # 4. Convert what the menu injection wrote.
    original_inject = menu_author.inject_menu_into_bdmv

    def uhd_inject(bdmv_dir, *args, **kwargs):
        result = original_inject(bdmv_dir, *args, **kwargs)
        n = uhdify_bdmv(bdmv_dir, fps)
        print(f"   UHD: {n} OpenBDAuth files converted to BD-ROM version 3", file=sys.stderr)
        return result

    menu_author.inject_menu_into_bdmv = uhd_inject

    # 5. The films after the first are muxed without writing down what tsMuxeR says.
    disc_export.subprocess = read_rate.Heard()


# ---------------------------------------------------------------------------------------------- structure checks

def verify_bdmv(bdmv_dir: str, ffprobe: str = "ffprobe"):
    """Structure checks of a finished UHD BDMV folder. Returns (info lines, problems)."""
    import json

    info, problems = [], []
    expected = {"index.bdmv": b"INDX0300", "MovieObject.bdmv": b"MOBJ0300"}
    for base in ("", "BACKUP"):
        root = os.path.join(bdmv_dir, base) if base else bdmv_dir
        where = base or "BDMV"
        for name, magic in expected.items():
            path = os.path.join(root, name)
            if not os.path.isfile(path):
                problems.append(f"{where}/{name} is missing")
            elif open(path, "rb").read(8) != magic:
                problems.append(f"{where}/{name} is not {magic.decode()}")
        for sub, ext, magic in (("PLAYLIST", ".mpls", b"MPLS0300"), ("CLIPINF", ".clpi", b"HDMV0300")):
            folder = os.path.join(root, sub)
            names = sorted(n for n in os.listdir(folder) if n.lower().endswith(ext)) if os.path.isdir(folder) else []
            bad = [n for n in names if open(os.path.join(folder, n), "rb").read(8) != magic]
            if not names:
                problems.append(f"{where}/{sub} has no {ext} files")
            if bad:
                problems.append(f"{where}/{sub}: not {magic.decode()}: {', '.join(bad)}")
            if not base:
                info.append(f"{len(names)} {ext} files, version {magic[-4:].decode()}" if not bad else f"{len(names)} {ext} files")
    index = open(os.path.join(bdmv_dir, "index.bdmv"), "rb").read()
    ext_start = struct.unpack(">I", index[12:16])[0]
    if ext_start == 0 or len(index) < ext_start + 36:
        problems.append("index.bdmv has no UHD extension data")
    else:
        info.append(f"index.bdmv UHD extension at 0x{ext_start:x}: disc kind 0x{index[ext_start + 0x1c]:02x}, dynamic range flags 0x{index[ext_start + 0x1e]:02x} (1 = SDR)")
        if index[ext_start + 0x1e] != 1:
            problems.append("index.bdmv does not flag the disc as SDR")

    stream_dir = os.path.join(bdmv_dir, "STREAM")
    for name in sorted(os.listdir(stream_dir)):
        if not name.lower().endswith(".m2ts"):
            continue
        path = os.path.join(stream_dir, name)
        out = subprocess.run([ffprobe, "-v", "error", "-show_entries", "stream=codec_type,codec_name,profile,width,height,pix_fmt,r_frame_rate,color_space",
                              "-of", "json", path], stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        try:
            streams = json.loads(out.stdout).get("streams", [])
        except ValueError:
            streams = []
        videos = [s for s in streams if s.get("codec_type") == "video"]
        audios = [s for s in streams if s.get("codec_type") == "audio"]
        for v in videos:
            line = f"{name}: {v.get('codec_name')} {v.get('profile')} {v.get('width')}x{v.get('height')} {v.get('pix_fmt')} {v.get('r_frame_rate')}, {len(audios)} audio"
            info.append(line)
            if v.get("codec_name") != "hevc" or v.get("profile") != "Main 10" or v.get("pix_fmt") != "yuv420p10le":
                problems.append(f"{name}: video is not HEVC Main 10 4:2:0 10-bit ({line})")
            if (v.get("width"), v.get("height")) != (3840, 2160):
                problems.append(f"{name}: video is not 3840x2160 ({line})")
        if not videos and not streams:
            info.append(f"{name}: no decodable elementary stream (interactive graphics clip)")
    return info, problems


def write_report(bdmv_dir: str, report_path: str) -> None:
    import json

    try:
        info, problems = verify_bdmv(bdmv_dir)
    except Exception as exc:  # the report must never break the export
        info, problems = [], [f"the structure check failed: {exc}"]
    with open(report_path, "w", encoding="utf-8") as f:
        json.dump({"info": info, "problems": problems}, f, indent=1)
