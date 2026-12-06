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

Order: `setup.sh` (ProPainter and SAM 2, the base), then optionally `setup_minimax.sh` (the MiniMax-Remover weights; it runs `setup_scene.sh`) or `setup_scene.sh` alone (people and camera analysis, permissive licences only).

`tools/video-erase/setup.sh` (Linux first; `MUNINN_TOOLS` picks the folder, default the `tools` folder of the app data, see `docs/DEVELOPMENT.md`; about 3 GB):

1. unpacks ProPainter at the pinned commit `326782529a63d997cab80ab21439b92ed422b3d3` into `<tools>/video-erase/src`;
2. creates `<tools>/video-erase/env` (uses `uv` when present, else `python3 -m venv`; Python 3.10 to 3.12) with PyTorch 2.5.1 / torchvision 0.20.1, the CUDA 12.4 wheels when `nvidia-smi` sees a GPU and the CPU wheels otherwise, plus the small dependencies;
3. downloads the three weights (`ProPainter.pth`, `raft-things.pth`, `recurrent_flow_completion.pth`) and checks their SHA256 (listed in the script).

Without a GPU it works but is very slow (the panel says so; expect 20 to 60 times longer). **Windows**: run the script from WSL2 or Git Bash, or repeat its steps by hand (venv with `Scripts\python.exe`, the same pip lines, unpack the tarball, download the weights) and set `MUNINN_VIDEOERASE_ROOT` to the folder. **macOS**: same steps with the default PyTorch wheels (MPS is used when present). SAM 2 (`tools/export-models/setup_models.sh`) is also needed to follow the object.

## MiniMax-Remover (optional)

