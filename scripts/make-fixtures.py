#!/usr/bin/env python3
"""Generates synthetic test media into fixtures/ (gitignored): photos (incl. vertical and EXIF-rotated),
videos (incl. vertical and HLG HDR) and two beat-driven songs with matching beat analysis JSON."""
import json
import struct
import subprocess
import sys
from pathlib import Path

root = Path(sys.argv[1] if len(sys.argv) > 1 else "fixtures")
photos, videos, music = root / "photos", root / "videos", root / "music"
for d in (photos, videos, music):
    d.mkdir(parents=True, exist_ok=True)

FONT = "/usr/share/fonts/TTF/DejaVuSansCondensed.ttf"


def ff(*args):
    subprocess.run(["ffmpeg", "-v", "error", "-y", *args], check=True)


def exif(orientation, taken):
    """Minimal big-endian EXIF APP1 with Orientation and DateTimeOriginal."""
    date = taken.encode() + b"\0"
    ifd0 = struct.pack(">H", 2)
    ifd0 += struct.pack(">HHII", 0x0112, 3, 1, orientation << 16)
    exif_offset = 8 + 2 + 2 * 12 + 4
    ifd0 += struct.pack(">HHII", 0x8769, 4, 1, exif_offset)
    ifd0 += struct.pack(">I", 0)
    sub = struct.pack(">H", 1) + struct.pack(">HHII", 0x9003, 2, len(date), exif_offset + 2 + 12 + 4) + struct.pack(">I", 0) + date
    tiff = b"MM\0*" + struct.pack(">I", 8) + ifd0 + sub
    body = b"Exif\0\0" + tiff
    return b"\xff\xe1" + struct.pack(">H", len(body) + 2) + body


def inject_exif(path, orientation, taken):
    data = path.read_bytes()
    assert data[:2] == b"\xff\xd8"
    path.write_bytes(data[:2] + exif(orientation, taken) + data[2:])


# ---- photos: 25 (landscape, 4:3, vertical, two stored sideways with EXIF orientation) ----
specs = []
for i in range(25):
    kind = "land"
    if i in (3, 8, 13, 18, 22):
        kind = "vert"
    elif i in (5, 15):
        kind = "exif6"  # stored 1600x1200, EXIF says rotate 90 CW -> displays vertical
    elif i in (10,):
        kind = "exif3"  # upside down
    elif i % 4 == 1:
        kind = "four3"
    specs.append((i, kind))

sizes = {"land": (1920, 1080), "four3": (1600, 1200), "vert": (1200, 1800), "exif6": (1600, 1200), "exif3": (1600, 1200)}
for i, kind in specs:
    w, h = sizes[kind]
    src = f"gradients=s={w}x{h}:seed={i * 7 + 3}:speed=0:c0=0x{(i * 53 + 40) % 200 + 30:02x}40a0:c1=0xe0{(i * 37) % 200 + 40:02x}50:c2=0x30c0{(i * 71) % 200 + 30:02x}:nb_colors=3"
    label = f"Photo {i + 1:02d} {kind}"
    vf = (
        f"drawtext=fontfile={FONT}:text='{label}':fontsize={h // 9}:fontcolor=white:box=1:boxcolor=black@0.5:boxborderw=14:x=(w-text_w)/2:y=(h-text_h)/2,"
        f"drawbox=x=0:y=0:w=iw:h=ih:color=white@0.9:t=6,drawbox=x=iw/2-3:y=0:w=6:h=ih:color=yellow@0.6:t=fill"
    )
    out = photos / f"photo_{i + 1:02d}_{kind}.jpg"
    ff("-f", "lavfi", "-i", src, "-frames:v", "1", "-vf", vf, "-q:v", "3", str(out))
    # capture dates deliberately not in file order
    day = (i * 7) % 25 + 1
    taken = f"2026:07:{day:02d} 1{i % 10}:{(i * 13) % 60:02d}:00"
    if kind == "exif6":
        inject_exif(out, 6, taken)
    elif kind == "exif3":
        inject_exif(out, 3, taken)
    else:
        inject_exif(out, 1, taken)

# ---- videos ----
def tone(freq):
    return f"sine=frequency={freq}:sample_rate=48000"

ff("-f", "lavfi", "-i", "testsrc2=s=1920x1080:r=25:d=10", "-f", "lavfi", "-i", tone(330), "-t", "10", "-c:v", "libx264", "-crf", "20", "-pix_fmt", "yuv420p", "-c:a", "aac", "-shortest",
   "-metadata", "creation_time=2026-07-03T10:00:00Z", str(videos / "clip_landscape.mp4"))
ff("-f", "lavfi", "-i", "mandelbrot=s=1080x1920:r=30", "-f", "lavfi", "-i", tone(220), "-t", "9", "-c:v", "libx264", "-crf", "20", "-pix_fmt", "yuv420p", "-c:a", "aac", "-shortest",
   "-metadata", "creation_time=2026-07-12T10:00:00Z", str(videos / "clip_vertical.mp4"))
ff("-f", "lavfi", "-i", "testsrc2=s=1920x1080:r=24", "-t", "7", "-vf",
   "format=yuv420p10le,setparams=color_primaries=bt2020:color_trc=arib-std-b67:colorspace=bt2020nc",
   "-c:v", "libx264", "-crf", "20", "-pix_fmt", "yuv420p10le", "-profile:v", "high10",
   "-color_primaries", "bt2020", "-color_trc", "arib-std-b67", "-colorspace", "bt2020nc",
   "-metadata", "creation_time=2026-07-20T10:00:00Z", str(videos / "clip_hdr_hlg.mp4"))

# ---- music: kick on every beat, hat on off-beats, a slow pad; known tempo -> exact beat JSON ----
def song(name, bpm, seconds, root_hz):
    period = 60.0 / bpm
    expr = (
        f"0.55*sin(2*PI*(48+110*exp(-mod(t,{period})*28))*mod(t,{period}))*exp(-mod(t,{period})*9)"
        f"+0.10*sin(2*PI*{root_hz}*t)+0.07*sin(2*PI*{root_hz * 1.5}*t)+0.05*sin(2*PI*{root_hz * 2}*t)*(0.6+0.4*sin(2*PI*t/{period * 4}))"
        f"+0.08*sin(2*PI*5000*t)*exp(-mod(t+{period / 2},{period})*60)"
    )
    out = music / f"{name}.mp3"
    ff("-f", "lavfi", "-i", f"aevalsrc='{expr}':s=44100:d={seconds}:c=stereo", "-c:a", "libmp3lame", "-b:a", "192k", str(out))
    beats = [round(i * period, 4) for i in range(int(seconds / period) + 1) if i * period < seconds]
    analysis = {
        "version": 1,
        "file": out.name,
        "duration": float(seconds),
        "bpm": float(bpm),
        "beats": beats,
        "downbeats": beats[::4],
        "energy": [{"t": float(t), "v": round(0.4 + 0.3 * ((t // 8) % 2), 2)} for t in range(0, seconds, 2)],
    }
    (music / f"{name}.beats.json").write_text(json.dumps(analysis))


song("song_a_120bpm", 120, 56, 196.0)
song("song_b_96bpm", 96, 60, 174.6)
print("fixtures ready in", root)
