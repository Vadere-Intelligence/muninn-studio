# Third-party notices

Muninn itself is licensed under the **GNU General Public License v3.0 or later** (see `LICENSE`).
It uses, bundles or downloads the third-party components below, each under its own licence. Components
that run as separate programs (ffmpeg, tsMuxeR, Piper, whisper.cpp, OpenBDAuth, dvdauthor…) are not
linked into Muninn: they are invoked as external processes.

Where a folder of the repository carries its own `LICENSES.md` / `CREDITS.md`, that file is the
detailed, authoritative list for that folder.

## Bundled in this repository

| Component | Where | Licence | Notes |
|---|---|---|---|
| gl-transitions (125 GLSL transitions, various authors) | `src/Muninn.Core/Data/transitions.json`, `renderer/src` | MIT | Author of each transition kept in the catalogue entry |
| Muninn's own transitions (3D `M3d*`, xfade-style `X*`), luma masks, stickers | `renderer/scripts`, `src/Muninn.Core/Data/lumas/`, `renderer/stickers/` | GPL-3.0-or-later (code); masks and stickers CC0 | See `lumas/CREDITS.md`, `stickers/LICENSES.md` |
| Fonts (Plus Jakarta Sans, Playfair Display, Cormorant Garamond, Oswald, …) | `renderer/fonts/` | SIL Open Font License 1.1 | See `renderer/fonts/LICENSES.md` |
| Natural Earth vector data | `renderer/geo/` | Public domain | See `renderer/geo/LICENSES.md` |
| GeoNames place names | `renderer/geo/` | CC BY 4.0 | Attribution: «Place names: GeoNames, https://www.geonames.org/, licensed under CC BY 4.0.» |

## Libraries (NuGet / npm)

| Package | Licence |
|---|---|
| Microsoft.ML.OnnxRuntime(.Gpu) | MIT |
| SkiaSharp | MIT |
| MetadataExtractor | Apache-2.0 |
| Microsoft.Data.Sqlite | MIT |
| System.CommandLine | MIT |
| Electron | MIT |
| React, React DOM | MIT |
| Radix UI, motion, sonner, clsx, tailwind-merge, tw-animate-css | MIT |
| class-variance-authority | Apache-2.0 |
| lucide-react | ISC |
| @fontsource-variable fonts (interface: Space Grotesk; text layer: see renderer/fonts/LICENSES.md) | OFL-1.1 |

Development-only tools (TypeScript, Vite, Vitest, Playwright, xUnit, esbuild…) are not distributed.

## AI models (downloaded or exported by `tools/export-models/`, not stored in the repository)

Full table with sources and SHA256 sums: `tools/export-models/MODELS.md`.

