#!/usr/bin/env python3
"""Test data of lot 6f (used by tests/Muninn.Core.Tests/Lot6fTests.cs and app/scripts/review-lot6f.mjs), written to ~/projects/photostory/out/lot6f:

  raw/   five camera RAW samples (CC0 from raw.pixls.us): Canon 5D Mark III CR2, Nikon D3200 NEF, Sony A7 III ARW, Olympus E-M5 ORF, Panasonic G7 RW2
  pano/  four overlapping tiles cropped from one wide photo (lake_1..4, 40 % overlap, a little exposure drift, EXIF capture times 3 s apart), a burst of
         two almost identical shots (burst_1/2) and two unrelated photos (other_before / other_after)

Needs Pillow and the sample photos of ~/projects/photostory-media. Usage: python3 scripts/make-lot6f-samples.py [out_dir]
"""
import datetime
import json
import re
import sys
import urllib.parse
import urllib.request
from pathlib import Path

from PIL import Image, ImageEnhance

out = Path(sys.argv[1]) if len(sys.argv) > 1 else Path.home() / "projects/photostory/out/lot6f"
media = Path.home() / "projects/photostory-media/photos"
(out / "raw").mkdir(parents=True, exist_ok=True)
(out / "pano").mkdir(parents=True, exist_ok=True)

# ---- RAW samples: the smallest CC0 file of each camera in the raw.pixls.us repository ----
repo = json.load(urllib.request.urlopen("https://raw.pixls.us/json/getrepository.php?set=all", timeout=60))["data"]
for maker, model, ext in [("Canon", "EOS 5D Mark III", "CR2"), ("Nikon", "D3200", "NEF"), ("Sony", "ILCE-7M3", "ARW"), ("Olympus", "E-M5", "ORF"), ("Panasonic", "DMC-G7", "RW2")]:
    name = out / "raw" / f"{maker}_{model.replace(' ', '_')}.{ext}"
    if name.exists():
        continue
    rows = sorted((r for r in repo if r[0] == maker and model in r[1] and "zero" in r[5] and f".{ext}" in r[7]), key=lambda r: r[3])
    url = re.search(r"href='([^']+)'", rows[0][7]).group(1)
    name.write_bytes(urllib.request.urlopen(urllib.parse.quote(url, safe=":/"), timeout=120).read())
    print("downloaded", name.name)


# ---- overlapping shots ----
def save(image, path, taken):
    exif = Image.Exif()
    exif[0x010F] = "Muninn test"
    exif.get_ifd(0x8769)[0x9003] = taken.strftime("%Y:%m:%d %H:%M:%S")
    image.save(path, quality=92, exif=exif)


start = datetime.datetime(2024, 8, 10, 10, 0, 0)
lake = Image.open(media / "Bennett_Lake.jpg").convert("RGB")
w, h = lake.size
tile_w, tile_h = int(w * 0.55), int(h * 0.85)
for i in range(4):
    x0, y0 = int(i * w * 0.15), int(h * 0.07)
    tile = lake.crop((x0, y0, x0 + tile_w, y0 + tile_h)).resize((1800, int(1800 * tile_h / tile_w)))
    tile = ImageEnhance.Brightness(tile).enhance(1.0 + 0.04 * (i - 1.5))
    save(tile, out / "pano" / f"lake_{i + 1}.jpg", start + datetime.timedelta(seconds=3 * i))
mountains = Image.open(media / "Mountains_in_snow_Mountain_lake_Chola_Valley_Nepal_Himalayas.jpg").convert("RGB")
w, h = mountains.size
for i in range(2):
    x0 = int(w * 0.01 * i)
    save(mountains.crop((x0, 0, x0 + int(w * 0.9), int(h * 0.9))).resize((1800, 1200)), out / "pano" / f"burst_{i + 1}.jpg", datetime.datetime(2024, 8, 10, 10, 5, i))
for label, name, hour in [("before", "Pizza_12.jpg", 9), ("after", "Sunset_at_Bang_Tao_beach_-_01.jpg", 11)]:
    image = Image.open(media / name).convert("RGB")
    image.thumbnail((1800, 1800))
    save(image, out / "pano" / f"other_{label}.jpg", datetime.datetime(2024, 8, 10, hour, 0, 0))
print("done:", out)
