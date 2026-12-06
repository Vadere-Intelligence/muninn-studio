#!/usr/bin/env python3
"""Scene analysis for the video removal (pack environment, separate process, nothing here is bundled with Muninn).

For a folder of frames (the clip's range plus frames sampled from the rest of the source, in time order) it writes:

* persons/00000.png ... : one label image per frame, 0 = no person, 1..n = one id per detected person. People are found with RT-DETR (Apache-2.0,
  `PekingU/rtdetr_r50vd`, boxes) and cut out with the SAM 2 image predictor (Apache-2.0, the checkpoint the pack already has), so that the pixels of every
  person, still or moving, can be kept out of the samples the clean plate is built from. Boxes are bridged over one or two missed frames.
* homography.json : for every frame the 3x3 homography H that maps a point of the reference frame to the same point of that frame (pixels of the analysis
  frames), found with SIFT + RANSAC (OpenCV, Apache-2.0) on the parts of the picture that are neither a person nor the object being removed, chained from
  the reference outwards and checked against a direct match to the reference. Handles zoom, rotation and perspective, not parallax: the plate checks every
  region against the frames and gives up the ones that do not agree.

Usage: scene_prep.py --frames DIR --out DIR --ref N --detector DIR --sam2 FILE [--exclude DIR] [--index FILE] [--device auto|cuda|cpu]
"""
import argparse
import json
import os
import sys

import cv2
import numpy as np
import torch


def imread(path, flags=cv2.IMREAD_COLOR):
    """cv2.imread cannot open non-ASCII paths on Windows: decode the bytes instead."""
    data = np.fromfile(path, np.uint8)
    return cv2.imdecode(data, flags) if data.size else None


def imwrite(path, image):
    """cv2.imwrite cannot write non-ASCII paths on Windows: encode, then write the bytes."""
    ok, buffer = cv2.imencode(os.path.splitext(path)[1] or ".png", image)
    if not ok:
        raise IOError("Cannot encode " + path)
    buffer.tofile(path)

PERSON_THRESHOLD = 0.30


def log(message):
    print(message, file=sys.stderr, flush=True)


def iou(a, b):
    x0 = max(a[0], b[0])
    y0 = max(a[1], b[1])
    x1 = min(a[2], b[2])
    y1 = min(a[3], b[3])
    inter = max(0.0, x1 - x0) * max(0.0, y1 - y0)
    union = (a[2] - a[0]) * (a[3] - a[1]) + (b[2] - b[0]) * (b[3] - b[1]) - inter
    return inter / union if union > 0 else 0.0


def bridge(boxes, source_index):
    """Adds a box where a person seen on both sides of one or two consecutive frames was missed in between (the detector blinks)."""
    n = len(boxes)
    added = [[] for _ in range(n)]
    for i in range(1, n - 1):
        if source_index[i + 1] - source_index[i - 1] != 2:
            continue
        for a in boxes[i - 1]:
            for b in boxes[i + 1]:
                mean = [(a[k] + b[k]) / 2 for k in range(4)]
                if iou(a, b) > 0.3 and not any(iou(mean, d) > 0.3 for d in boxes[i]) and not any(iou(mean, d) > 0.3 for d in added[i]):
                    added[i].append(mean)
    for i in range(1, n - 2):
        if source_index[i + 2] - source_index[i - 1] != 3:
            continue
        for a in boxes[i - 1]:
            for b in boxes[i + 2]:
                if iou(a, b) <= 0.2:
                    continue
                for step, j in ((1, i), (2, i + 1)):
                    t = step / 3.0
                    box = [a[k] * (1 - t) + b[k] * t for k in range(4)]
                    if not any(iou(box, d) > 0.3 for d in boxes[j]) and not any(iou(box, d) > 0.3 for d in added[j]):
                        added[j].append(box)
    return [boxes[i] + added[i] for i in range(n)]


def detect_people(files, detector_dir, device):
    from transformers import RTDetrForObjectDetection, RTDetrImageProcessor

    processor = RTDetrImageProcessor.from_pretrained(detector_dir)
    model = RTDetrForObjectDetection.from_pretrained(detector_dir).to(device).eval()
    if device == "cuda":
        model = model.half()
    person_id = [k for k, v in model.config.id2label.items() if v == "person"][0]
    boxes = []
    for f in files:
        image = cv2.cvtColor(imread(f), cv2.COLOR_BGR2RGB)
        inputs = processor(images=image, return_tensors="pt").to(device)
        if device == "cuda":
            inputs["pixel_values"] = inputs["pixel_values"].half()
        with torch.inference_mode():
            outputs = model(**inputs)
        result = processor.post_process_object_detection(outputs, target_sizes=torch.tensor([image.shape[:2]]), threshold=PERSON_THRESHOLD)[0]
        found = []
        for score, label, box in zip(result["scores"], result["labels"], result["boxes"]):
            if int(label) == person_id:
                found.append([float(v) for v in box.cpu().tolist()])
        boxes.append(found)
    del model
    if device == "cuda":
        torch.cuda.empty_cache()
    return boxes


