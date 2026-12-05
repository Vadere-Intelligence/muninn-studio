# Borrar objetos del vídeo (optional pack, non-commercial use)

Removes a person or object from a video clip without flicker. API and data model: the "Borrar objetos del vídeo" section of `docs/APP_API.md`.

## Licence: read this first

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

## How it works

1. **Marking.** On any frame the user clicks (Alt or right click removes from the selection) or drags a box; SAM 2 cuts the object out (`videoErase.select`). «Marcar este fotograma» stores it as a key. The brush of the photo editor is not offered for video.
2. **Following.** `MaskTracker` cuts the object out of every frame with SAM 2 (previous box moved by the object's speed, plus a point in the thickest part of the previous mask); jumps in size or place are not trusted. Keys are exact; between two keys each is followed to the middle, so correcting any frame fixes its surroundings. The panel shows 6 frames with the mask drawn on them; clicking one goes to that moment to correct it. This is SAM 2 on single frames with prompts propagated from the previous mask, not SAM 2's memory-attention video propagation (the ONNX export is image-only).
3. **Filling.** Frames are extracted at 832 px wide, masks of neighbouring frames are joined and grown, and ProPainter (flow-guided propagation plus transformer, fp16) fills overlapping chunks of 48 frames (8 overlap, cross-faded). On an out-of-memory error it retries with shorter sub-videos and then a smaller picture.
4. **Paste back.** Only the masked region of the result is scaled up and blended (feathered) into the original-resolution frames; the rest of each frame is untouched. The frames are encoded with the source's codec family (x264/x265), frame rate and colour tags and the original sound. The Poisson blend of the photo branch is not used.
5. **Preview = export.** The cleaned file is cached by (file, range, masks) and both the preview proxy and the export read it (`VideoPrep.Erased`).
6. The warning «No hay fondo que recuperar; puede no quedar natural.» appears when the object covers more than 30 % of the frame on at least half of the frames.

## Measured (RTX 4060 Laptop 8 GB, other GPU users present, 1080p sources)

| Clip | Range | Tracking | Fill + paste + encode | Total per second of video |
|---|---|---|---|---|
| `static_crossing` (static camera, busy street, man crossing) | 2.6 s / 65 frames | 25 s (CPU) | 96 s total for the run | 37 s |
| `pan_walker` (hand-held, slow pan, three people walking) | 2.8 s / 83 frames | 24 s | 90 s total | 33 s |

Tracking runs the SAM 2 encoder per frame (about 0.35 s/frame here) and is cached. The fill is the slow part (about 30 s per second of video, mostly ProPainter at 832 px with 2 chunks).

## Honest verdict

* Static camera, moderate-size person on a street: the person disappears and the background is rebuilt; there is no flicker between frames (the flow propagation keeps the fill consistent), but motion-blurred limbs leave faint grey ghosts and people who walk behind the removed one are smeared for a few frames.
* Large close-up objects (a man filling 40 % of the frame in a crowd) leave a visible smear: there is nothing to recover.
* Hand-held pan with several people overlapping: the follower can jump to a neighbour when the marked person is crossed by another; more keys fix it. In the demo the second key landed on the wrong person, so the result is partly wrong there (ghost on a neighbour). Treat it as a tool that needs a look at the 6 sample frames before applying.
* The filled region is 832 px worth of detail scaled up, so on 1080p or 4K it is softer than the surroundings (no grain is added).
* Demo: `~/projects/muninn-review/demo/muninn-borrar-video.mp4` (left original, right result, static clip then pan clip). Test clips: `~/projects/muninn-review/video-erase-test/` (Wikimedia Commons, CC0: "Video Codec Test pedestrian area 1080p25" and "People walking during a snowstorm in Quebec City", the first 25 MB of the latter).
