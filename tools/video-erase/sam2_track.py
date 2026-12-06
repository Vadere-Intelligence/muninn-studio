#!/usr/bin/env python
"""Follows one object through a folder of frames with the SAM 2 video predictor (memory attention), starting from the user's marked frames.

Usage: sam2_track.py --frames DIR --keys keys.json --out DIR --checkpoint FILE [--config NAME]
  DIR holds 00000.jpg, 00001.jpg ... ; keys.json is [{"frame": 12, "mask": "/path/mask.png"}, ...] (white = object);
  the result is DIR/00000.png ... one 0/255 mask per frame.
SAM 2 is Apache-2.0 (Meta). Run it with the Python of the video-erase pack.
"""
import argparse
import json
import os
import sys

import cv2
import numpy as np
import torch
from sam2.build_sam import build_sam2_video_predictor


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


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--frames", required=True)
    ap.add_argument("--keys", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--checkpoint", required=True)
    ap.add_argument("--device", default="auto", help="auto, cuda or cpu")
    ap.add_argument("--config", default="configs/sam2.1/sam2.1_hiera_t.yaml")
    args = ap.parse_args()

    keys = sorted(json.load(open(args.keys)), key=lambda k: k["frame"])
    names = sorted(f for f in os.listdir(args.frames) if f.endswith(".jpg"))
    os.makedirs(args.out, exist_ok=True)
    device = ("cuda" if torch.cuda.is_available() else "cpu") if args.device == "auto" else args.device
    predictor = build_sam2_video_predictor(args.config, args.checkpoint, device=device)
    dtype = torch.bfloat16 if device == "cuda" else torch.float32
    results = {}
    with torch.inference_mode(), torch.autocast(device, dtype=dtype, enabled=device == "cuda"):
        state = predictor.init_state(video_path=args.frames, offload_video_to_cpu=True, offload_state_to_cpu=True)
        for k in keys:
            m = imread(k["mask"], cv2.IMREAD_GRAYSCALE)
            predictor.add_new_mask(state, frame_idx=int(k["frame"]), obj_id=1, mask=torch.from_numpy(m > 127))
        first = int(keys[0]["frame"])
        for reverse in (False, True):
            for idx, _ids, logits in predictor.propagate_in_video(state, start_frame_idx=first, reverse=reverse):
                results[idx] = (logits[0, 0] > 0).cpu().numpy()
    for i in range(len(names)):
        m = results.get(i)
        if m is None:
            m = np.zeros(imread(os.path.join(args.frames, names[0]), cv2.IMREAD_GRAYSCALE).shape, dtype=bool)
        imwrite(os.path.join(args.out, "%05d.png" % i), (m.astype(np.uint8)) * 255)


if __name__ == "__main__":
    sys.exit(main())