def cut_people(files, boxes, checkpoint, device, out_dir):
    from sam2.build_sam import build_sam2
    from sam2.sam2_image_predictor import SAM2ImagePredictor

    predictor = SAM2ImagePredictor(build_sam2("configs/sam2.1/sam2.1_hiera_t.yaml", checkpoint, device=device))
    dtype = torch.bfloat16 if device == "cuda" else torch.float32
    os.makedirs(out_dir, exist_ok=True)
    for i, f in enumerate(files):
        image = cv2.cvtColor(imread(f), cv2.COLOR_BGR2RGB)
        h, w = image.shape[:2]
        label = np.zeros((h, w), np.uint8)
        # Big people first: whoever is in front (usually the lower, bigger box) is written last.
        ordered = sorted(boxes[i], key=lambda b: -((b[2] - b[0]) * (b[3] - b[1])))[:200]
        if ordered:
            with torch.inference_mode(), torch.autocast(device, dtype=dtype, enabled=device == "cuda"):
                predictor.set_image(image)
                for k, box in enumerate(ordered):
                    masks, scores, _ = predictor.predict(box=np.array(box, dtype=np.float32), multimask_output=False)
                    m = masks[0] > 0
                    area = (box[2] - box[0]) * (box[3] - box[1])
                    if m.sum() < 0.2 * area:
                        # SAM gave up: an ellipse inside the box is safer than nothing.
                        m = np.zeros((h, w), np.uint8)
                        cv2.ellipse(m, (int((box[0] + box[2]) / 2), int((box[1] + box[3]) / 2)), (max(1, int((box[2] - box[0]) / 2.4)), max(1, int((box[3] - box[1]) / 2.1))), 0, 0, 360, 1, -1)
                        m = m > 0
                    label[m] = min(255, k + 1)
        imwrite(os.path.join(out_dir, "%05d.png" % i), label)
    del predictor
    if device == "cuda":
        torch.cuda.empty_cache()


def corner_shift(h_matrix, w, h):
    corners = np.array([[0, 0], [w, 0], [w, h], [0, h], [w / 2, h / 2]], np.float32).reshape(-1, 1, 2)
    moved = cv2.perspectiveTransform(corners, h_matrix.astype(np.float64)).reshape(-1, 2)
    return float(np.abs(moved - corners.reshape(-1, 2)).max())


def sane(h_matrix, w, h):
    if h_matrix is None or not np.all(np.isfinite(h_matrix)):
        return False
    a = h_matrix[:2, :2]
    det = np.linalg.det(a)
    if det < 0.6 or det > 1.7:
        return False
    if abs(h_matrix[2, 0]) * w > 0.35 or abs(h_matrix[2, 1]) * h > 0.35:
        return False
    return corner_shift(h_matrix, w, h) < 0.6 * max(w, h)


def features(gray, mask, sift):
    keypoints, descriptors = sift.detectAndCompute(gray, mask)
    return keypoints, descriptors


def match(feat_a, feat_b, matcher):
    ka, da = feat_a
    kb, db = feat_b
    if da is None or db is None or len(ka) < 12 or len(kb) < 12:
        return None, 0
    pairs = matcher.knnMatch(da, db, k=2)
    good = [p[0] for p in pairs if len(p) == 2 and p[0].distance < 0.75 * p[1].distance]
    if len(good) < 12:
        return None, 0
    src = np.float32([ka[m.queryIdx].pt for m in good]).reshape(-1, 1, 2)
    dst = np.float32([kb[m.trainIdx].pt for m in good]).reshape(-1, 1, 2)
    h_matrix, inliers = cv2.findHomography(src, dst, cv2.USAC_MAGSAC, 2.0, maxIters=5000, confidence=0.999)
    if h_matrix is None:
        return None, 0
    return h_matrix, int(inliers.sum())


