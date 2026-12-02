#!/usr/bin/env python3
"""Scalability fixtures: N realistic synthetic photos (+ a few videos) built from the real photos in
~/projects/photostory-media, written OUTSIDE the repo (default ~/projects/photostory-scale/<N>).

Each output is a random crop / flip / colour shift of a source photo, resized to a plausible camera size
(mostly 12 MP, some 24 and 48 MP, some phone-vertical), with EXIF capture date, camera model, GPS and
orientation. Events (days in a handful of cities) give realistic time/place structure; about 8 % are
near-duplicates (re-encodes / bursts), and a few videos are re-muxed copies of the sample videos.

  python3 scripts/make-scale-fixtures.py 5000 [--out DIR] [--media DIR] [--workers 6] [--seed 1]
"""
import argparse
import os
import random
import shutil
import subprocess
import sys
from datetime import datetime, timedelta
from multiprocessing import Pool
from pathlib import Path

from PIL import Image, ImageEnhance, ImageOps, ImageFile
from PIL.TiffImagePlugin import IFDRational

Image.MAX_IMAGE_PIXELS = None
ImageFile.LOAD_TRUNCATED_IMAGES = True

CITIES = [("Gijon", 43.5322, -5.6611), ("Lisboa", 38.7223, -9.1393), ("Roma", 41.9028, 12.4964),
          ("Oviedo", 43.3603, -5.8448), ("Praga", 50.0755, 14.4378), ("Sevilla", 37.3891, -5.9845)]
SIZES = [((4000, 3000), 70), ((6000, 4000), 18), ((8000, 6000), 4), ((3024, 4032), 8)]  # (w, h), weight


def rational(v):
    return (int(v * 1000000), 1000000)


def dms(deg):
    deg = abs(deg)
    d = int(deg)
    m = int((deg - d) * 60)
    s = (deg - d - m / 60) * 3600
    return (IFDRational(d, 1), IFDRational(m, 1), IFDRational(int(s * 10000), 10000))


def build_exif(taken, lat, lon, orientation):
    ex = Image.Exif()
    ex[0x010F] = "Muninn"
    ex[0x0110] = "ScaleCam 1"
    ex[0x0112] = orientation
    sub = ex.get_ifd(0x8769)
    sub[0x9003] = taken.strftime("%Y:%m:%d %H:%M:%S")
    sub[0x9004] = taken.strftime("%Y:%m:%d %H:%M:%S")
    if lat is not None:
        gps = ex.get_ifd(0x8825)
        gps[1] = "N" if lat >= 0 else "S"
        gps[2] = dms(lat)
        gps[3] = "E" if lon >= 0 else "W"
        gps[4] = dms(lon)
    return ex


