# Borrar objetos del vídeo (non-commercial use only where ProPainter is used)

Removes a person or object from a video clip without flicker. API and data model: the "Borrar objetos del vídeo" section of `docs/APP_API.md`.

## Licence: read this first (ProPainter only)

The fill is done by **ProPainter** (S-Lab, Nanyang Technological University), under the **S-Lab License 1.0, which allows non-commercial use only**.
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

## How it works (v2)

1. **Marking.** On any frame the user clicks (Alt or right click removes from the selection) or drags a box; SAM 2 cuts the object out (`videoErase.select`). «Marcar este fotograma» stores it as a key. The brush of the photo editor is not offered for video.
2. **Following, with memory.** When the pack's SAM 2 part is installed (`tools/video-erase/sam2_track.py`, official `sam2` package, Apache-2.0, `sam2.1_hiera_tiny.pt`), the object is followed by the **SAM 2 video predictor** (memory attention), with every key as a conditioning mask, forward and backward. If the graphics card is out of memory it is retried on the processor. Without that part, `MaskTracker` (SAM 2 ONNX on single frames with propagated prompts) is the fallback.
3. **Identity check (`IdentityGuard`), independent of the tracker.** Starting at each key and walking outwards, every frame's cut-out is compared with the previous accepted one and with the key: colour histograms of the upper and lower half, area ratio and position continuity. When it looks like somebody else, following stops there: the frames not reached get an **empty mask and are flagged** (`flaggedFrames` in `videoErase.propagate`, `flagged` on the samples). The panel marks those samples in red («Aquí puede haber cambiado de persona: revísalo») and the apply button asks for a second click («Borrar igualmente») while flagged frames remain. A new key after the crossing takes the identity back. The flags are cached with the masks.
4. **Masks (`MaskShaper`).** Each frame's mask is joined with its neighbours' (2 frames each way), grown (default 18 px of the working picture) and stretched along the object's own motion vector (trail up to 0.9 x speed, capped), so motion blur falls inside the hole.
5. **Clean plate (`CleanPlate`, `GlobalMotion`) at full source resolution.** Every frame of the range is decoded at full size to a raw file; the camera motion is estimated (translation per frame, coarse to fine with sub-pixel refinement, object pixels ignored); each masked pixel takes the background from the nearest frames where that pixel is not masked (9 samples from different frames, those agreeing with the median are averaged: a passer-by seen in a frame or two is rejected and noise drops). Pixels no frame ever shows (status 0) and pixels next to **moving** background (status 2, found by predicting the ring around the hole from the same frames and comparing it with the real picture) go to the fill that follows motion. The plate is only trusted when the camera travels less than 3 % of the frame width over the range; on a pan, people who walk along with the camera are in most frames at the same place and would be taken for background, so the whole hole goes to ProPainter. Without ProPainter the plate is used everywhere (status 0 is smoothed by onion-peel diffusion).
6. **Motion-following fill.** ProPainter (flow propagation plus transformer, fp16, 832 px) runs in overlapping chunks of 48 frames (8 overlap, cross-faded) on frames in which the plate is already in place, with a mask of only what is left; on out-of-memory it retries with shorter sub-videos and then a smaller picture. It is skipped when nothing is left to fill.
7. **Paste back (`VideoFinish`).** The rebuilt background is blended through a feathered edge into the full-size frame, after taking out the mean lighting difference measured on the ring around the hole (clamped to 14 levels) and **adding film grain** at the level measured around the hole (robust noise estimate; only the deficit of the fill is added). Outside the mask not one pixel changes. Encoding is as before (source codec family, frame rate, colour tags and sound).
8. **Preview = export.** One cached file per (file, range, masks, `VideoEraseSettings.Version` = `ve4`), read by the preview proxy and the export.
9. **Licence label.** The interface says «Uso no comercial» only when the pack with ProPainter is installed (where it can be used). Without it the feature still works with the clean plate (best on static cameras); `videoErase.run` returns `usedProPainter`.
10. The warning «No hay fondo que recuperar; puede no quedar natural.» appears when the object covers more than 30 % of the frame on at least half of the frames.

## Measured v2 (RTX 4060 Laptop 8 GB shared with other jobs, 1080p sources)

| Clip | Range | Total run | Per second of video | Notes |
|---|---|---|---|---|
| `static_crossing` (static camera) | 2.6 s / 65 frames | 131 s (2 chunks, final settings) | 50 s | tracking 12 s (SAM 2 video, cached), plate about 0.2 s per frame, the rest is ProPainter on what is left |
| `static_crossing`, 1.2 s range | 30 frames | 40 s | 33 s | |
| `pan_walker` (hand-held pan, 557 px of travel) | 2.8 s / 83 frames | 146 s (222 s when the machine was busy with tests) | 52 s | plate off (pan), ProPainter does the hole |

Tracking with the SAM 2 video predictor: about 11 s for 65 to 83 frames (tiny checkpoint, GPU), versus about 25 s per run for the v1 frame-by-frame tracker.

## Honest verdict (v2)

Fixed against v1 (checked on frames at 100 %):

* **Identity.** On both demo clips the same person is followed from start to end; v1 jumped to a neighbour. The identity check is independent of the tracker and gives up (empty masks, flagged) instead of following somebody else.
* **Ghosts.** On the static street the removed man no longer leaves a grey outline or smeared limbs, and the street behind him is as sharp as the rest (it is the real background taken from other frames at full resolution, with grain).
* **Snow clip.** The truck stays intact in all the frames checked and the right person is removed.

Still failing:

* **Other people overlapping the removed one.** On the static street, the people walking right behind the man are partly covered by the grown mask and the part of them that is hidden has no background to recover: the result is a smeared or torn limb for a few frames. The plate cannot rebuild a mover; ProPainter smooths it away.
* **Hand-held pans.** The plate is switched off, so quality is ProPainter's (soft at 832 px, no true full-resolution detail), better than v1 only through tracking, masks and grain. A faint dark fringe can remain where the removed person was partly hidden behind another one (only the visible part of an object is masked).
* The identity check can give a false alarm when the marked person is completely hidden by somebody else (the frames are flagged though there is nothing left to erase).
* Camera motion is a translation per frame: strong parallax or rotation misaligns the samples (the plate then relies on the nearest frames and the ring test).
* Small dark specks can survive where a mover's pixels are in most of the samples.
* ProPainter still needs a few GB of free graphics memory; when other programs take the card it falls back to smaller pictures and takes longer.

Demo: `~/projects/muninn-review/demo/muninn-borrar-video-v2.mp4` (original, v1, v2) and the 100 % crops in `~/projects/muninn-review/demo/erase-video-v2/`. Test clips: `~/projects/muninn-review/video-erase-test/` (Wikimedia Commons, CC0: "Video Codec Test pedestrian area 1080p25" and "People walking during a snowstorm in Quebec City", the first 25 MB of the latter).

The e2e spec `32-video-erase` fails at the click on the first frame (`video-erase-overlay` never appears) **with and without these changes** in this environment (checked on the base branch); the other e2e specs it depends on pass.
