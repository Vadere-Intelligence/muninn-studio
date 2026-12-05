# Borrar objetos del vídeo (non-commercial use only where ProPainter or MiniMax-Remover is used)

Removes a person or object from a video clip without flicker. API and data model: the "Borrar objetos del vídeo" section of `docs/APP_API.md`.

## Licence: read this first (ProPainter and MiniMax-Remover)

The learned fill is done by **ProPainter** and, when its optional part is installed, by **MiniMax-Remover** (see the licence notes below). ProPainter (S-Lab, Nanyang Technological University), under the **S-Lab License 1.0, which allows non-commercial use only**.
Muninn is GPL-3.0-or-later and the rest of its pipeline is permissive, so ProPainter is kept strictly apart:

* It is an **optional pack the user installs** with `tools/video-erase/setup.sh`. It is never in this repository, never in the installers (`scripts/dist.mjs` copies only `tools/stitch`), never downloaded automatically.
* Muninn runs it as a separate Python process (`inference_propainter.py`), the same way it runs ffmpeg or whisper.cpp.
* The interface says **«Uso no comercial»** next to the tool, in the dialog and in the explanation of the panel; `system.check` lists the pack as optional with the same warning.
* `THIRD_PARTY_NOTICES.md` lists it with the licence and these conditions. Anyone who needs commercial use must get a licence from the authors or not install the pack; the rest of Muninn keeps working without it.

## Install

`tools/video-erase/setup.sh` (Linux first; `MUNINN_TOOLS` picks the folder, default `~/projects/photostory-tools`; about 3 GB):

1. unpacks ProPainter at the pinned commit `326782529a63d997cab80ab21439b92ed422b3d3` into `<tools>/video-erase/src`;
2. creates `<tools>/video-erase/env` (uses `uv` when present, else `python3 -m venv`; Python 3.10 to 3.12) with PyTorch 2.5.1 / torchvision 0.20.1, the CUDA 12.4 wheels when `nvidia-smi` sees a GPU and the CPU wheels otherwise, plus the small dependencies;
3. downloads the three weights (`ProPainter.pth`, `raft-things.pth`, `recurrent_flow_completion.pth`) and checks their SHA256 (listed in the script).

Without a GPU it works but is very slow (the panel says so; expect 20 to 60 times longer). **Windows**: run the script from WSL2 or Git Bash, or repeat its steps by hand (venv with `Scripts\python.exe`, the same pip lines, unpack the tarball, download the weights) and set `MUNINN_VIDEOERASE_ROOT` to the folder. **macOS**: same steps with the default PyTorch wheels (MPS is used when present). SAM 2 (`tools/export-models/setup_models.sh`) is also needed to follow the object.

## MiniMax-Remover (optional, v3)

`tools/video-erase/setup_minimax.sh` (run it after `setup.sh`, about 3 GB more) adds a generative engine to the pack: source `zibojia/MiniMax-Remover` at the pinned commit `28e12b45...`, weights `zibojia/minimax-remover` at the pinned revision `889e4165...` (SHA256 of the VAE, the transformer and the scheduler checked), plus `diffusers` 0.33.1 in the pack's environment. `tools/video-erase/minimax_fill.py` (our code) runs it as a separate process at a reduced size (long side 768 px, 33-frame windows, 6 steps, fp16, about 6 GB of graphics memory) and, on out-of-memory, retries with 640 px / 17 frames and 512 px / 9 frames; when every size fails, or the install is broken, `FallbackRunner` hands the chunk to ProPainter (and keeps using it for the rest of the run). `MUNINN_VIDEOERASE_ENGINE=propainter` forces ProPainter.

**Licence.** The MiniMax-Remover weights are **CC BY-NC 4.0** (non-commercial) and its GitHub repository has **no licence file** (all rights reserved by default). That is why it is the same kind of optional, user-installed, never-bundled, never-committed pack as ProPainter, with the same «Uso no comercial» notice; nothing of it is in this repository or the installers. See `THIRD_PARTY_NOTICES.md` and `tools/export-models/MODELS.md`.

### Model comparison (spike, 8 GB RTX 4060 Laptop)

