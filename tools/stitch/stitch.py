#!/usr/bin/env python3
"""Panorama tools for Muninn (OpenCV, BSD-3-Clause). Run with the venv that has opencv-python-headless:
  <tools>/stitch-env/bin/python stitch.py detect  img1 img2 ...      -> JSON on stdout: which neighbours overlap like the frames of one panorama
  <tools>/stitch-env/bin/python stitch.py stitch  --out pano.jpg img1 img2 ...   -> JSON on stdout: { ok, width, height }

detect: consecutive images are matched with SIFT features and a RANSAC homography on small copies. Two shots belong to the same panorama when they
share enough features, the camera moved sideways or up (the picture shifted by at least 8 % of its size: a burst of the same scene is not a panorama)
and the match is steady (inliers). Neighbours that pass are chained into groups of up to 12 pictures.
"""
import json
import sys

import cv2
import numpy as np

SMALL = 900
MIN_INLIERS = 30
MIN_INLIER_RATIO = 0.3
MIN_SHIFT = 0.08
MAX_GROUP = 12


def load(path, side=None):
    image = cv2.imread(path, cv2.IMREAD_COLOR)  # applies the EXIF orientation
    if image is None:
        raise ValueError("cannot read " + path)
    if side is not None:
        scale = side / max(image.shape[:2])
        if scale < 1:
            image = cv2.resize(image, None, fx=scale, fy=scale, interpolation=cv2.INTER_AREA)
    return image


def features(image, sift):
    grey = cv2.cvtColor(image, cv2.COLOR_BGR2GRAY)
    return sift.detectAndCompute(grey, None)


def pair_overlap(a, b):
    """Returns (inliers, ratio, shift) of the best match between two feature sets, or None."""
    ka, da, size = a
    kb, db, _ = b
    if da is None or db is None or len(ka) < 20 or len(kb) < 20:
        return None
    matcher = cv2.BFMatcher(cv2.NORM_L2)
    good = []
    for pair in matcher.knnMatch(da, db, k=2):
        if len(pair) == 2 and pair[0].distance < 0.7 * pair[1].distance:
            good.append(pair[0])
    if len(good) < MIN_INLIERS:
        return None
    src = np.float32([ka[m.queryIdx].pt for m in good]).reshape(-1, 1, 2)
    dst = np.float32([kb[m.trainIdx].pt for m in good]).reshape(-1, 1, 2)
    matrix, mask = cv2.findHomography(src, dst, cv2.RANSAC, 4.0)
    if matrix is None:
        return None
    inliers = int(mask.sum())
    ratio = inliers / len(good)
    h, w = size
    centre = np.float32([[[w / 2, h / 2]]])
    moved = cv2.perspectiveTransform(centre, matrix)[0][0]
    shift = float(np.hypot((moved[0] - centre[0][0][0]) / w, (moved[1] - centre[0][0][1]) / h))
    return inliers, ratio, shift


def detect(paths):
    sift = cv2.SIFT_create(nfeatures=1500)
    feats = []
    for p in paths:
        try:
            image = load(p, SMALL)
            keypoints, descriptors = features(image, sift)
            feats.append((keypoints, descriptors, image.shape[:2]))
        except ValueError:
            feats.append(None)
    links = []
    for i in range(len(paths) - 1):
        a, b = feats[i], feats[i + 1]
        found = pair_overlap(a, b) if a is not None and b is not None else None
        ok = found is not None and found[0] >= MIN_INLIERS and found[1] >= MIN_INLIER_RATIO and MIN_SHIFT <= found[2] <= 0.75
        links.append(ok)
    groups = []
    current = [0]
    for i, ok in enumerate(links):
        if ok and len(current) < MAX_GROUP:
            current.append(i + 1)
        else:
            if len(current) > 1:
                groups.append(current)
            current = [i + 1]
    if len(current) > 1:
        groups.append(current)
    return {"groups": groups}


def crop_black(image):
    """Cuts the black borders the stitcher leaves around the picture (largest inner rectangle, found by shrinking)."""
    grey = cv2.cvtColor(image, cv2.COLOR_BGR2GRAY)
    mask = (grey > 8).astype(np.uint8)
    ys, xs = np.where(mask > 0)
    if len(xs) == 0:
        return image
    x0, x1, y0, y1 = xs.min(), xs.max() + 1, ys.min(), ys.max() + 1
    mask = mask[y0:y1, x0:x1]
    image = image[y0:y1, x0:x1]
    h, w = mask.shape
    top, bottom, left, right = 0, h, 0, w
    step = max(1, min(h, w) // 200)
    # shrink the side with the most black until the rectangle is almost clean (99.7 % lit)
    for _ in range(4000):
        window = mask[top:bottom, left:right]
        if window.size == 0 or window.mean() >= 0.997:
            break
        rows = window.mean(axis=1)
        cols = window.mean(axis=0)
        candidates = [
            ("top", rows[:step].mean() if len(rows) > step else 1.0),
            ("bottom", rows[-step:].mean() if len(rows) > step else 1.0),
            ("left", cols[:step].mean() if len(cols) > step else 1.0),
            ("right", cols[-step:].mean() if len(cols) > step else 1.0),
        ]
        side = min(candidates, key=lambda c: c[1])[0]
        if side == "top":
            top += step
        elif side == "bottom":
            bottom -= step
        elif side == "left":
            left += step
        else:
            right -= step
    if right - left < w * 0.5 or bottom - top < h * 0.5:
        return image
    return image[top:bottom, left:right]


def stitch(paths, out):
    images = [load(p, 2400) for p in paths]
    stitcher = cv2.Stitcher_create(cv2.Stitcher_PANORAMA)
    status, pano = stitcher.stitch(images)
    if status != cv2.Stitcher_OK:
        names = {1: "need more images", 2: "homography estimation failed", 3: "camera parameters adjustment failed"}
        return {"ok": False, "error": names.get(int(status), "stitching failed"), "status": int(status)}
    pano = crop_black(pano)
    cv2.imwrite(out, pano, [cv2.IMWRITE_JPEG_QUALITY, 93])
    return {"ok": True, "width": int(pano.shape[1]), "height": int(pano.shape[0])}


def main(argv):
    if len(argv) < 2:
        print(json.dumps({"error": "usage: stitch.py detect|stitch ..."}))
        return 2
    command = argv[1]
    if command == "detect":
        print(json.dumps(detect(argv[2:])))
        return 0
    if command == "stitch" and "--out" in argv:
        i = argv.index("--out")
        out = argv[i + 1]
        paths = argv[2:i] + argv[i + 2:]
        print(json.dumps(stitch(paths, out)))
        return 0
    print(json.dumps({"error": "unknown command"}))
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv))
