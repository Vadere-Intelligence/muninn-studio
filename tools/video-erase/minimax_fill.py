#!/usr/bin/env python3
"""Generative fill of the masked part of a run of frames with the MiniMax-Remover weights (optional pack, non-commercial weights).

Our own inference code, written against the building blocks of `diffusers` (Apache-2.0) and the tensor names and config of the published checkpoint
(`zibojia/minimax-remover`, weights CC BY-NC 4.0). The authors' GitHub repository states no licence, so none of its code is used, copied or downloaded:
the transformer below is the standard Wan-style DiT block stack (self-attention with rotary embeddings, feed-forward, adaLN-zero from the timestep) without
cross-attention, and the sampling follows what the weights need: the noisy video latent, the latent of the masked video and the latent of the mask are
concatenated (16 + 16 + 16 channels) and the model predicts the flow; six UniPC steps, no classifier-free guidance.

Runs in the pack's own Python environment as a separate process. It never ships with Muninn: setup_minimax.sh downloads the weights on the user's machine.

Two ways to run it:
  --serve              reads one JSON job per line on stdin ({"frames", "masks", "out"} folders), answers one JSON line each on stdout; the weights are loaded
                       once and kept for every job of a run (a job is a chunk of frames). Ends when stdin closes.
  --frames/--masks/--out   one job, then exit (the old way).
Contract of a job: frames/*.jpg and masks/*.png (255 = fill) in, filled frames written as PNG files into out (same size as the input). Status "oom" when every
size it tried ran out of graphics memory (the caller then falls back to ProPainter).
"""
import argparse
import glob
import json
import math
import os
import sys

import cv2
import numpy as np
import torch
import torch.nn as nn
import torch.nn.functional as F
from diffusers.models import AutoencoderKLWan
from diffusers.models.attention import FeedForward
from diffusers.models.embeddings import TimestepEmbedding, Timesteps
from diffusers.models.normalization import RMSNorm
from diffusers.models.transformers.transformer_wan import WanRotaryPosEmbed
from diffusers.schedulers import UniPCMultistepScheduler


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


class Attention(nn.Module):
    """Multi-head self-attention with RMS-normalised queries and keys (the norm runs across all heads)."""

    def __init__(self, dim, heads, eps):
        super().__init__()
        self.heads = heads
        self.to_q = nn.Linear(dim, dim)
        self.to_k = nn.Linear(dim, dim)
        self.to_v = nn.Linear(dim, dim)
        self.to_out = nn.ModuleList([nn.Linear(dim, dim), nn.Dropout(0.0)])
        self.norm_q = RMSNorm(dim, eps=eps)
        self.norm_k = RMSNorm(dim, eps=eps)

    def forward(self, x, rotary):
        q = self.norm_q(self.to_q(x)).unflatten(2, (self.heads, -1)).transpose(1, 2)
        k = self.norm_k(self.to_k(x)).unflatten(2, (self.heads, -1)).transpose(1, 2)
        v = self.to_v(x).unflatten(2, (self.heads, -1)).transpose(1, 2)

        def rotate(t):
            t64 = torch.view_as_complex(t.to(torch.float64).unflatten(3, (-1, 2)))
            return torch.view_as_real(t64 * rotary).flatten(3, 4).type_as(t)

        out = F.scaled_dot_product_attention(rotate(q), rotate(k), v)
        out = out.transpose(1, 2).flatten(2, 3).type_as(q)
        return self.to_out[1](self.to_out[0](out))


class Block(nn.Module):
    def __init__(self, dim, ffn_dim, heads, eps):
        super().__init__()
        self.norm1 = nn.LayerNorm(dim, eps, elementwise_affine=False)
        self.attn1 = Attention(dim, heads, eps)
        self.ffn = FeedForward(dim, inner_dim=ffn_dim, activation_fn="gelu-approximate")
        self.norm2 = nn.LayerNorm(dim, eps, elementwise_affine=False)
        self.scale_shift_table = nn.Parameter(torch.zeros(1, 6, dim))

    def forward(self, x, temb, rotary):
        shift_a, scale_a, gate_a, shift_f, scale_f, gate_f = (self.scale_shift_table + temb.float()).chunk(6, dim=1)
        h = (self.norm1(x.float()) * (1 + scale_a) + shift_a).type_as(x)
        x = (x.float() + self.attn1(h, rotary) * gate_a).type_as(x)
        h = (self.norm2(x.float()) * (1 + scale_f) + shift_f).type_as(x)
        x = (x.float() + self.ffn(h).float() * gate_f).type_as(x)
        return x