| Model | Licence |
|---|---|
| CLIP ViT-L/14 (OpenAI) | MIT |
| LAION improved aesthetic predictor | Apache-2.0 (training data includes AVA, research use) |
| YuNet face detector | MIT |
| SFace face recognition | Apache-2.0 |
| Silero VAD | MIT |
| beat_this | MIT |
| Real-ESRGAN realesr-general-x4v3 | BSD-3-Clause |
| GFPGAN v1.4 | Apache-2.0 |
| LaMa big-lama inpainting (advimman/lama; ONNX export by Carve/LaMa-ONNX), "Borrar objetos" | Apache-2.0 |
| Stable Diffusion 1.5 inpainting (runwayml / CompVis / Stability AI weights; fp16 ONNX conversion by RanaLLC), "Borrar objetos" in high quality, optional download | CreativeML OpenRAIL-M (https://huggingface.co/spaces/CompVis/stable-diffusion-license): free use including commercial, with the use-based restrictions of the licence passed on to users; not bundled |
| SAM 2 video predictor and the `sam2.1_hiera_tiny.pt` checkpoint (Meta; https://github.com/facebookresearch/sam2, pinned commit), optional part of the video removal pack: installed by `tools/video-erase/setup.sh` into the tools folder, never bundled; keeps the identity of the followed object across frames | Apache-2.0 |
| SAM 2 Hiera-small (Meta; ONNX export by vietanhdev/segment-anything-2-onnx-models), "Borrar objetos" | Apache-2.0 |
| DDColor tiny | Apache-2.0 (trained on ImageNet, research data) |
| Fast neural style (ONNX model zoo) | BSD-3-Clause |
| RNNoise model `bd.rnnn` (GregorR/rnnoise-models) | No copyright claimed by its author |
| Whisper (whisper.cpp ggml models) | MIT |
| Piper voices: es_ES-davefx-medium / es_ES-sharvard-medium | CC0 / CC BY 3.0 |

## External programs (installed separately or bundled by the installers)

| Program | Licence | Notes |
|---|---|---|
| FFmpeg / ffprobe | LGPL-2.1+ or GPL-2.0+ depending on the build (the builds used include x264, x265 and vid.stab, so GPL) | Source: https://ffmpeg.org/download.html |
| x264, x265, vid.stab (inside FFmpeg) | GPL-2.0-or-later | |
| tsMuxeR | Apache-2.0 | |
| Piper TTS | MIT (uses espeak-ng, GPL-3.0) | |
| whisper.cpp | MIT | |
| dvdauthor, spumux | GPL-2.0 | |
| xorriso / growisofs / cdrtools | GPL / CDDL | Linux disc burning |
| OpenBDAuth | Apache-2.0 with the Commons Clause and an additional condition of its licensor | Blu-ray menu authoring. On Linux it is installed separately; the Windows and macOS installers bundle it in its own folder with its `LICENSE`, `NOTICE` and `THIRD_PARTY_LICENSES.md`. It always runs as a separate program and is never linked into Muninn. Its licence allows free redistribution but **forbids selling it, alone or bundled**: anyone who wants to sell a build of Muninn must remove OpenBDAuth from it. |
| ProPainter (S-Lab, Nanyang Technological University; https://github.com/sczhou/ProPainter) | **S-Lab License 1.0: non-commercial use only** | "Borrar objetos del vídeo". **Optional pack the user installs with `tools/video-erase/setup.sh`; never bundled in the installers, never in this repository.** The script downloads the source at a pinned commit and its weights (checked by SHA256) into the tools folder and Muninn runs it as a separate Python process. The interface says «Uso no comercial» only when the pack is installed, i.e. when ProPainter can actually be used (the clean-plate rebuild of static backgrounds and the SAM 2 tracker are permissive and do not need it). See `docs/VIDEO_ERASE.md`. |
| MiniMax-Remover weights (Bojia Zi et al.; weights https://huggingface.co/zibojia/minimax-remover, which include the Wan 2.1 VAE) | Weights **CC BY-NC 4.0: non-commercial use only**. The authors' source repository (https://github.com/zibojia/MiniMax-Remover) states **no licence** (checked 05/12/2026: no LICENSE file, GitHub reports none), so **none of its code is used, copied or downloaded** | "Borrar objetos del vídeo", optional generative fill for what no frame ever shows. **Optional addition to the pack, installed by the user with `tools/video-erase/setup_minimax.sh`; never bundled, never redistributed, never in this repository.** The script downloads only the weights at a pinned revision (SHA256 checked) into the tools folder. `tools/video-erase/minimax_fill.py` is our own inference code (a Wan-style DiT written on diffusers' building blocks; it loads the checkpoint by its tensor names and was checked to give identical output to the authors' model), run as a separate Python process that loads the weights once per run; ProPainter is the fallback. Same «Uso no comercial» notice as ProPainter. |
| RT-DETR `PekingU/rtdetr_r50vd` (Peking University; https://huggingface.co/PekingU/rtdetr_r50vd, revision `df939e66...`; trained on COCO) | Apache-2.0 | "Borrar objetos del vídeo", scene analysis: finds every person of the clip so that their pixels are never used to rebuild the background. Optional part of the pack, installed by `tools/video-erase/setup_scene.sh`, never bundled. |
| OpenCV (`opencv-python-headless`, SIFT + RANSAC homography) | Apache-2.0 | Camera model of the video removal (zoom, rotation, perspective), in the pack's Python environment. |
| diffusers, accelerate, huggingface_hub, transformers (installed by `setup_minimax.sh` into the pack's virtual environment) | Apache-2.0 | |
| PyTorch / torchvision (downloaded by the same script, inside its own virtual environment) | BSD-3-Clause | |

## Online services (opt-in only)

| Service | Terms |
|---|---|
| OpenStreetMap tiles (`tile.openstreetmap.org`), only when «mapa detallado» is switched on for a project | Map data © OpenStreetMap contributors, ODbL. The attribution is drawn on the map. Usage policy: https://operations.osmfoundation.org/policies/tiles/ |

## Music library (optional, `tools/setup-audio-library.sh`)

Tracks are CC0 or CC BY. The credits are kept per track in the library manifest and added to the film's
closing credits when a CC BY track is used.
