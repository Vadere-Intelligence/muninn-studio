<p align="center">
  <img src="docs/brand/svg/horizontal-oscuro.svg" alt="Muninn" width="420">
</p>

<p align="center"><strong>Turn photos, videos and music into a finished film or a Blu-ray with menus. Free, local, no account.</strong></p>

<p align="center">
  <a href="../../releases/latest"><strong>Download</strong></a> ·
  <a href="#install">Install</a> ·
  <a href="docs/DEVELOPMENT.md">Developer guide</a> ·
  <a href="CONTRIBUTING.md">Contribute</a> ·
  <a href="README.es.md">Español</a>
</p>

<p align="center">
  <img src="docs/media/hero.gif" alt="Short clip of a film made by Muninn: crossfades, a heart-shaped wipe and a slow camera move over a landscape" width="560">
</p>

<p align="center"><sub>Photos by Wikimedia Commons contributors; the clip is licensed CC BY-SA 4.0. <a href="docs/media/CREDITS.md">Image credits</a>.</sub></p>

Muninn takes a folder of photos and videos plus a few songs and builds a film: cuts on the beat, Ken Burns moves that aim at faces, transitions chosen to suit the pace, an opening slide with the place and date. You can then edit every scene, or export as it is: an MP4, a Blu-ray, UHD Blu-ray, DVD or AVCHD disc with real menus, or a photobook PDF ready to print. The analysis runs on your computer. Nothing is uploaded.

It runs on Linux, Windows and macOS, and is released under the GPL-3.0-or-later.

The name comes from Odin's raven of memory.

## What it does

**Films**

