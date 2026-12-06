"""Builds the lot-3b test photos (old / degraded portraits and synthetic red eyes) from the CC photos in ~/projects/photostory-media.
  export-env/.venv/bin/python scripts/make-lot3b-testdata.py [out_dir]     (default ~/projects/photostory/out/lot3b)
Outputs, per portrait: <name>.old.jpg (downscaled, blurred, noisy, sepia, scratches, dust), <name>.redeye.jpg (red pupils painted on).
"""
import os, sys, pathlib, numpy as np
from PIL import Image, ImageFilter
import onnxruntime as ort

HOME = pathlib.Path.home()
MEDIA = HOME / "projects/photostory-media/photos"
OUT = pathlib.Path(sys.argv[1]) if len(sys.argv) > 1 else HOME / "projects/photostory/out/lot3b"
OUT.mkdir(parents=True, exist_ok=True)
PORTRAITS = ["Smiling_woman_pink_shirt.jpg", "Smiling_woman_The_Gambia_March_2005_.jpg", "Fishmonger_smiling.jpg", "Laotian_man_at_the_temple.jpg", "Tourist_Group_5942728855_.jpg"]
rng = np.random.default_rng(7)
yunet = ort.InferenceSession(str(pathlib.Path(os.environ.get("MUNINN_MODELS") or pathlib.Path(os.environ.get("MUNINN_TOOLS") or HOME / "projects/photostory-tools") / "models") / "yunet.onnx"), providers=["CPUExecutionProvider"])


def detect(img):
    w, h = img.size
    scale = 640 / max(w, h)
    nw, nh = round(w * scale), round(h * scale)
    arr = np.zeros((1, 3, 640, 640), np.float32)
    small = np.asarray(img.resize((nw, nh), Image.BILINEAR), np.float32)[:, :, ::-1]
    arr[0, :, :nh, :nw] = small.transpose(2, 0, 1)
    names = [f"{k}_{s}" for k in ("cls", "obj", "bbox", "kps") for s in (8, 16, 32)]
    o = dict(zip(names, yunet.run(names, {"input": arr})))
    faces = []
    for stride in (8, 16, 32):
        cls, obj, bbox, kps = (o[f"{k}_{stride}"][0] for k in ("cls", "obj", "bbox", "kps"))
        n = 640 // stride
        for i in range(n * n):
            sc = np.sqrt(np.clip(cls[i, 0], 0, 1) * np.clip(obj[i, 0], 0, 1))
            if sc < 0.85:
                continue
            r, c = divmod(i, n)
            lm = [((kps[i, 2 * j] + c) * stride / scale, (kps[i, 2 * j + 1] + r) * stride / scale) for j in range(5)]
            bw = np.exp(bbox[i, 2]) * stride / scale
            faces.append((sc, bw, lm))
    faces.sort(key=lambda f: -f[0])
    kept = []
    for f in faces:
        if all(np.hypot(f[2][2][0] - k[2][2][0], f[2][2][1] - k[2][2][1]) > f[1] * 0.5 for k in kept):
            kept.append(f)
    return kept


def old(img):
    w, h = img.size
    s = 640 / max(w, h)
    img = img.resize((round(w * s), round(h * s)), Image.LANCZOS)
    g = np.asarray(img.convert("L"), np.float32) / 255
    g = np.asarray(Image.fromarray((g * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(1.6)), np.float32) / 255
    g = np.clip((g - 0.5) * 0.8 + 0.52, 0, 1)
    g += rng.normal(0, 0.06, g.shape)
    sepia = np.stack([g * 1.08, g * 0.95, g * 0.76], -1)
    im = Image.fromarray((np.clip(sepia, 0, 1) * 255).astype(np.uint8))
    a = np.asarray(im, np.float32)
    hh, ww = g.shape
    for _ in range(14):  # scratches: thin bright / dark vertical-ish lines
        x = rng.integers(0, ww)
        x2 = x + rng.integers(-12, 12)
        v = 255 if rng.random() < 0.6 else 20
        for y in range(rng.integers(0, hh // 2), hh):
            xx = int(x + (x2 - x) * y / hh)
            if rng.random() < 0.97 and 0 <= xx < ww:
                a[y, xx, :] = a[y, xx, :] * 0.3 + v * 0.7
            if rng.random() < 0.01:
                break
    for _ in range(120):  # dust
        x, y = rng.integers(0, ww), rng.integers(0, hh)
        r = rng.integers(1, 3)
        a[max(0, y - r):y + r, max(0, x - r):x + r, :] = 235 if rng.random() < 0.7 else 30
    return Image.fromarray(np.clip(a, 0, 255).astype(np.uint8))


def redeye(img):
    a = np.asarray(img, np.float32).copy()
    h, w = a.shape[:2]
    yy, xx = np.mgrid[0:h, 0:w]
    found = detect(img)
    for _, bw, lm in found[:4]:
        eyes = lm[:2]
        dist = np.hypot(eyes[0][0] - eyes[1][0], eyes[0][1] - eyes[1][1])
        rad = max(2.0, dist * 0.075)
        for ex, ey in eyes:
            d = np.hypot(xx - ex, yy - ey) / rad
            m = np.clip(1.25 - d, 0, 1)[..., None]
            red = np.array([215, 25, 20], np.float32) * (0.75 + 0.25 * np.clip(1 - d, 0, 1))[..., None]
            a = a * (1 - m) + red * m
    return Image.fromarray(np.clip(a, 0, 255).astype(np.uint8)), len(found)


for name in PORTRAITS:
    src = Image.open(MEDIA / name).convert("RGB")
    from PIL import ImageOps
    src = ImageOps.exif_transpose(src)
    stem = pathlib.Path(name).stem
    old(src).save(OUT / f"{stem}.old.jpg", quality=82)
    r, n = redeye(src)
    mx = 2000 / max(r.size)
    if mx < 1:
        r = r.resize((round(r.width * mx), round(r.height * mx)), Image.LANCZOS)
    r.save(OUT / f"{stem}.redeye.jpg", quality=92)
    print(stem, "faces", n)
