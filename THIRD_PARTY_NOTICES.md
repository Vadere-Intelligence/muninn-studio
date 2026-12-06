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
| Fonts (Plus Jakarta Sans, Playfair Display, Cormorant Garamond, Oswald, Special Elite, …) | `renderer/fonts/` | SIL Open Font License 1.1, except Special Elite: Apache-2.0 | See `renderer/fonts/LICENSES.md`; both licence texts ship next to the fonts |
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

## Licence texts in the installers

Every installer carries Muninn's `LICENSE` and this file in its resources folder (Settings, About opens them). Next to the bundled
programs, `bin/<system>/licenses/` holds the licence text of each one whose archive has none of its own (ffmpeg, whisper.cpp, Piper,
espeak-ng, ONNX Runtime) and copies those that do (tsMuxeR); the fonts carry `OFL.txt` and, for the text layer, `LICENSES.md`,
`OFL-1.1-text.txt` and `Apache-2.0-text.txt`. Electron's and Chromium's licences sit next to the program (`LICENSE.electron.txt`,
`LICENSES.chromium.html`).

## Images in the documentation

`docs/media/hero.gif` and `docs/media/social-preview.png` are adaptations of Wikimedia Commons photographs (CC BY-SA 2.0, 3.0 and 4.0, and public domain) and are licensed CC BY-SA 4.0. Authors, source links and the compatibility note: `docs/media/CREDITS.md`.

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
| RIFE 4.25 lite (hzwer/Practical-RIFE, MIT; ONNX export by t9749/rife-4.25-lite-onnx), AI slow motion | MIT |
| GFPGAN v1.4 | Apache-2.0 |
| Florence-2 base (Microsoft; ONNX export by onnx-community), photo descriptions behind the title suggestions | MIT |
| LaMa big-lama inpainting (advimman/lama; ONNX export by Carve/LaMa-ONNX), "Borrar objetos" | Apache-2.0 |
| Stable Diffusion 1.5 inpainting (runwayml / CompVis / Stability AI weights; fp16 ONNX conversion by RanaLLC), "Borrar objetos" in high quality, optional download | CreativeML OpenRAIL-M (https://huggingface.co/spaces/CompVis/stable-diffusion-license): free use including commercial, with the use-based restrictions of the licence passed on to users; not bundled |
| SAM 2 Hiera-small (Meta; ONNX export by vietanhdev/segment-anything-2-onnx-models), "Borrar objetos" | Apache-2.0 |
| DDColor tiny | Apache-2.0 (trained on ImageNet, research data) |
| Fast neural style (ONNX model zoo) | BSD-3-Clause |
| HTDemucs / Demucs v4 (Meta FAIR, facebookresearch/demucs; ONNX conversion by smank/htdemucs-onnx with the Mixxx Demucs fork), «Separar sonido», optional download | MIT |
| RNNoise model `bd.rnnn` (GregorR/rnnoise-models) | No copyright claimed by its author |
| Whisper (whisper.cpp ggml models) | MIT |
| Piper voices: es_ES-davefx-medium / es_ES-sharvard-medium | CC0 / CC BY 3.0 |

## External programs (installed separately or bundled by the installers)

| Program | Licence | Notes |
|---|---|---|
| FFmpeg / ffprobe | GPL-3.0-or-later (both bundled builds are configured with `--enable-gpl --enable-version3`) | Windows: gyan.dev release build 9.1 "full" (https://github.com/GyanD/codexffmpeg/releases/tag/9.1), FFmpeg source https://github.com/FFmpeg/FFmpeg/commit/74e4393595; its `README.txt` (configuration and the version of every library linked in) ships as `licenses/ffmpeg-BUILD-README.txt`. macOS: martin-riedl.de static release build 9.1, FFmpeg source https://ffmpeg.org/releases/ffmpeg-9.1.tar.xz, build scripts https://git.martin-riedl.de/ffmpeg/build-script, configuration and library versions in `licenses/ffmpeg-versions.txt`. Linux: the distribution's ffmpeg, not bundled. |
| x264, x265, vid.stab, SVT-AV1 and the other libraries linked into those builds | GPL-2.0-or-later and compatible licences | Listed per build in the files above. The macOS build has no vid.stab. |
| tsMuxeR 4.0.0 (teaching-droid fork of justdan96/tsMuxer), command-line program only | Apache-2.0 | Windows and macOS installers, with its `LICENSE`, `NOTICE`, `THIRD-PARTY-NOTICES.txt` and `licenses/` |
| Piper TTS (Windows installer only) | MIT; it uses espeak-ng (GPL-3.0) and ONNX Runtime (MIT) | The three licence texts ship in `licenses/` |
| whisper.cpp | MIT | Windows: release b5907; macOS: built from tag v1.9.6 |
| Python (CPython) and Pillow, for OpenBDAuth | PSF License; Pillow: MIT-CMU | Windows: python.org embeddable 3.12.8; macOS: python-build-standalone 3.12.16. Their licence files ship with them |
| Noto Sans, Noto Serif (disc menus) | SIL Open Font License 1.1 | Bundled in `fonts/` with `OFL.txt` |
| dvdauthor, spumux | GPL-2.0 | |
| xorriso / growisofs / cdrtools | GPL / CDDL | Linux disc burning |
| OpenBDAuth | Apache-2.0 with the Commons Clause and an additional condition of its licensor | Blu-ray menu authoring. On Linux it is installed separately; the Windows and macOS installers bundle version 1.40.1 in its own folder with its `LICENSE`, `THIRD_PARTY_LICENSES.md` and `licenses/` (upstream has no `NOTICE` file). One line is changed at build time: `--demux` is removed from a tsMuxer option line in `modules/menu_author.py`, so the bundled tsMuxeR accepts the menu clips; the file carries a comment saying so and `MUNINN-CHANGES.txt` next to its `LICENSE` describes the change. It always runs as a separate program and is never linked into Muninn. Its licence allows free redistribution but **forbids selling it, alone or bundled**: anyone who wants to sell a build of Muninn must remove OpenBDAuth from it. |
| ProPainter (S-Lab, Nanyang Technological University; https://github.com/sczhou/ProPainter) | **S-Lab License 1.0: non-commercial use only** | "Borrar objetos del vídeo". **Optional pack the user installs with `tools/video-erase/setup.sh`; never bundled in the installers, never in this repository.** The script downloads the source at a pinned commit and its weights (checked by SHA256) into the tools folder and Muninn runs it as a separate Python process. The interface says «Uso no comercial» wherever the feature is offered. See `docs/VIDEO_ERASE.md`. |
| PyTorch / torchvision (downloaded by the same script, inside its own virtual environment) | BSD-3-Clause | |

## Online services (opt-in only)

| Service | Terms |
|---|---|
| OpenStreetMap tiles (`tile.openstreetmap.org`), only when «mapa detallado» is switched on for a project | Map data © OpenStreetMap contributors, ODbL. The attribution is drawn on the map. Usage policy: https://operations.osmfoundation.org/policies/tiles/ |

## Music library (optional, `tools/setup-audio-library.sh`)

Tracks are CC0 or CC BY. The credits are kept per track in the library manifest and added to the film's
closing credits when a CC BY track is used.
