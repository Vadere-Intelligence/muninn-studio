#!/usr/bin/env python3
"""Generative fill of the masked part of a run of frames with MiniMax-Remover (optional pack, non-commercial weights).

Runs in the pack's own Python environment as a separate process (like ProPainter). It never ships with Muninn: setup.sh downloads the pinned
source of MiniMax-Remover and its weights (CC BY-NC 4.0) into <pack>/minimax. Contract of IVideoFillRunner: reads frames/*.jpg and masks/*.png
(255 = fill) and writes the filled frames as PNG files into the output folder (same size as the input). Exit code 3 and the words
"out of memory" on stderr when every size it tried ran out of graphics memory (the caller then falls back to ProPainter).
"""
import argparse
import glob
import os
import sys

import cv2
import numpy as np
import torch


def fit(width, height, long_side):
    scale = long_side / max(width, height)
    w = max(64, int(round(width * scale / 16)) * 16)
    h = max(64, int(round(height * scale / 16)) * 16)
    return w, h


def windows(count, length, overlap):
    if count <= length:
        return [(0, count)]
    out = []
    start = 0
    while True:
        end = min(count, start + length)
        out.append((start, end))
        if end == count:
            break
        start = end - overlap
    return out


def run(pipe, frames, masks, size, length, overlap, steps, iterations, seed, device):
    w, h = size
    count = len(frames)
    small = [cv2.resize(f, (w, h), interpolation=cv2.INTER_AREA) for f in frames]
    smask = [cv2.resize(m, (w, h), interpolation=cv2.INTER_NEAREST) for m in masks]
    acc = np.zeros((count, h, w, 3), np.float32)
    weight = np.zeros((count, 1, 1, 1), np.float32)
    for (a, b) in windows(count, length, overlap):
        n = b - a
        # The model wants 4k+1 frames: repeat the last one when the window is shorter.
        target = ((n - 1 + 3) // 4) * 4 + 1
        idx = list(range(a, b)) + [b - 1] * (target - n)
        images = torch.from_numpy(np.stack([small[i] for i in idx])).float() / 127.5 - 1.0
        mk = torch.from_numpy(np.stack([(smask[i] > 127).astype(np.float32) for i in idx]))[..., None]
        generator = torch.Generator(device=device).manual_seed(seed)
        out = pipe(images=images, masks=mk, num_frames=target, height=h, width=w, num_inference_steps=steps, generator=generator, iterations=iterations).frames[0]
        out = np.asarray(out, dtype=np.float32)
        if out.max() <= 1.5:
            out = out * 255.0
        for j in range(n):
            ramp = 1.0
            if overlap and len(windows(count, length, overlap)) > 1:
                if j < overlap and a > 0:
                    ramp = (j + 1) / (overlap + 1)
                if (n - 1 - j) < overlap and b < count:
                    ramp = min(ramp, (n - j) / (overlap + 1))
            acc[a + j] += out[j] * ramp
            weight[a + j] += ramp
        torch.cuda.empty_cache()
    acc /= np.maximum(weight, 1e-6)
    return np.clip(acc, 0, 255).astype(np.uint8)


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--frames", required=True)
    p.add_argument("--masks", required=True)
    p.add_argument("--out", required=True)
    p.add_argument("--root", required=True, help="pack folder of MiniMax-Remover (src/ and weights vae, transformer, scheduler)")
    p.add_argument("--steps", type=int, default=6)
    p.add_argument("--iterations", type=int, default=2)
    p.add_argument("--seed", type=int, default=42)
    p.add_argument("--sizes", default="768,640,512", help="long side tried first, then smaller ones after an out-of-memory")
    p.add_argument("--lengths", default="33,17,9")
    a = p.parse_args()

    sys.path.insert(0, os.path.join(a.root, "src"))
    from diffusers.models import AutoencoderKLWan
    from diffusers.schedulers import UniPCMultistepScheduler
    from pipeline_minimax_remover import Minimax_Remover_Pipeline
    from transformer_minimax_remover import Transformer3DModel

    files = sorted(glob.glob(os.path.join(a.frames, "*.jpg")) + glob.glob(os.path.join(a.frames, "*.png")))
    mask_files = sorted(glob.glob(os.path.join(a.masks, "*.png")))
    if not files or len(files) != len(mask_files):
        print("frames and masks do not match", file=sys.stderr)
        return 2
    frames = [cv2.cvtColor(cv2.imread(f), cv2.COLOR_BGR2RGB) for f in files]
    masks = [cv2.imread(f, cv2.IMREAD_GRAYSCALE) for f in mask_files]
    height, width = frames[0].shape[:2]
    os.makedirs(a.out, exist_ok=True)

    device = torch.device("cuda:0")
    vae = AutoencoderKLWan.from_pretrained(os.path.join(a.root, "vae"), torch_dtype=torch.float16)
    transformer = Transformer3DModel.from_pretrained(os.path.join(a.root, "transformer"), torch_dtype=torch.float16)
    scheduler = UniPCMultistepScheduler.from_pretrained(os.path.join(a.root, "scheduler"))
    pipe = Minimax_Remover_Pipeline(transformer=transformer, vae=vae, scheduler=scheduler)
    pipe.to(device)

    result = None
    for side, length in zip([int(s) for s in a.sizes.split(",")], [int(s) for s in a.lengths.split(",")]):
        try:
            result = run(pipe, frames, masks, fit(width, height, side), length, min(8, (length - 1) // 2), a.steps, a.iterations, a.seed, device)
            break
        except torch.cuda.OutOfMemoryError:
            torch.cuda.empty_cache()
            print(f"out of memory at {side}px / {length} frames, trying smaller", file=sys.stderr)
    if result is None:
        print("out of memory: no size fitted", file=sys.stderr)
        return 3
    print(f"minimax: {len(result)} frames, peak graphics memory {torch.cuda.max_memory_allocated() / 2**30:.2f} GiB", file=sys.stderr)
    for i, f in enumerate(result):
        up = cv2.resize(f, (width, height), interpolation=cv2.INTER_CUBIC)
        cv2.imwrite(os.path.join(a.out, f"{i:05d}.png"), cv2.cvtColor(up, cv2.COLOR_RGB2BGR))
    return 0


if __name__ == "__main__":
    sys.exit(main())