def make_one(job):
    (dest, src, size, seed, taken, lat, lon, orientation, quality, near_of) = job
    rng = random.Random(seed)
    if os.path.exists(dest):
        return dest
    os.makedirs(os.path.dirname(dest), exist_ok=True)
    img = ImageOps.exif_transpose(Image.open(src)).convert("RGB")
    w, h = img.size
    if near_of is None:
        s = rng.uniform(0.35, 1.0)
        cw, ch = int(w * s), int(h * s)
        x, y = rng.randint(0, w - cw), rng.randint(0, h - ch)
        img = img.crop((x, y, x + cw, y + ch))
        if rng.random() < 0.5:
            img = ImageOps.mirror(img)
        img = ImageEnhance.Brightness(img).enhance(rng.uniform(0.7, 1.3))
        img = ImageEnhance.Color(img).enhance(rng.uniform(0.6, 1.4))
    else:
        # near duplicate of an earlier output: same crop seed, slight brightness change
        rng2 = random.Random(near_of)
        s = rng2.uniform(0.35, 1.0)
        cw, ch = int(w * s), int(h * s)
        x, y = rng2.randint(0, w - cw), rng2.randint(0, h - ch)
        img = img.crop((x, y, x + cw, y + ch))
        if rng2.random() < 0.5:
            img = ImageOps.mirror(img)
        img = ImageEnhance.Brightness(img).enhance(rng2.uniform(0.7, 1.3) * rng.uniform(0.97, 1.03))
        img = ImageEnhance.Color(img).enhance(rng2.uniform(0.6, 1.4))
    tw, th = size
    ratio = img.width / img.height
    if (tw > th) != (ratio > 1):
        tw, th = th, tw
    img = img.resize((tw, th), Image.BILINEAR)
    img.save(dest, "JPEG", quality=quality, exif=build_exif(taken, lat, lon, 1))
    os.utime(dest, (taken.timestamp(), taken.timestamp()))
    return dest


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("count", type=int)
    ap.add_argument("--out", default=None)
    ap.add_argument("--media", default=str(Path.home() / "projects/photostory-media"))
    ap.add_argument("--workers", type=int, default=6)
    ap.add_argument("--seed", type=int, default=1)
    ap.add_argument("--heic", type=int, default=-1, help="number of HEIC files (default 1%% when heif-enc exists)")
    a = ap.parse_args()
    out = Path(a.out or Path.home() / f"projects/photostory-scale/{a.count}")
    media = Path(a.media)
    sources = sorted(p for p in (media / "photos").iterdir() if p.suffix.lower() in (".jpg", ".jpeg"))
    videos = sorted((media / "videos").iterdir()) if (media / "videos").exists() else []
    rng = random.Random(a.seed)
    jobs, i = [], 0
    day = datetime(2024, 3, 2, 9, 0, 0)
    event = 0
    while i < a.count:
        event += 1
        city = CITIES[rng.randrange(len(CITIES))]
        day += timedelta(days=rng.randint(1, 9))
        n_event = min(a.count - i, rng.randint(25, 120))
        t = day
        folder = out / "photos" / f"{day:%Y-%m-%d}_{city[0]}_{event:03d}"
        k = 0
        while k < n_event and i < a.count:
            t += timedelta(seconds=rng.randint(20, 900))
            gps = rng.random() < 0.8
            lat = city[1] + rng.uniform(-0.05, 0.05) if gps else None
            lon = city[2] + rng.uniform(-0.05, 0.05) if gps else None
            size = rng.choices([s for s, _ in SIZES], [w for _, w in SIZES])[0]
            src = sources[rng.randrange(len(sources))]
            seed = a.seed * 1000003 + i
            burst = 1 + (rng.randint(1, 4) if rng.random() < 0.05 else 0)
            first_seed = seed
            for b in range(burst):
                if i >= a.count:
                    break
                dest = str(folder / f"IMG_{i:05d}.jpg")
                tt = t + timedelta(seconds=b * rng.randint(0, 2))
                jobs.append((dest, str(src), size, seed + b * 7919 if b == 0 else seed + b * 7919, tt, lat, lon, 1, rng.choice([78, 85, 90]), first_seed if b > 0 else None))
                i += 1
                k += 1
    print(f"{len(jobs)} photos -> {out}")
    done = 0
    with Pool(a.workers) as pool:
        for _ in pool.imap_unordered(make_one, jobs, chunksize=4):
            done += 1
            if done % 250 == 0:
                print(f"  {done}/{len(jobs)}", flush=True)
    nvid = max(2, a.count // 100) if videos else 0
    for v in range(nvid):
        src = videos[v % len(videos)]
        dest = out / "videos" / f"CLIP_{v:03d}{src.suffix}"
        dest.parent.mkdir(parents=True, exist_ok=True)
        if not dest.exists():
            ct = (datetime(2024, 3, 2) + timedelta(days=v * 3)).strftime("%Y-%m-%dT10:00:00")
            subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", str(src), "-c", "copy", "-metadata", f"creation_time={ct}", "-metadata", f"comment=scale{v}", str(dest)], check=True)
    # HEIC: a few real HEIC samples copied under new names (heif-convert path of the loader)
    heics = sorted((media / "photos").glob("*.heic"))
    nheic = a.heic if a.heic >= 0 else a.count // 100
    for h in range(nheic if heics else 0):
        dest = out / "photos" / "heic" / f"HEIC_{h:04d}.heic"
        dest.parent.mkdir(parents=True, exist_ok=True)
        if not dest.exists():
            shutil.copy(heics[h % len(heics)], dest)
            with open(dest, "ab") as f:
                f.write(os.urandom(16 + h % 7))  # different hash, harmless trailing bytes
    print("done")


if __name__ == "__main__":
    sys.exit(main())
