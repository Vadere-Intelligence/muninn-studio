"""Build near-duplicate / burst fixtures from the test photos for the analysis tests.
  python make_ai_fixtures.py <photos_dir> <out_dir>
Needs Pillow (available in the export env). Writes expected.json describing the groups that MUST be found.
"""
import sys, json, random, pathlib, datetime
from PIL import Image, ImageEnhance, ImageFilter, ImageChops

src = pathlib.Path(sys.argv[1]); out = pathlib.Path(sys.argv[2])
out.mkdir(parents=True, exist_ok=True)
for f in out.glob("*.jpg"):
    f.unlink()
bases = sorted(p for p in src.iterdir() if p.suffix.lower() in (".jpg", ".jpeg"))
random.seed(7)

def save(img, name, when, quality=92):
    exif = Image.Exif()
    exif[0x8769] = {36867: when.strftime("%Y:%m:%d %H:%M:%S"), 36868: when.strftime("%Y:%m:%d %H:%M:%S")}
    img.convert("RGB").save(out / name, "JPEG", quality=quality, exif=exif)

def load(p):
    im = Image.open(p); im = Image.open(p); im.load()
    from PIL import ImageOps
    im = ImageOps.exif_transpose(im).convert("RGB")
    im.thumbnail((2000, 2000))
    return im

t0 = datetime.datetime(2025, 8, 10, 10, 0, 0)
expected = {"groups": [], "distinct": []}
# every base photo, spaced one day apart, is kept as a distinct original
for i, p in enumerate(bases):
    save(load(p), f"orig_{i:02d}.jpg", t0 + datetime.timedelta(days=i, minutes=7 * i))
    expected["distinct"].append(f"orig_{i:02d}.jpg")

# group A: synthetic duplicates of base 0 (different times on purpose: "same photo on two phones")
b0 = load(bases[0]); w, h = b0.size
tA = t0 + datetime.timedelta(days=0, minutes=0)
dups = {
    "dupA_resized.jpg": (b0.resize((w // 2, h // 2), Image.LANCZOS), 90),
    "dupA_recompressed.jpg": (b0, 35),
    "dupA_bright.jpg": (ImageEnhance.Brightness(b0).enhance(1.25), 90),
    "dupA_cropped.jpg": (b0.crop((int(w * .05), int(h * .05), int(w * .95), int(h * .95))), 90),
    "dupA_whatsapp.jpg": (b0.resize((int(w * .35), int(h * .35)), Image.BILINEAR), 55),
}
for name, (im, q) in dups.items():
    save(im, name, tA + datetime.timedelta(hours=3, minutes=random.randint(0, 50)), q)
expected["groups"].append(["orig_00.jpg"] + list(dups))

# group B: fake 5-shot burst of base 1 (1 s apart, tiny shifts/zoom, one blurred, one dark)
b1 = load(bases[min(1, len(bases) - 1)]); w, h = b1.size
tB = t0 + datetime.timedelta(days=1, minutes=7)
burst = []
for k in range(5):
    dx, dy = random.randint(-8, 8), random.randint(-8, 8)
    s = 1 + random.uniform(-0.01, 0.01)
    im = b1.resize((int(w * s), int(h * s)), Image.BICUBIC)
    im = ImageChops.offset(im, dx, dy)
    if k == 2:
        im = im.filter(ImageFilter.GaussianBlur(5))
    if k == 4:
        im = ImageEnhance.Brightness(im).enhance(0.5)
    burst.append((f"burstB_{k}.jpg", im))
for k, (name, im) in enumerate(burst):
    save(im, name, tB + datetime.timedelta(seconds=k))
expected["groups"].append(["orig_01.jpg"] + [n for n, _ in burst])
expected["bestBurstShouldNotBe"] = ["burstB_2.jpg", "burstB_4.jpg"]
# groups C/D: portraits and group photos (people clustering: the same faces must end up in the same person cluster)
for key, tag, ops in (("Group_Photo", "C", [("resized", 0.6, 90, 1.0), ("recompressed", 1.0, 40, 1.0)]),
                      ("Fishmonger", "D", [("bright", 1.0, 90, 1.2), ("small", 0.4, 80, 1.0)])):
    idx = next((i for i, p in enumerate(bases) if key in p.name), None)
    if idx is None:
        continue
    im = load(bases[idx]); w, h = im.size
    names = [f"orig_{idx:02d}.jpg"]
    for label, scale, q, bright in ops:
        v = im.resize((int(w * scale), int(h * scale)), Image.LANCZOS) if scale != 1.0 else im
        if bright != 1.0:
            v = ImageEnhance.Brightness(v).enhance(bright)
        name = f"dup{tag}_{label}.jpg"
        save(v, name, t0 + datetime.timedelta(days=idx, hours=5))
        names.append(name)
    expected["groups"].append(names)
    expected.setdefault("faceDuplicates", []).append(names)
json.dump(expected, open(out / "expected.json", "w"), indent=2)
print(len(list(out.glob("*.jpg"))), "files")