def estimate_homographies(files, persons_dir, exclude_dir, ref):
    n = len(files)
    sift = cv2.SIFT_create(nfeatures=3500)
    matcher = cv2.BFMatcher(cv2.NORM_L2)
    feats = []
    size = None
    for i, f in enumerate(files):
        gray = imread(f, cv2.IMREAD_GRAYSCALE)
        size = gray.shape[1], gray.shape[0]
        keep = np.full(gray.shape, 255, np.uint8)
        label = imread(os.path.join(persons_dir, "%05d.png" % i), cv2.IMREAD_GRAYSCALE)
        if label is not None:
            keep[cv2.dilate((label > 0).astype(np.uint8), np.ones((15, 15), np.uint8)) > 0] = 0
        if exclude_dir:
            obj = imread(os.path.join(exclude_dir, "%05d.png" % i), cv2.IMREAD_GRAYSCALE)
            if obj is not None:
                keep[cv2.dilate((obj > 127).astype(np.uint8), np.ones((9, 9), np.uint8)) > 0] = 0
        feats.append(features(gray, keep, sift))
    w, h = size
    steps = {}
    for i in range(n - 1):
        steps[i] = match(feats[i], feats[i + 1], matcher)
    chain = [np.eye(3) for _ in range(n)]
    ok = [True] * n
    inl = [0] * n
    for i in range(ref + 1, n):
        hm, count = steps[i - 1]
        if hm is not None and count >= 25 and sane(hm, w, h):
            chain[i] = hm @ chain[i - 1]
            inl[i] = count
        else:
            chain[i] = chain[i - 1]
            ok[i] = False
    for i in range(ref - 1, -1, -1):
        hm, count = steps[i]
        if hm is not None and count >= 25 and sane(hm, w, h):
            chain[i] = np.linalg.inv(hm) @ chain[i + 1]
            inl[i] = count
        else:
            chain[i] = chain[i + 1]
            ok[i] = False
    result = []
    for i in range(n):
        h_final = chain[i]
        if i == ref:
            result.append((np.eye(3), True, 9999))
            continue
        direct, count = match(feats[ref], feats[i], matcher)
        if direct is not None and count >= 40 and sane(direct, w, h):
            # The direct match wins when it agrees with the chain, or when the chain is broken: the chain adds up the error of every step.
            gap = corner_shift(direct @ np.linalg.inv(h_final), w, h) if ok[i] else 0
            if (not ok[i]) or gap < 10:
                h_final = direct
                ok[i] = True
                inl[i] = max(inl[i], count)
        result.append((h_final / h_final[2, 2], ok[i], inl[i]))
    # A locked-off camera: the estimate is noise around the identity, so use the identity (no blur from sub-pixel jitter).
    biggest = max(corner_shift(m, w, h) for m, _, _ in result)
    snap = biggest < 0.9
    out = []
    for m, good, count in result:
        out.append({"H": (np.eye(3) if snap or corner_shift(m, w, h) < 0.35 else m).flatten().tolist(), "ok": bool(good), "inliers": int(count)})
    return {"w": w, "h": h, "ref": ref, "static": bool(snap), "frames": out}


def drop_static_people(files, persons_dir, result, ref):
    """Posters, statues and screens show people too: a "person" that sits in the same place of the scene in most of the frames is part of the background
    (a seated person who never moves is background as well), so it is not left out of the samples."""
    n = len(files)
    h_all = [np.array(f["H"], np.float64).reshape(3, 3) for f in result["frames"]]
    w, h = result["w"], result["h"]
    total = np.zeros((h, w), np.float32)
    used = 0
    labels = []
    for i in range(n):
        label = imread(os.path.join(persons_dir, "%05d.png" % i), cv2.IMREAD_GRAYSCALE)
        labels.append(label)
        if not result["frames"][i]["ok"]:
            continue
        mask = (label > 0).astype(np.float32)
        total += cv2.warpPerspective(mask, h_all[i], (w, h), flags=cv2.INTER_NEAREST | cv2.WARP_INVERSE_MAP)
        used += 1
    if used < 8:
        return 0
    static_ref = (total / used > 0.7).astype(np.uint8)
    if static_ref.sum() == 0:
        return 0
    static_ref = cv2.dilate(static_ref, np.ones((5, 5), np.uint8))
    removed = 0
    for i in range(n):
        static = cv2.warpPerspective(static_ref, h_all[i], (w, h), flags=cv2.INTER_NEAREST)
        label = labels[i]
        hit = (static > 0) & (label > 0)
        if hit.any():
            label[hit] = 0
            imwrite(os.path.join(persons_dir, "%05d.png" % i), label)
            removed += 1
    return removed


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--frames", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--ref", type=int, default=0)
    ap.add_argument("--detector", required=True)
    ap.add_argument("--sam2", required=True)
    ap.add_argument("--exclude", default=None)
    ap.add_argument("--index", default=None, help="json list: the source frame number of every analysis frame (to tell neighbours)")
    ap.add_argument("--device", default="auto")
    a = ap.parse_args()

    files = sorted(os.path.join(a.frames, f) for f in os.listdir(a.frames) if f.endswith(".jpg"))
    source_index = json.load(open(a.index)) if a.index else list(range(len(files)))
    device = ("cuda" if torch.cuda.is_available() else "cpu") if a.device == "auto" else a.device
    os.makedirs(a.out, exist_ok=True)
    persons_dir = os.path.join(a.out, "persons")
    try:
        boxes = detect_people(files, a.detector, device)
        boxes = bridge(boxes, source_index)
        log("people per frame: mean %.2f" % (sum(len(b) for b in boxes) / max(1, len(boxes))))
        cut_people(files, boxes, a.sam2, device, persons_dir)
    except torch.cuda.OutOfMemoryError:
        print("out of memory", file=sys.stderr)
        return 3
    result = estimate_homographies(files, persons_dir, a.exclude, a.ref)
    log("static people (posters, statues) given back to the background in %d frames" % drop_static_people(files, persons_dir, result, a.ref))
    log("homographies: static=%s, usable %d of %d" % (result["static"], sum(1 for f in result["frames"] if f["ok"]), len(files)))
    with open(os.path.join(a.out, "homography.json"), "w") as fh:
        json.dump(result, fh)
    return 0


if __name__ == "__main__":
    sys.exit(main())