| Model | Code licence | Weights licence | VRAM / time | Verdict |
|---|---|---|---|---|
| **ProPainter** (2023) | S-Lab 1.0, non-commercial | same | about 4 GB at 832 px; 20 to 30 s per 48-frame chunk on top of 10 s of loading | Integrated since v1. Good at propagating real texture along motion; smooths what it invents; copies colours from the context (it made the dark red blobs on the street clip). |
| **MiniMax-Remover** (2025, 1B DiT on the Wan 2.1 VAE, 6 steps, no CFG) | no licence file in the repo | **CC BY-NC 4.0** | **6.07 GiB peak** at 768x432, 33-frame windows (measured); 75 s for 48 frames including 15 s of loading, i.e. about 1.5 s per frame | **Integrated (optional).** Plausible new texture (it rebuilt the doorway and the half-hidden woman on the street clip), but it also invents things (a faint extra person, wrong posters) and works at 768 px, so the paste back is soft. Only used where the clean plate cannot answer. |
| **DiffuEraser** (2025, Stable Diffusion 1.5 + motion modules, ProPainter as prior) | Apache-2.0 *but* the README says to comply with ProPainter's licence | SD 1.5 (CreativeML Open RAIL-M) + PCM + its own, mixed | documented by the authors on an L20: **12 GB at 640x360, 20 GB at 960x540, 33 GB at 720p** for 250 frames, 92 s at 640x360; not run here because the published figure already exceeds the card and it needs ProPainter on top | Rejected: does not fit 8 GB at any useful size, needs both ProPainter and a 4 GB+ SD 1.5 subset, slower than MiniMax. Not installed. |
| **Netflix VOID** (April 2026, CogVideoX-Fun 5B inpainting) | Apache-2.0 (repo) | not stated separately; base model CogVideoX-Fun | README: **40 GB+** (A100) for the notebook; offload / qfloat8 modes exist but are undocumented in numbers | Rejected: 5B parameters, 384x672 defaults, 40 GB+ documented. Not installed. |
| H3Remover, YOSE, Object-WIPER, EraserDiT (2025-2026 papers) | none found / research | MiniMax H3 Community Licence for H3Remover | no figures | Not evaluated: no usable weights or a licence that does not allow an optional pack; searched on 05/12/2026. |

Decision: MiniMax-Remover is the optional generative engine (weights non-commercial, like ProPainter; documented here and in the notices), ProPainter stays as the fallback and the engine for machines without it.

## How it works (v3)

Steps 1 to 4 and 7 to 10 are unchanged from v2 (marking with SAM 2, tracking with the video predictor, the identity check, the grown and stretched masks, the paste back with lighting correction and grain, preview = export, the licence label, the large-object warning). What changed is the background and the fill:

1. **Clean plate built once per range (`CleanPlate`, `GlobalMotion`).** The camera motion is a translation per frame, now **measured again directly against frame 0** after the pair-by-pair chain (chaining drifts by pixels over a long range). The plate stays on while the camera travels less than **10 %** of the width (v2: 3 %). The background of every pixel under the hole in any frame (plus a ring) is built **once, in the coordinates of frame 0**, not per frame: the same background in every frame (no flicker) and a cost that does not grow with the number of frames (v2: the plate dominated the run; now about 1 s per second of video).
2. **Other moving things are left out.** Each reference pixel gathers its colour from up to 96 frames spread over the whole range (never from under the removed object). The first estimate is the **dominant colour** (biggest group of samples within a tolerance, seeds spread over the brightness order, so a minority never wins: a passer-by seen in a few frames, dark clothes). Every sample that differs from it by more than 30 levels is another moving thing: **its pixels, grown by 3 px, are removed from all the samples**, and the dominant colour is taken again from what is left. (v2 took the median of the nearest 9 frames, which is where the dark blob came from: a slow walker beside the removed man sits in most of the neighbouring frames.)
3. **Trust rules.** A pixel is rebuilt only when at least 3 frames agree, at least 8 frames show it at all, and the agreeing colour is at least **50 %** of the frames that show it; otherwise it is status 0 and goes to the learned fill. A colour that only 20 to 40 % of the frames show (somebody who stood there) is never taken for the background. Isolated pixels brighter or darker than the median of their rebuilt neighbours by more than 28 levels, and not seen the same in nearly every frame, are given up as specks (real texture, seen the same everywhere, is never touched).
4. **Sources per patch, not per pixel.** Frames are chosen **per 16 px patch**: a frame is a source of a patch when it agrees with the estimate over at least 60 % of the patch; the choice is blended smoothly between neighbouring patch centres. A pixel never switches source on its own, which is what removed the black specks. (`PlateMath.PatchSources`, unit-tested.)
5. **Other people who overlap the hole are kept.** Hole pixels that are far (default 0.6 x the grow, in full-size pixels) from the removed object's own cut-out, still differ from the background in the real frame, are not a shadow (same colour, darker) and form a coherent area are given back as they are (status 3) and are not filled. Next to them, the part of a walker that was hidden behind the removed object has no background to recover and goes to the learned fill.
6. **Learned fill.** What is still open (never revealed, unreliable, or next to moving background within 20 px) is filled by MiniMax-Remover when installed, else ProPainter, in chunks of 48 frames on frames in which the plate is already in place; out-of-memory falls back to a smaller size, then to ProPainter.

## Measured v3 (RTX 4060 Laptop 8 GB, 1080p sources, MiniMax engine; the machine was sometimes shared with other jobs)