`tools/video-erase/setup_minimax.sh` (run it after `setup.sh`, about 3 GB more) installs the **weights** `zibojia/minimax-remover` at the pinned revision `889e4165...` (SHA256 of the VAE, the transformer and the scheduler checked) plus `diffusers` 0.33.1 in the pack's environment, and then runs `setup_scene.sh` (see below). `tools/video-erase/minimax_fill.py` is **our own inference code**: a Wan-style DiT (self-attention with rotary embeddings, feed-forward, adaLN from the timestep, no cross-attention) written on diffusers' Apache-2.0 building blocks, that loads the published checkpoint by its tensor names, and the sampling the weights need (noisy latent + latent of the masked video + latent of the mask, six UniPC steps, no guidance). It was checked against the authors' module on the same weights and input: identical output (max difference 0.0). In v4 it runs as a **server process** (`--serve`): the 2.7 GB of weights are loaded **once per run** (v3 reloaded them for every 48-frame chunk, about 15 s each) and every chunk is a job; the process ends when the run's fill stage ends so the graphics memory goes back. Each job only sends the **box around the hole** (union of the chunk's masks plus room to see the surroundings, at least 320 px) through the model, at up to 768 px: less work, and the same pixels cover less picture, so the fill is sharper. On out-of-memory it retries with 640 px / 17 frames and 512 px / 9 frames; when every size fails, or the install is broken, `FallbackRunner` hands the chunk to ProPainter. `MUNINN_VIDEOERASE_ENGINE=propainter` forces ProPainter.

**Licence (checked 05/12/2026).** The weights are **CC BY-NC 4.0** (Hugging Face model card: `license: cc-by-nc-4.0`). The GitHub repository `zibojia/MiniMax-Remover` has **no licence file** (GitHub's API reports `license: null`, the tree has only README, demo, pipeline and transformer code), i.e. all rights reserved: **none of its code is used, copied, or downloaded any more** (v3 downloaded and imported it). Using the weights needs a non-commercial setting only, so it stays the same kind of optional, user-installed, never-bundled, never-committed pack as ProPainter, with the same «Uso no comercial» notice. See `THIRD_PARTY_NOTICES.md` and `tools/export-models/MODELS.md`.

## Scene analysis (v4, permissive licences only)

`tools/video-erase/setup_scene.sh` (about 170 MB, run by `setup_minimax.sh`, or by hand) adds `scene_prep.py` to the pack: **RT-DETR** `PekingU/rtdetr_r50vd` (Apache-2.0, boxes of every person), the **SAM 2 image predictor** (Apache-2.0, the checkpoint `setup.sh` already installs) to cut each person out, and **OpenCV** SIFT + RANSAC (Apache-2.0) for a homography per frame. Without it (or when it fails) the run is the v3 method (translation model, colour-based exclusion). Candidates rejected: Ultralytics YOLO (AGPL-3.0); YOLOX (Apache-2.0) was not tried because it needs an ONNX runtime the pack does not have, while RT-DETR runs on the transformers package already installed for MiniMax; SAM 2 automatic masks (not person specific, slower).

## Model comparison (spike, 8 GB RTX 4060 Laptop)

| Model | Code licence | Weights licence | VRAM / time | Verdict |
|---|---|---|---|---|
| **ProPainter** (2023) | S-Lab 1.0, non-commercial | same | about 4 GB at 832 px; 20 to 30 s per 48-frame chunk on top of 10 s of loading | Integrated since v1. Good at propagating real texture along motion; smooths what it invents; copies colours from the context (it made the dark red blobs on the street clip). |
| **MiniMax-Remover** (2025, 1B DiT on the Wan 2.1 VAE, 6 steps, no CFG) | no licence file in the repo | **CC BY-NC 4.0** | **6.07 GiB peak** at 768x432, 33-frame windows (measured); 75 s for 48 frames including 15 s of loading, i.e. about 1.5 s per frame | **Integrated (optional).** Plausible new texture (it rebuilt the doorway and the half-hidden woman on the street clip), but it also invents things (a faint extra person, wrong posters) and works at 768 px, so the paste back is soft. Only used where the clean plate cannot answer. |
| **DiffuEraser** (2025, Stable Diffusion 1.5 + motion modules, ProPainter as prior) | Apache-2.0 *but* the README says to comply with ProPainter's licence | SD 1.5 (CreativeML Open RAIL-M) + PCM + its own, mixed | documented by the authors on an L20: **12 GB at 640x360, 20 GB at 960x540, 33 GB at 720p** for 250 frames, 92 s at 640x360; not run here because the published figure already exceeds the card and it needs ProPainter on top | Rejected: does not fit 8 GB at any useful size, needs both ProPainter and a 4 GB+ SD 1.5 subset, slower than MiniMax. Not installed. |
| **Netflix VOID** (April 2026, CogVideoX-Fun 5B inpainting) | Apache-2.0 (repo) | not stated separately; base model CogVideoX-Fun | README: **40 GB+** (A100) for the notebook; offload / qfloat8 modes exist but are undocumented in numbers | Rejected: 5B parameters, 384x672 defaults, 40 GB+ documented. Not installed. |
| H3Remover, YOSE, Object-WIPER, EraserDiT (2025-2026 papers) | none found / research | MiniMax H3 Community Licence for H3Remover | no figures | Not evaluated: no usable weights or a licence that does not allow an optional pack; searched on 05/12/2026. |

Decision: MiniMax-Remover is the optional generative engine (weights non-commercial, like ProPainter; documented here and in the notices), ProPainter stays as the fallback and the engine for machines without it.

## How it works (v4)

Steps 1 to 4 and 7 to 10 are unchanged from v2 (marking with SAM 2, tracking with the video predictor, the identity check, the grown and stretched masks, the paste back with lighting correction and grain, preview = export, the licence label, the large-object warning). v4 changes what the background is built from, how the camera is followed, and adds a check of the result:

1. **Every person is cut out (A, `scene_prep.py`).** RT-DETR finds all the people of every frame (boxes bridged over one or two missed frames), SAM 2 cuts each one out, and **their pixels, grown by 6 px, are never a sample of the background**, still or moving: v3 only noticed a mover when its colour differed from the dominant one, which failed for slow movers whose colour became dominant (the dark red patches). People who sit in the same place of the scene in more than 70 % of the frames (posters, statues, screens that show a face) are given back to the background, otherwise a poster behind the walker could never be rebuilt. The colour-based exclusion of v3 stays as a second layer for what is not a person (a dog, a shadow, a bicycle).
2. **Other people who overlap the hole are kept by their cut-out, not by colour (A).** Hole pixels that belong to a detected person who is **not mostly inside the grown hole** (50 %) are given back as they are (status 3). Somebody who walks with the removed person (clip `c`) is inside the hole and goes with them.
3. **The whole source is used (B).** Besides the range, up to 96 frames of the rest of the clip (before and after, spread evenly, at least two apart) are analysed and extracted at full size and join the plate's sources. Of the up to 96 frames the plate samples, half are spread evenly and the rest are picked greedily for the spots of the hole the fewest chosen frames reveal (`CleanPlate.ChooseSources`), so a chair that only a few frames show is not lost by an even spread. With people left out of the counts the trust rules were relaxed: at least 4 frames (v3: 8) must show a pixel and 50 % of the frames that show it (now only background frames) must agree.
4. **Homography camera model (C).** SIFT + RANSAC (MAGSAC) on the parts of the picture that are neither a person nor the removed object, chained from the middle frame of the range outwards and checked against a direct match to it (the direct one wins when it agrees to within 10 px): handles zoom, rotation and perspective, not parallax. A locked-off camera snaps to the identity (no sub-pixel jitter blur). The plate trusts the camera up to 45 % of the width of travel (v3: 10 % with translation). **Per-region fallback** for parallax is the plate's own per-patch frame choice: a frame whose alignment is wrong in a region disagrees there and is not a source of that patch, and what no frame answers goes to the generative fill. Frames whose alignment failed are not sources at all. Without the scene analysis the v3 translation model is used.
5. **Learned fill (E).** Chunks of 48 frames, now through one MiniMax-Remover process that keeps its weights, on the box around the open part; out-of-memory falls back to a smaller size, then to ProPainter. Chunks whose open area is under 0.03 % of the frame are not sent (v3: 0.005 %).
6. **Quality gate (D, `FillGate.cs`, `FillGateRunner.cs`).** After the fill is made, every 16 px cell the engine invented is scored: **colour** (share of its pixels whose colour does not occur in the real picture around the hole, people left out, and, at the same time, distance of its mean colour from the nearest real cell within 96 px: both must say so), and **flicker** (jump of its mean colour against the same spot, found through the camera model, in the previous and next frames). Frames with bad cells go to the **second engine** (ProPainter, only the chunks that need it); per cell the first fill stays unless another is clearly better (margin 0.35); the **soft fill** (the real surroundings averaged on a coarse grid, relaxed and scaled up, people left out) is the last resort for cells still bad, switched smoothly between cells. Frames still bad after that are listed in `VideoEraseOutcome.QualityFlagged` and the run warning says from which second to look (`videoErase.run` result: `warning`, `qualityFlaggedFrames`; saved next to the result as `<key>.mp4.quality`). `MUNINN_NO_GATE=1` switches the gate off.
7. **Seam colour match (F, `VideoFinish.MatchSeam`).** Before the fill is blended, the colour step between the fill just inside the edge of the hole and the real picture just outside it (measured on two thin bands, smoothed over 14 px, at most 24 levels) is taken out of the fill with a decay of 22 px into it. This is the pale ring a generative fill leaves around itself; the lighting correction and the grain match of v2 stay.

## v5 changes (round after the v4 review)

1. **Never leave a frame untouched (`IdentityGuard.Bridge`).** The identity check still flags the frames where the followed object stops looking like itself, and the interface still says so, but those frames are no longer left as they were. On the snow clip the flags were false alarms: the man hides behind another person, so what shows of him no longer matches his colour histograms, yet the SAM 2 tracker follows him correctly through the occlusion. Now a flagged frame uses the tracker's own cut-out when it is believable (between a fifth and five times the area of the last believed mask, centre moved less than 0.4 of its size plus 2.5 px per frame lost) and otherwise carries the last accepted mask over, grown by 6 px plus 3 px per frame (at most 80 px). Short runs (up to 12 frames) of empty masks between accepted frames are bridged the same way. The person stays gone in every clip, whatever the check says. A hole that was not erased because of a flag is no longer possible; the interface text now says that flagged frames are erased on the last known position and may look worse.
2. **Dark residue next to people.** The seam colour match no longer takes the colour of people next to the hole as part of the real picture (it tinted the fill dark); on the pixels the engine invented it reaches 60 px into the fill (v4: 22). A fill cell within two cells of a person that is much darker (55 levels) than the median of the real cells around the hole counts as bad.
3. **Specks (`FillQuality.MarkSpecks`).** Small isolated high-contrast blobs (12 to 3500 px, at most 140 px across, calm ring) in what the engine invented or the plate rebuilt (a blob of more than 600 px, or one at least 28 px across both ways, is a real thing and stays) are painted over from their surroundings, layer by layer; the cell as a whole is not sent to the soft fill, because leaves, grass and gravel are full of small blobs (that was the brown smear on the ground of clip `c`). Isolated scraps of a person kept inside the hole (not joined to the part of that person who is outside) are no longer kept.
4. **Alignment per tile.** Every source frame is aligned again against the reference frame on tiles of 96 px (shifts of up to 3 px, searched in 1, 0.5 and 0.25 px steps, kept only if they clearly beat no shift): the homography is one model for the whole picture and parallax (a trunk and the ground behind it) made textured spots disagree. `PlateRegion.Share` (agreement per pixel) is kept with the plate.
5. Cache version `ve7`.

### Verdict v5 (same clips and marks as v4, frames at 100 %, `~/projects/muninn-review/demo/erase-video-v5/` and `muninn-borrar-video-v5.mp4`)

* **Snow, frames 58 to 82 (the man behind the other one): he no longer comes back.** The marks were a single click on him at 3.0 s (the second click of the v4 test, at 4.3 s, lands on a different man and made the tracker ambiguous: with it the second man is erased from that frame on, as marked). The tracker follows him through the occlusion; the identity check only doubted it. In every frame of the range he is erased, also at frame 70. **What is left is a soft grey haze** where he stood and over the head of the man in front of him (the generative fill has no background to copy there: the plate is off on a 1000 px pan, and with it on the parallax made worse patches), plus ragged edges on that man's shoulder. It is not acceptable as a finished picture; it is better than a man who pops back, and the interface says so.
* **Snow frame 40 (the soft ghost beside the middle man): much smaller.** The seam colour match no longer pulls the fill towards the dark coat next to it.
* **Clip c, frame 100: one of the two flecks on the hedge is gone, one (about 25 px) stays; the ground patch has leaf texture again** (it was smoothed by the soft fill, which specks no longer trigger) but is still lighter than its surroundings. The trunk at frame 140 still has torn pale patches. Ground and trunk are parallax and generative problems that the tile alignment only reduces.
* **b, d, e, f, the hard street and a: no visible change against v4** (a has a faint pale patch at the lower right corner of the picture in the crop).
* **Known bad choices of the quality gate that were tried and dropped:** colour or speck score replacing whole cells in textured areas (it smoothed the ground of c), a global "far from every real cell" test (false positives next to trees), following the hidden man by person cut-outs and appearance histograms (it picked the wrong man and erased the head of the one in front), and a plate on the 1000 px pan (parallax patches).

## v6 changes (regressions of v5 fixed)

Bisect on `c` and `a` with `MUNINN_OFF` switches (`tile`, `speck`, `residue`, `seam`, `spread`, `keep`; for comparisons only), against a build of the v4 commit:

* **The beige block on the hedge of `c` (frame 100) and the smeared streaks in the wall at the lower right of `a` (frame 150) came from painting specks over** (`RemoveSpecks`, onion peel from the neighbours): with it off both clips equal v4. Tile alignment (`notile`) and the seam and spread changes (`noseam`) did not remove either. **Speck painting is now off in the pipeline** (`FillQuality.Stats(..., findSpecks: false)`; the code and its tests stay for later). The one fleck of the hedge that v5 removed is back, as in v4.
* **Street, frame 30 (torn patches around the right bicycle): not new.** The v4 build gives the same patches; left as in v4.
* **Snow, frames 58 to 82.** The grey haze over the head of the man in front came from the hole covering him (the tracker's cut-out of the hidden man includes part of the man in front) and the fill painting over it. Now the people next to the object on the last accepted frame are followed through the run by their detected cut-outs (the cut-out that overlaps the previous place of each most) and taken out of the hole and of the cut-out: the man in front keeps his head and shoulder. The carried-over fallback mask grows 4 px plus 1.5 px per frame, at most 24 px (v5: 6 + 3 per frame, 80 px). A ProPainter run on the same clip gave the same haze (it comes from the gate's soft fill over the wrongly covered pixels, not from the engine) and a dark smoke at frame 40, so MiniMax stays.
* Cache version `ve8`.

## Measured v4 (RTX 4060 Laptop 8 GB, 1080p sources, MiniMax engine with weights loaded once; the machine was shared with other jobs at times)

| Clip | Range | Total run | Per second of video | Camera travel / plate | Extra frames |
|---|---|---|---|---|---|
| `static_crossing` (street, hard) | 2.6 s | 248 s | 95 s | 155 px / on | 42 |
| `pan_walker` (snow, hand-held, hard) | 2.8 s | 212 s | 76 s | 984 px / off (the generative fill does the whole hole) | 37 |
| `fair/a_static_landmark` | 6 s | 301 s | 51 s | 109 px / on | 30 |
| `fair/b_beach_walker` | 6 s | 200 s | 34 s | 23 px / on | 36 |
| `fair/c_pan_distant` | 5 s | 235 s | 47 s | 134 px / on | 45 |
| `fair/d_wall_crossing` | 7 s | 296 s | 42 s | 37 px / on | 15 |
| `fair/e_street_crossing` | 8 s | 219 s | 28 s | 23 px / on | 1 (the range is the whole clip) |
| `fair/f_plaza_small_walker` | 4 s | 164 s | 41 s | 91 px / on | 96 |

(v3 on the same clips: 43 to 91 s per second; the ranges of this table are the ones used for the v4 comparison.) The scene analysis costs about 0.5 s per frame (RT-DETR + one SAM 2 cut-out per person, 20 to 90 s per run) and the plate with up to 96 sampled frames about 15 to 60 s; the rest is MiniMax-Remover, now one 15 s load per run instead of one per chunk and run on the box around the hole.

## Honest verdict (v4)

Checked on frames at 100 % (crops of the worst frame of every clip, original | v3 | v4, in `~/projects/muninn-review/demo/erase-video-v4/`, side-by-side video `~/projects/muninn-review/demo/muninn-borrar-video-v4.mp4`). Test clips are Pexels-licensed, kept locally only (`~/projects/muninn-review/video-erase-test/fair/CREDITS.md`).

Against the five defects of the v3 review:

1. **Dark-red and dark torn patches on the hard street clip (frame 15): fixed.** Every person is now cut out and left out of the samples; the wall, the doorway, the stop sign and the bicycles behind where the man was come from real frames. What is left beside overlapped people is a faint ghost, not a coloured patch.
2. **Café chairs (`e`): fixed.** The chairs the woman walks past are real chairs rebuilt from the frames where she is elsewhere (the dominant cause was that her pixels counted as frames that "show" the spot, so the plate distrusted it and handed it to the generative fill); sharp at 100 %.
3. **Hand-held clip with zoom (`a`): fixed apart from a faint patch.** The homography follows the zoom; the smudge at the feet and the white and dark patches are gone. A faint darker strip remains at the right edge of the big tree in the last frames (where the man leaves the picture).
4. **Poster wall (`d`): fixed.** Nothing betrays the removal at normal size or at 100 %, also while her light-blue top crosses the wall of the same colour (she is cut out by the detector, not told apart by colour).
5. **Snow clip.** The pale edge is gone (seam match), the white blob and the dark halo stay gone. Left: a **soft grey ghost** beside the middle man where the removed man was half behind him (soft, no coloured or torn patch), and the identity check still flags frames 58 to 82 (the man leaves the picture) and leaves them untouched, as in v2 and v3.

Per clip: **b, d, e, f clean** (f needs a correct mark: the woman is small, and a click that misses her selects the facade; the identity check then leaves the clip untouched). **a: clean** except the faint strip above. **c: good with small defects**: both men gone (the companion goes with the removed man because he is inside the hole), but a few dark and light specks (about 30 px) remain on the hedge in some frames and the shadow area is a little soft. **Hard street: clean of coloured patches**, soft where people overlap. **Snow: soft ghost, no patches.**

Things that did not work out, recorded so nobody repeats them:

* **Second engine inside the quality gate** (ProPainter pieces where the first engine's cells score bad). On the snow clip its pieces scored well but copied the clothes of the people next to the hole, so the gate with it produced dark blocky patches that the first engine alone did not have. The code is kept behind `MUNINN_GATE_ALT=1`; by default the gate chooses between the first engine's fill and the soft fill only. The colour test alone was also too eager (dark patches are plausible in snow when something dark is near): a cell is bad only when its colours do not occur around the hole **and** its mean colour is far from the real cells next to it.
* **Posters that show a person** are detected as people; people static in more than 70 % of the frames are therefore given back to the background.
* **Detection misses** (a person in some frames only) are bridged for one or two frames; longer gaps fall back on the colour test of v3.

Still failing, in order of importance:

* **Small specks and softness where a mover's shadow or the hedge edge meets the hole** (`c`): the quality gate does not flag them (their colours occur around the hole).
* **Overlapped people** are kept by their cut-out; where the removed person was hidden behind them, the generative fill invents a soft ghost.
* **The extra frames are not cleaned of the removed object when it is not a person** (a dog, a car): it is left out only by the colour test.
* **Strong parallax** (close objects while the camera travels): handled per patch, not modelled; the plate is off beyond 45 % of the width of travel.
* **Speed**: 28 to 95 s of processing per second of video with MiniMax; the analysis and the plate are CPU work that could be sped up.
* The identity check can still give a false alarm when the marked person is completely hidden by somebody else.

## The e2e failure (`video-erase-overlay` never appeared): cause and fix

The picture area of the dialog was a fixed height (`min(34vh, 380px)`, 245 px at 1280 x 720) with `overflow-hidden`, but the picture itself got the full width of the dialog (930 px) and, with its aspect ratio, a height of 518 px: only the top half was visible, the rest was cropped, and the click the spec makes at 85 % of the picture's box landed outside the visible picture, outside it (the dialog was gone afterwards). A person with a small window could not mark anything in the lower half either. The picture is now as tall as its area and as wide as its shape needs (`STAGE_HEIGHT` in `VideoEraseEditor.tsx`), so what the box says is what can be clicked; the spec passes the click and shows the overlay.