- One-click montage from a folder and some music: beat-synced cuts, tempo-aware transitions (over 120 from the `gl-transitions` collection plus Muninn's own 3D and cross-fade styles), a seed so you can re-roll the result and lock the scenes you like.
- Photos that are blurred, badly exposed, screenshots or near-duplicates are left out, and Muninn says why for each one. «Why this photo?» works for the ones it kept.
- Ken Burns moves that keep faces in frame; panoramas, 360° photos, RAW files and HEIC are handled.
- Optionally, cuts that follow the song's structure: longer shots in the quiet parts, quicker ones in the choruses, the best photos where the song peaks.
- 3D photos: the camera moves a little and the foreground moves against the background, per scene or picked automatically.
- Two portrait photos taken together share one scene, side by side, in a widescreen film (the framing keeps the faces in each half); you can split, join and swap them.
- Motion photos (Samsung, Google Pixel, iPhone Live Photos): each scene can stay a photo, play its short clip, or play the clip and then hold on the photo; the film has a default for all of them.
- Storyboard and multitrack timeline, live preview that matches the export, undo and redo, saved projects in readable JSON.
- Text layer with 24 templates, lower thirds, credits, an offline animated travel map, subtitles from speech.
- Four audio tracks (music, original sound, voice, effects) with ducking, a voice-over recorder, offline voices, noise reduction and EBU R128 loudness.
- Canvas formats 16:9, 9:16, 1:1, 4:5, 4:3 and 21:9; exports up to 8K and HDR10; HEVC, YouTube and GIF profiles; one-click exports for WhatsApp, Telegram and a TV's USB port.
- A print-ready photobook or booklet (PDF) made from the film: the chapters become pages, and no face is cut by a crop.

**Discs**

- Blu-ray 1080, **UHD Blu-ray 4K**, DVD and AVCHD, several films per disc, chapters, two audio tracks.
- Eight menu templates with live preview, moving backgrounds and menu music, plus a remote-control simulator.
- Printable disc label and case cover; burning from the app (Linux, Windows and macOS), with the result checked after writing.

**Photo editing and AI**

- Colour and tone, 46 one-click effects, frames, stickers, crop, red-eye, matching tones between photos.
- On-device models: upscaling, face restoration, colourising old photos, artistic styles, object removal (LaMa, with an optional Stable Diffusion engine), search by content, face grouping with names you give them.
- A library of the folders you watch, with stars, tags, albums and smart albums.

**Video tools**

- Speed from 0.25x to 16x, AI slow motion, reverse, stabilisation, denoise, chroma key, masks and object tracking.
- Remove a person or object from a clip, with an optional pack (see [Optional downloads](#optional-downloads)).

**Privacy**

- Everything is analysed and rendered on your machine. No account, no telemetry, no automatic update checks, no cloud credits.
- The only network use is opt-in: the AI models, when you choose to download them, and detailed map tiles from OpenStreetMap, if you switch them on for a film.

## Download

Get the installer for your system from the [latest release](../../releases/latest):

| System | File |
|---|---|
| Linux (x86-64) | `Muninn-<version>-x86_64.AppImage` |
| Windows 10 or 11 (x64) | `Muninn-<version>-win-x64.exe` |
| macOS 14 or later, Apple Silicon | `Muninn-<version>-mac-arm64.dmg` |

There is no build for Intel Macs: the AI runtime Muninn uses (ONNX Runtime 1.30) no longer ships for them.

Each release lists the SHA-256 sums in `SHA256SUMS`. The builds are **not code-signed** yet, so your system will warn you the first time (see below).

## Install

### Linux

```bash
chmod +x Muninn-*.AppImage
./Muninn-*.AppImage
```

If the AppImage does not start, install FUSE 2 (`libfuse2` on Debian and Ubuntu, `fuse2` on Arch) or run it with `--appimage-extract-and-run`. The Linux build does not bundle ffmpeg: install `ffmpeg` (with libx264, libx265 and vid.stab) from your distribution. For HEIC photos you also want `libheif` (`heif-convert`); for DVDs `dvdauthor` and `xorriso` or `genisoimage`; for burning `growisofs` or `xorriso`. The first-run screen lists what is missing and the command that fixes it.

On the first start Muninn offers to add itself to the applications menu. Each new AppImage updates that launcher and its icon the first time you open it. If the dock still shows an old icon, unpin Muninn, log out and back in, and pin it again. If that is not enough, refresh the icon cache and log in again:

```bash
touch ~/.local/share/icons/hicolor
[ -f ~/.local/share/icons/hicolor/icon-theme.cache ] && gtk-update-icon-cache -f -t ~/.local/share/icons/hicolor   # GNOME, Xfce, Cinnamon
rm -f ~/.cache/icon-cache.kcache && kbuildsycoca6 --noincremental                                                   # KDE Plasma 6
```

### Windows

Run the installer. SmartScreen will say it protected your PC because the file is unsigned: choose **More info**, then **Run anyway**. It installs per user and needs no administrator rights. ffmpeg, tsMuxeR, Piper, whisper.cpp and the Blu-ray authoring tools are inside the installer.

### macOS

Apple Silicon (M1 or later) and macOS 14 Sonoma or later. Open the DMG and drag Muninn to Applications. The app has no Apple Developer ID and is not notarised, so macOS blocks it the first time:

1. Open Muninn from Applications. macOS says it cannot verify the developer: click **Done** (or **OK**).
2. Open **System Settings**, then **Privacy & Security**. Near the bottom, next to the message about Muninn, click **Open Anyway** and confirm with your password.
3. Open Muninn again and choose **Open**. From then on it opens normally.

If macOS says the app «is damaged and can't be opened», or **Open Anyway** does not appear, remove the quarantine flag in Terminal and open it again:

```bash
xattr -dr com.apple.quarantine /Applications/Muninn.app
```

ffmpeg, tsMuxeR, whisper.cpp and the Blu-ray authoring tools are inside the DMG. Offline voices (Piper) are not available on macOS in this release.

## System requirements

- 64-bit Linux, Windows 10/11, or macOS 14 or later on Apple Silicon. The installers are 300 to 450 MB.
- 8 GB of RAM is comfortable; 16 GB for large libraries or 4K. About 10 GB of free disk for caches, plus the AI models if you download them (about 2 GB, 4 GB with the high-quality object removal).
- A GPU is optional. Without one everything works, only slower.
  - Video encoding: NVIDIA NVENC and VAAPI (Intel, AMD) on Linux; NVENC, Intel QSV and AMD AMF on Windows; VideoToolbox on macOS. Muninn tests each encoder and falls back to the CPU. Discs always use the CPU encoders (x264, x265), which keep to the disc rules.
  - AI models: run on the CPU by default. On Linux with an NVIDIA card they can use CUDA (`MUNINN_CUDA_LIBS`). The macOS build uses the CPU package of ONNX Runtime.
- A Blu-ray or DVD burner only if you want to burn discs. You can always make an ISO.

## Optional downloads

None of these are inside the installers. Muninn starts and makes films without any of them; the first-run screen and Settings say what each one adds.

**Where things go.** Models live in `<data>/models` and the optional packs (voices, whisper.cpp, OpenBDAuth, GeoNames, the video-removal pack) in `<data>/tools`, where `<data>` is:

| System | `<data>` | Cache |
|---|---|---|
| Linux | `$XDG_DATA_HOME/muninn` (default `~/.local/share/muninn`) | `$XDG_CACHE_HOME/muninn` (default `~/.cache/muninn`) |
| Windows | `%LOCALAPPDATA%\Muninn` | `%LOCALAPPDATA%\Muninn` |
| macOS | `~/Library/Application Support/Muninn` | `~/Library/Caches/Muninn` |

`MUNINN_MODELS` and `MUNINN_TOOLS` override them. The setup scripts under `tools/` use the same folders.

**AI models.** Open **Preferences, Extras** (the gear at the top; or **Download the extras** on the first-run screen) to download them inside the app: face detection and recognition, speech detection, search by words, AI slow motion, object removal in photos, 3D photos and photo descriptions for title suggestions. Each file is checked against its SHA-256, an interrupted download resumes, and the files go to the app's models folder. Licences: MIT and Apache-2.0, except the optional high-quality object removal (Stable Diffusion 1.5, CreativeML OpenRAIL-M, 2.1 GB), which is a separate download with its licence named. The full list: [`tools/export-models/MODELS.md`](tools/export-models/MODELS.md).

The models Muninn exports itself (photo scoring and tags, the beat model, upscaling, face restoration, colourising and the art styles) are hosted as assets of the [`models-1` release](https://github.com/Vadere-Intelligence/muninn-studio/releases/tag/models-1) and download from the same panel; each file is checked against its SHA-256. Without them the app picks photos in date order, uses a fixed beat grid and hides those tools. To build them yourself instead you need a clone of the repository, `bash`, `curl` and [`uv`](https://docs.astral.sh/uv/) (Linux or macOS; on Windows, Git Bash is untested):

```bash
git clone <this repository> && cd <folder>
tools/export-models/setup_models.sh ~/muninn-tools
```

Then, in the app, choose that `models` folder (**I already have them in a folder…** on the first-run screen), or set `MUNINN_MODELS=~/muninn-tools/models` (or `MUNINN_TOOLS=~/muninn-tools`, from which Muninn reads `models/` and `geonames/`). An `export` only reaches apps started from that shell, not from the Dock, Finder or the Start menu.

**Sound and voice** (Linux only): `tools/setup-audio.sh` (Piper voices, whisper.cpp, RNNoise) and `tools/setup-audio-library.sh` (about 120 CC0 and CC BY sounds and songs, with credits). On Windows the installer already carries Piper and whisper.cpp; the voice and speech models have no download route on Windows or macOS yet.

**Packs with their own licences**

| Pack | What for | Licence | Read this |
|---|---|---|---|
| ProPainter (`tools/video-erase/setup.sh`) | Removing objects from video | S-Lab License 1.0: **non-commercial use only** | [`docs/VIDEO_ERASE.md`](docs/VIDEO_ERASE.md) |
| Stable Diffusion 1.5 inpainting (Preferences, Extras; high-quality mode of object removal in photos) | Object removal in photos | CreativeML OpenRAIL-M: commercial use allowed, with use restrictions | [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md) |

They are never bundled and never downloaded unless you ask for them. The interface marks the non-commercial ones. If you need commercial use, do not install them; the rest of Muninn does not depend on them.

## Known limits

Muninn is a first release. Read [the release notes](docs/releases/v1.0.0.md) for the honest list. The short version: the installers are unsigned, discs have been checked with software players and simulators but not on a wide range of real players and burners, and removing objects from video works best with a static camera.

## Build from source

You need the .NET SDK 10 and Node.js 26 with npm (the version CI uses). `npm run app:dist` also needs, on Windows, Python 3 with pip; on macOS, the Xcode command-line tools, cmake and Python 3 with pip. It downloads the bundled programs itself (pinned, SHA-256 checked).

```bash
npm install
npm run build          # renderer bundle + dotnet build -c Release
npm test               # vitest (renderer, app) + xUnit, without the tests that need the AI models
npm run app:dev        # the app with hot reload
npm run app:dist       # installer for the OS you are on, in out/dist/
```

More in the [developer guide](docs/DEVELOPMENT.md) and [CONTRIBUTING.md](CONTRIBUTING.md).

## How it compares

A neutral look at Muninn next to the typical commercial slideshow application. «Typical» means what such products usually offer; individual products differ, so check the one you use.

| | Muninn | Typical commercial slideshow software |
|---|---|---|
| Price and licence | Free, GPL-3.0-or-later | Paid licence or subscription |
| Platforms | Linux, Windows, macOS | Often Windows only |
| Account or internet | Neither needed | Often an account; some AI features use the cloud |
| AI features | On your machine, no credits or limits | On-device or cloud, sometimes with credits |
| Automatic montage | Beat-synced, explains what it left out | Usually a wizard with fewer explanations |
| Discs | Blu-ray, UHD Blu-ray 4K, DVD, AVCHD, with menus | Blu-ray 1080 and DVD are common |
| Project files | Readable JSON | Proprietary |
| Source code | Open | Closed |
| Bundled stock content, templates, support | Small (CC0 and CC BY libraries you download) | Often large, with official support |
| Maturity | New, first release | Years of releases and polish |

## Languages

The app and the disc menus come in British English and Spanish (Spain), and follow the system language. See [docs/I18N.md](docs/I18N.md) for how to add one.

## Licence

Copyright (C) 2026 Pedro Manso. Muninn is free software under the **GNU General Public Licence, version 3 or (at your option) any later version**: see [LICENSE](LICENSE). It comes with no warranty.

The exception is the eight test scripts in `bluray/` that import OpenBDAuth: they are under the MIT licence ([bluray/LICENSE-MIT.txt](bluray/LICENSE-MIT.txt)), because OpenBDAuth's licence does not fit the GPL.

Third-party components keep their own licences. They are listed, with their terms, in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). The same notice is reachable in the app under Preferences, About.

## Credits

Written by Pedro Manso at Vadere. Muninn stands on the work of many projects: FFmpeg, ONNX Runtime, Electron, SkiaSharp, gl-transitions, OpenBDAuth, tsMuxeR, whisper.cpp, Piper, LibRaw, and the authors of the models and fonts listed in the notices. The raven logo and brand are in [`docs/brand`](docs/brand).