| Clip | Range | Total run | Per second of video | Camera travel / plate |
|---|---|---|---|---|
| `static_crossing` (street, hard) | 2.6 s / 65 frames | 171 s | 66 s | 22 px / on |
| `pan_walker` (snow, hand-held, hard) | 2.8 s / 83 frames | 217 s | 78 s | 557 px / off (generative fill does the whole hole) |
| `fair/a_static_landmark` | 6 s / 180 frames | 512 s | 86 s | 80 px / on |
| `fair/b_beach_walker` | 4 s / 100 frames | 169 s | 43 s | 0 px / on |
| `fair/c_pan_distant` | 4 s / 100 frames | 347 s | 87 s | 80 px / on |
| `fair/d_wall_crossing` | 7 s / 210 frames | 635 s | 91 s | 16 px / on |
| `fair/e_street_crossing` | 8 s / 240 frames | 702 s | 88 s | 6 px / on |
| `fair/f_plaza_small_walker` | 4 s / 100 frames | 218 s | 55 s | 0 px / on |

The plate itself costs a few seconds per clip (it is built once). Most of the time is MiniMax-Remover: every chunk of 48 frames that has anything open starts a process that loads 2.7 GB of weights (about 15 s) and then takes about 40 s; loading once per run and skipping the chunks whose open area is tiny would cut the totals by a third (not done). ProPainter alone was cheaper per chunk (about 25 s) and is what runs when MiniMax is not installed.

## Honest verdict (v3)

Checked on frames at 100 % (crops in `~/projects/muninn-review/demo/erase-video-v3/`, side-by-side demo `~/projects/muninn-review/demo/muninn-borrar-video-v3.mp4`). Test clips for the fair set are Pexels-licensed, kept locally only (`~/projects/muninn-review/video-erase-test/fair/CREDITS.md`).

Fixed against v2:

* **Dark blob and black specks on the street clip (frame 15).** The big dark blob where the removed man was is gone: the doorway and the wall behind him are rebuilt from the other frames. Cause confirmed: v2 took the median of the 9 nearest frames and a slow walker beside him was in most of them. Frame 45 now shows the bike and the stop sign sharp behind where he stood (v2: smeared grey).
* **The woman walking behind him (frame 30).** She is kept whole where she is visible (v2: torn and half erased, with specks); only the part of her that was hidden behind him is invented.
* **Snow clip.** The white blob and the dark halo left of the remaining man are gone (v2: a dark double outline); a faint pale edge remains. The identity check still flags frames 58 to 82 (he leaves the picture) and leaves them untouched, as in v2.
* **Flicker and cost.** The background is the same in every frame and the plate no longer grows with the number of frames.

Fair set (judged at normal viewing size, then at 100 %):

* **b beach, f plaza (small walker): clean.** Nothing betrays the removal; at 100 % only a few pixels at the edge of the pillar base on `f`.
* **c park pan with two men: good, with small defects.** Both men gone, the ground and the tree trunk are right; a small blotch in the hedge (about 60 px) in a few frames and a few dark specks on the ground.
* **d poster wall: partial.** Most frames show an intact wall and posters (frames 20, 140 and 180 are convincing at normal size), but while she crosses the pink and yellow posters (frames 50 to 100) there are visible rectangular patches, a soft face on a poster and black flecks where the plate had no answer and the generative fill invented the rest. Her light-blue top is close to the colour of the wall, so it could not be told apart from it in the samples.
* **e street corner with chairs: not good enough.** The sidewalk and the buildings are rebuilt, but the café chairs she walks past are a soft mush with straight edges in the frames where she covers them for seconds (she is large, slow and in front of busy detail).
* **a park, hand-held with zoom: not good enough.** The man is gone and the lawn is clean, but a dark smudge (his shadow) and a few white and dark patches remain in the trees and at his feet; the camera drifts and zooms (80 px of travel) so the translation model misaligns the samples.

Hard set: no big dark or white blobs any more, but dark-red patches of about 100 x 150 px remain on the street clip in frame 15 (pieces of an overlapped person's clothes that were kept, next to invented ones), and the residual softness of overlapped people stays.

Still failing, in order of importance:

* **Slow or big objects that cover each spot for most of the clip** (`e`, parts of `d`): no frame shows the background there, the learned fill invents it at 768 px and it looks soft and patchy.
* **People who overlap the removed one**: kept as they are where they are visible, invented where they were hidden; the seam between the two shows as a soft, sometimes torn edge.
* **Hand-held clips with zoom or rotation** (`a`): the camera model is a translation per frame. Up to 10 % of the width of travel is trusted; beyond that the plate is switched off.
* **Clothes the colour of the background** (`d`): the walker is not left out of the samples.
* **Speed**: 43 to 91 s of processing per second of video with MiniMax (see above).
* The identity check can still give a false alarm when the marked person is completely hidden by somebody else.

### The e2e failure (`video-erase-overlay` never appeared): cause and fix

The picture area of the dialog was a fixed height (`min(34vh, 380px)`, 245 px at 1280 x 720) with `overflow-hidden`, but the picture itself got the full width of the dialog (930 px) and, with its aspect ratio, a height of 518 px: only the top half was visible, the rest was cropped, and the click the spec makes at 85 % of the picture's box landed outside the visible picture, outside it (the dialog was gone afterwards). A person with a small window could not mark anything in the lower half either. The picture is now as tall as its area and as wide as its shape needs (`STAGE_HEIGHT` in `VideoEraseEditor.tsx`), so what the box says is what can be clicked; the spec passes the click and shows the overlay.