class TimeEmbedding(nn.Module):
    def __init__(self, dim, freq_dim, proj_dim):
        super().__init__()
        self.timesteps_proj = Timesteps(num_channels=freq_dim, flip_sin_to_cos=True, downscale_freq_shift=0)
        self.time_embedder = TimestepEmbedding(in_channels=freq_dim, time_embed_dim=dim)
        self.act_fn = nn.SiLU()
        self.time_proj = nn.Linear(dim, proj_dim)

    def forward(self, timestep):
        t = self.timesteps_proj(timestep).to(next(self.time_embedder.parameters()).dtype)
        temb = self.time_embedder(t).type_as(self.time_proj.weight)
        return temb, self.time_proj(self.act_fn(temb))


class RemoverTransformer(nn.Module):
    def __init__(self, config):
        super().__init__()
        self.patch = tuple(config["patch_size"])
        heads = config["num_attention_heads"]
        dim = heads * config["attention_head_dim"]
        eps = config["eps"]
        self.rope = WanRotaryPosEmbed(config["attention_head_dim"], self.patch, config["rope_max_seq_len"])
        self.patch_embedding = nn.Conv3d(config["in_channels"], dim, kernel_size=self.patch, stride=self.patch)
        self.condition_embedder = TimeEmbedding(dim, config["freq_dim"], dim * 6)
        self.blocks = nn.ModuleList([Block(dim, config["ffn_dim"], heads, eps) for _ in range(config["num_layers"])])
        self.norm_out = nn.LayerNorm(dim, eps, elementwise_affine=False)
        self.proj_out = nn.Linear(dim, config["out_channels"] * math.prod(self.patch))
        self.scale_shift_table = nn.Parameter(torch.zeros(1, 2, dim))

    def forward(self, x, timestep):
        b, _, frames, height, width = x.shape
        pt, ph, pw = self.patch
        rotary = self.rope(x)
        x = self.patch_embedding(x).flatten(2).transpose(1, 2)
        temb, proj = self.condition_embedder(timestep)
        proj = proj.unflatten(1, (6, -1))
        for block in self.blocks:
            x = block(x, proj, rotary)
        shift, scale = (self.scale_shift_table + temb.unsqueeze(1)).chunk(2, dim=1)
        x = (self.norm_out(x.float()) * (1 + scale) + shift).type_as(x)
        x = self.proj_out(x)
        x = x.reshape(b, frames // pt, height // ph, width // pw, pt, ph, pw, -1)
        x = x.permute(0, 7, 1, 4, 2, 5, 3, 6)
        return x.flatten(6, 7).flatten(4, 5).flatten(2, 3)


def load_transformer(root, device):
    from safetensors.torch import load_file

    with open(os.path.join(root, "transformer", "config.json")) as fh:
        config = json.load(fh)
    model = RemoverTransformer(config).to(torch.float16)
    state = load_file(os.path.join(root, "transformer", "diffusion_pytorch_model.safetensors"))
    # The 'freqs' of the rotary embedding are computed, not stored.
    missing, unexpected = model.load_state_dict(state, strict=False)
    missing = [k for k in missing if not k.startswith("rope.")]
    if missing or unexpected:
        raise RuntimeError("checkpoint does not match: missing %s, unexpected %s" % (missing[:3], unexpected[:3]))
    return model.to(device).eval()


class Remover:
    def __init__(self, root, device):
        self.device = device
        self.vae = AutoencoderKLWan.from_pretrained(os.path.join(root, "vae"), torch_dtype=torch.float16).to(device).eval()
        self.transformer = load_transformer(root, device)
        self.scheduler = UniPCMultistepScheduler.from_pretrained(os.path.join(root, "scheduler"))
        mean = torch.tensor(self.vae.config.latents_mean).view(1, self.vae.config.z_dim, 1, 1, 1).to(device, torch.float16)
        inv_std = (1.0 / torch.tensor(self.vae.config.latents_std)).view(1, self.vae.config.z_dim, 1, 1, 1).to(device, torch.float16)
        self.mean, self.inv_std = mean, inv_std

    @torch.no_grad()
    def window(self, images, masks, steps, seed):
        """images: (F, H, W, 3) float in [-1, 1]; masks: (F, H, W) float 0/1. F must be 4k+1. Returns (F, H, W, 3) float in [0, 1]."""
        frames, height, width = masks.shape
        dev = self.device
        img = images.permute(3, 0, 1, 2)[None].to(dev, torch.float16)
        msk = masks[None, None].repeat(1, 3, 1, 1, 1).to(dev, torch.float16)
        masked = img * (1 - msk)
        masked_latents = (self.vae.encode(masked).latent_dist.mode() - self.mean) * self.inv_std
        mask_latents = (self.vae.encode(2 * msk - 1.0).latent_dist.mode() - self.mean) * self.inv_std
        generator = torch.Generator(device=dev).manual_seed(seed)
        latents = torch.randn(masked_latents.shape, generator=generator, device=dev, dtype=torch.float16)
        self.scheduler.set_timesteps(steps, device=dev)
        for t in self.scheduler.timesteps:
            model_input = torch.cat([latents, masked_latents, mask_latents], dim=1)
            noise = self.transformer(model_input, t.expand(latents.shape[0]))
            latents = self.scheduler.step(noise, t, latents, return_dict=False)[0]
        video = self.vae.decode(latents.half() / self.inv_std + self.mean, return_dict=False)[0]
        video = (video / 2 + 0.5).clamp(0, 1)
        return video[0].permute(1, 2, 3, 0).float().cpu()


def fit(width, height, long_side):
    scale = long_side / max(width, height)
    return max(64, int(round(width * scale / 16)) * 16), max(64, int(round(height * scale / 16)) * 16)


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


def run(remover, frames, masks, size, length, overlap, steps, iterations, seed):
    w, h = size
    count = len(frames)
    small = [cv2.resize(f, (w, h), interpolation=cv2.INTER_AREA) for f in frames]
    kernel = cv2.getStructuringElement(cv2.MORPH_CROSS, (3, 3))
    smask = []
    for m in masks:
        mm = (cv2.resize(m, (w, h), interpolation=cv2.INTER_NEAREST) > 127).astype(np.uint8)
        smask.append(cv2.dilate(mm, kernel, iterations=iterations) if iterations > 0 else mm)
    acc = np.zeros((count, h, w, 3), np.float32)
    weight = np.zeros((count, 1, 1, 1), np.float32)
    plan = windows(count, length, overlap)
    for (a, b) in plan:
        n = b - a
        # The model wants 4k+1 frames: repeat the last one when the window is shorter.
        target = ((n - 1 + 3) // 4) * 4 + 1
        idx = list(range(a, b)) + [b - 1] * (target - n)
        images = torch.from_numpy(np.stack([small[i] for i in idx])).float() / 127.5 - 1.0
        mk = torch.from_numpy(np.stack([smask[i].astype(np.float32) for i in idx]))
        out = remover.window(images, mk, steps, seed).numpy() * 255.0
        for j in range(n):
            ramp = 1.0
            if overlap and len(plan) > 1:
                if j < overlap and a > 0:
                    ramp = (j + 1) / (overlap + 1)
                if (n - 1 - j) < overlap and b < count:
                    ramp = min(ramp, (n - j) / (overlap + 1))
            acc[a + j] += out[j] * ramp
            weight[a + j] += ramp
        torch.cuda.empty_cache()
    acc /= np.maximum(weight, 1e-6)
    return np.clip(acc, 0, 255).astype(np.uint8)


def crop_box(masks, width, height):
    """The box around everything that has to be filled in the run of frames, with room for the model to see the surroundings (None when nothing is masked)."""
    union = np.zeros((height, width), np.uint8)
    for m in masks:
        union |= (m > 127).astype(np.uint8)
    ys, xs = np.nonzero(union)
    if len(xs) == 0:
        return None
    x0, x1, y0, y1 = int(xs.min()), int(xs.max()) + 1, int(ys.min()), int(ys.max()) + 1
    pad = max(48, int(0.3 * max(x1 - x0, y1 - y0)))
    x0, y0, x1, y1 = x0 - pad, y0 - pad, x1 + pad, y1 + pad
    # at least 320 px a side (or the whole frame), and never off the picture
    for _ in range(2):
        if x1 - x0 < 320:
            c = (x0 + x1) // 2
            x0, x1 = c - 160, c + 160
        if y1 - y0 < 320:
            c = (y0 + y1) // 2
            y0, y1 = c - 160, c + 160
    x0, y0 = max(0, x0), max(0, y0)
    x1, y1 = min(width, x1), min(height, y1)
    return x0, y0, x1, y1


def job(remover, frames_dir, masks_dir, out_dir, sizes, lengths, steps, iterations, seed):
    files = sorted(glob.glob(os.path.join(frames_dir, "*.jpg")) + glob.glob(os.path.join(frames_dir, "*.png")))
    mask_files = sorted(glob.glob(os.path.join(masks_dir, "*.png")))
    if not files or len(files) != len(mask_files):
        return "mismatch"
    frames = [cv2.cvtColor(imread(f), cv2.COLOR_BGR2RGB) for f in files]
    masks = [imread(f, cv2.IMREAD_GRAYSCALE) for f in mask_files]
    height, width = frames[0].shape[:2]
    os.makedirs(out_dir, exist_ok=True)
    # Only the part of the picture around the hole goes through the model: faster, and the same number of pixels covers less picture, so it is sharper.
    box = crop_box(masks, width, height) or (0, 0, width, height)
    x0, y0, x1, y1 = box
    cw, ch = x1 - x0, y1 - y0
    crops = [f[y0:y1, x0:x1] for f in frames]
    cmasks = [m[y0:y1, x0:x1] for m in masks]
    result = None
    for side, length in zip(sizes, lengths):
        side = min(side, max(384, max(cw, ch)))
        try:
            result = run(remover, crops, cmasks, fit(cw, ch, side), length, min(8, (length - 1) // 2), steps, iterations, seed)
            break
        except torch.cuda.OutOfMemoryError:
            torch.cuda.empty_cache()
            print("out of memory at %dpx / %d frames, trying smaller" % (side, length), file=sys.stderr, flush=True)
    if result is None:
        return "oom"
    for i, f in enumerate(result):
        up = cv2.resize(f, (cw, ch), interpolation=cv2.INTER_CUBIC)
        canvas = frames[i].copy()
        canvas[y0:y1, x0:x1] = up
        imwrite(os.path.join(out_dir, "%05d.png" % i), cv2.cvtColor(canvas, cv2.COLOR_RGB2BGR))
    return "ok"


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--root", required=True, help="pack folder of the MiniMax-Remover weights (vae, transformer, scheduler)")
    p.add_argument("--serve", action="store_true")
    p.add_argument("--frames")
    p.add_argument("--masks")
    p.add_argument("--out")
    p.add_argument("--steps", type=int, default=6)
    p.add_argument("--iterations", type=int, default=2)
    p.add_argument("--seed", type=int, default=42)
    p.add_argument("--sizes", default="768,640,512", help="long side tried first, then smaller ones after an out-of-memory")
    p.add_argument("--lengths", default="33,17,9")
    a = p.parse_args()
    sizes = [int(s) for s in a.sizes.split(",")]
    lengths = [int(s) for s in a.lengths.split(",")]
    device = torch.device("cuda:0")
    try:
        remover = Remover(a.root, device)
    except torch.cuda.OutOfMemoryError:
        print("out of memory: weights do not fit", file=sys.stderr)
        if a.serve:
            print(json.dumps({"status": "oom"}), flush=True)
        return 3
    if a.serve:
        print(json.dumps({"status": "ready"}), flush=True)
        for line in sys.stdin:
            line = line.strip()
            if not line:
                continue
            request = json.loads(line)
            try:
                status = job(remover, request["frames"], request["masks"], request["out"], sizes, lengths, a.steps, a.iterations, a.seed)
            except Exception as error:  # a broken job must not end the server
                print("job failed: %r" % error, file=sys.stderr, flush=True)
                status = "error"
            print(json.dumps({"status": status, "peak_gib": round(torch.cuda.max_memory_allocated() / 2**30, 2)}), flush=True)
        return 0
    status = job(remover, a.frames, a.masks, a.out, sizes, lengths, a.steps, a.iterations, a.seed)
    if status == "oom":
        print("out of memory: no size fitted", file=sys.stderr)
        return 3
    return 0 if status == "ok" else 2


if __name__ == "__main__":
    sys.exit(main())
