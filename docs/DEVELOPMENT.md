# Muninn: developer guide

The long-form reference for building, running and driving Muninn from the command line. For an overview and downloads, see the [README](../README.md).

This guide was written on Linux (Arch): package commands use `pacman`, the timings are from one machine, and the `tools/*.sh` setup scripts are Linux-only unless their header says otherwise. On other systems use your own package manager; the installers' build (`npm run app:dist`) and its prerequisites per system are in the README, «Build from source».

Muninn is named after one of Odin's two ravens, the one of memory.


## Layout

| Path | What |
|---|---|
| `src/Muninn.Core` | .NET 10 library: project model (JSON), director (auto-montage), beat analysis contract, timeline resolver / render plan, media probing, input normalisation, audio mix, mux + chapters |
| `src/Muninn.Analysis` | local AI (ONNX Runtime): quality, duplicates, people, focus regions, best video segments, chapters, beats. Also `Integration/DirectorBridge` (analysis -> director input). See `ANALYSIS_FORMAT.md` |
| `src/Muninn.Disc` | Blu-ray, DVD and AVCHD: compliant encodes, 8 menu templates and moving menu backgrounds (Skia), OpenBDAuth project writer and headless export, dvdauthor/spumux, simulator and libdvdnav checks, printable disc labels and covers |
| `src/Muninn.Cli` | `muninn` command (`auto`, `render`, `disc`, `analyze`, `music`, `report`, `parity`, `device`, `transitions`, `highlights`) |
| `src/Muninn.Server` | JSON-RPC 2.0 server over stdio that the desktop app spawns (same library code as the CLI). Contract: [docs/APP_API.md](APP_API.md) |
| `app/` | Desktop app: Electron + Vite + React 19 + TypeScript + Tailwind v4 + shadcn/ui. Live preview with the same WebGL2 renderer as the export (imports `renderer/`) |
| `tests/*` | xUnit tests (Core, Analysis, Disc, Server) and vitest (renderer, app) |
| `renderer/` | TypeScript (npm workspace): WebGL2 renderer + headless Electron exporter. Consumes the render plan JSON, contains no montage logic. Also the text layer (`src/text.ts`, 24 templates in `src/text-templates.json`, 9 bundled OFL fonts in `fonts/`) and the offline travel map (`src/map/`, data in `geo/`) |
| `bluray/` | Blu-ray evaluation (`EVALUATION.md`) and the Python helpers `muninn disc` drives: `openbdauth/export_project.py`, `openbdauth/simulate.py`, `simulate_clicks.py`, `simulate_chain.py`, `render_menu_pages.py`, `verify_disc.sh` |
| `scripts/make-fixtures.py` | synthetic photos/videos/songs for tests (written to `fixtures/`, gitignored) |

Flow of `muninn render`: normalise inputs (ffmpeg) → write `<out>/work/<film>/<film>.plan.json` → Electron renders frames with WebGL2 and pipes raw RGBA to an ffmpeg encoder → ffmpeg mixes the audio (acrossfade, ducking, two-pass EBU R128: -16 LUFS for files, -14 for YouTube, -23 for discs) → mux with chapters → `film.mp4` + `film.chapters.json`. Photos are normalised into sRGB (`SkiaPhotoResizer` converts from the file's ICC profile while decoding, so Display P3 and Adobe RGB photos keep their saturation); the renderer and the editor's player read them with `colorSpaceConversion: 'none'`, which is right only because of that, and the preview and the export use the same conversion.

## Requirements

* Linux with `ffmpeg`/`ffprobe` (libx264, zscale/tonemap, sidechaincompress, loudnorm) and `heif-convert` (libheif) for HEIC.
* .NET SDK 10.
* Node.js 24+ and npm. If there is no system npm, put one on the PATH (the maintainer keeps a copy in his own tools folder, see below):

  ```bash
  export PATH=/path/to/node/bin:$PATH
  ```

## Tools, models and caches (where the app looks)

Shipped code never mentions a developer folder. The defaults are per system (`PlatformPaths` in `Muninn.Core`, mirrored in `app/electron/platformPaths.ts` and `renderer/src/host/toolPath.ts`):

| | data (`<data>`) | cache |
|---|---|---|
| Linux | `$XDG_DATA_HOME/muninn` (default `~/.local/share/muninn`) | `$XDG_CACHE_HOME/muninn` |
| Windows | `%LOCALAPPDATA%\Muninn` (library and shaders stay in `%APPDATA%\Muninn`) | `%LOCALAPPDATA%\Muninn` |
| macOS | `~/Library/Application Support/Muninn` | `~/Library/Caches/Muninn` |

Models: `MUNINN_MODELS`, else `$MUNINN_TOOLS/models`, else `<data>/models` (an older `~/.local/share/photostory/models` is still read when the new one does not exist). Optional packs (piper, whisper, OpenBDAuth, GeoNames, `video-erase`, `cuda13-libs`): `MUNINN_TOOLS`, else `<data>/tools`. The setup scripts in `tools/` read the same variables and share `tools/paths.sh`; the in-app model downloader and the system check use `ModelLocator`, so they agree.

**Developer machine.** The maintainer's own tools folder is `~/projects/photostory-tools`. Nothing in the shipped code falls back to it; point to it yourself:

```bash
export MUNINN_TOOLS=$HOME/projects/photostory-tools
```

`npm run app:dev` and the e2e runs (`app/scripts/devTools.mjs`, `app/e2e/lib/env.ts`) set `MUNINN_TOOLS` to that folder when it exists and the variable is not set. Run the .NET tests that need models (`tests/Muninn.Analysis.Tests`) with the variable exported. A test (`ShippedCodeHasNoDevPathTests`, `renderer/test/noDevPath.test.ts`) fails if shipped source mentions the folder.

## Install and build

```bash
export PATH=/path/to/node/bin:$PATH   # only if npm is not installed system-wide
npm install            # installs Electron, esbuild, vitest, gl-transitions in the root workspace
npm run build          # renderer bundle (renderer/dist) + dotnet build -c Release
npm test               # vitest (renderer) + xUnit (core)
```

`npm run build -w renderer` also regenerates the transition library from `gl-transitions` (`renderer/src/transitions.generated.ts` and `src/Muninn.Core/Data/transitions.json`).

## Languages

Muninn speaks British English and Spanish (Spain): the app follows the system language on first run and Settings → «Idioma / Language» changes it at once. The engine writes its messages, disc menus and suggested titles in the same language (`MUNINN_LANG=en|es`, or the `app.setLocale` call). How the texts are organised, the glossary and how to add a language: [docs/I18N.md](I18N.md).

## Desktop app

```bash
export PATH=/path/to/node/bin:$PATH   # only if npm is not installed system-wide
./muninn-app            # builds what is missing, then opens the app
npm run app:dev         # development: Vite with hot reload + Electron
npm run app:build       # renderer bundle, .NET server (Release) and the app
node app/scripts/review.mjs --songs 4 [--export]   # drives the real app with Playwright and saves screenshots to out/review/app/
node app/scripts/review2.mjs                       # step 2: the whole editing flow (reorder, transitions, locks, intro, undo, MP4, Blu-ray) to out/review/app2/
```

The flow is three steps: drop the photo folder, add the songs, press "Crear película". Style, photo and transition times and the opening slide are under "Ajustes". The editor plays the film in real time (space bar = play/pause, the arrows move 5 s, Shift+arrows move one scene) and every change is applied live and saved to the project file on its own (Ctrl+Z / Ctrl+Shift+Z undo and redo):

* **Storyboard** under the preview: drag cards to reorder, click to select (Ctrl or Shift for several), Delete removes (with an undo toast), the chips between cards change the transition.
* **Side panel** (opens when you select something): length with a lock, framing (automatic, still or by hand), video trim and sound, "¿Por qué esta foto?"; transitions as a grid of live previews; the opening slide text; film settings (style, pace, transition time, vary).
* **Music lane** under the scrub bar: reorder, add and remove songs, with the wave and the bars of each song. «♪ N canciones» opens *Sonido > Música*, whose list also plays each song. Changing the songs anywhere puts the film together again on the new list, in the same undo step (see «New music» in [APP_API.md](APP_API.md)).
* **Fuera**: the photos Muninn left out, with the reason, and a button to bring each one back in its place by date.
* **Exportar**: tabs *Vídeo MP4*, *Blu-ray*, *DVD* and *Más*. Blu-ray and DVD have a *Menú* step before the disc is made (template row, live preview you can drive with the arrow keys, *Personalizar* for texts, photo, moving background, music and chapter pictures); *Más* makes a GIF, a picture, a picture sequence, the sound alone, the printable label and case cover, or a YouTube-ready file. An MP4 with a profile (*Alta calidad* H.264, *Más pequeño* HEVC, *Para el móvil* vertical 1080x1920, *YouTube 4K*, *Personalizado* with size, fps, quality and codec) or a Blu-ray ISO (Full HD or 4K Ultra HD) with several films and a size estimate; NVENC/VAAPI are used when they really work and the CPU otherwise. The ISO can be burned from the app (*Grabar en disco*: media check, speed, progress, read-back verification), see below.
* **Biblioteca** (start screen, lot 6g): a persistent library of the folders you watch (SQLite in `~/.local/share/muninn/library.db`; `MUNINN_LIBRARY` or `--library` to move it), rescanned on start and on demand. A virtualised grid with search by what the photos show, by place, date, person and your own tags, 1 to 5 stars, albums and smart albums (a saved search), people that you name once and are recognised everywhere, and **Nueva película** from a selection or an album. **Importar** brings new photos off a camera, phone or card (DCIM under `/run/media`, MTP/PTP mounts of gvfs; `MUNINN_FAKE_CAMERA=<dir>` pretends one) into `~/Pictures/Muninn/AAAA-MM-DD` without repeating anything, and scans with SANE when `scanimage` is installed.
* **First run**: a check screen lists what Muninn needs (ffmpeg, models, exporter) and what is optional (GPU, GeoNames, libheif, disc tools, burning program), with the command that fixes each one.

### Wayland, X11 and the graphics card (Linux)

In a Wayland session Muninn opens as a native Wayland window, also when the AppImage is started directly. Electron 41 settles this before it runs any JavaScript, and only looks at `XDG_SESSION_TYPE`: unless it is exactly `wayland` it takes X11 (XWayland). `--ozone-platform-hint`, `ELECTRON_OZONE_PLATFORM_HINT` and switches appended in `main.ts` have no effect. So `electron/entry.ts` decides first (`ozone.ts`) and, when Electron took the wrong one, replaces its own process with the same command plus `--ozone-platform=…` (`ozoneStart.ts`: same PID, terminal, arguments and AppImage mount). It happens once at most (`MUNINN_OZONE_STAGE` marks the second start), and never for the exporter or under Playwright or a debugger (those keep what Electron takes; pass `--ozone-platform=wayland` to test Wayland).

Electron crashes when the compositor refuses it, so a small `sh` waits during the first seconds of a Wayland start and opens Muninn through X11 if it dies («[muninn] Wayland did not start: opening through X11»). Without a Wayland socket X11 is used straight away.

| Setting | What it does |
| --- | --- |
| `--ozone-platform=wayland\|x11` | Electron's own switch: always obeyed, nothing is decided and there is no safety net |
| `--ozone-platform-hint=wayland\|x11\|auto` | the same as `MUNINN_OZONE`, and wins over it |
| `MUNINN_OZONE=wayland\|x11\|auto` | `auto` (the default) is Wayland when the compositor is there; a system that is not there is never used |
| `MUNINN_ANGLE=default\|gl\|gl-egl\|vulkan` | what WebGL is drawn with; `gl` by default on Linux |

`WaylandWindowDecorations` is already on by default in Electron 41; Muninn also asks for it, unless it is in `--disable-features`. `use-angle=gl` is kept: in our container it picks the same backend as Chromium's own default, on X11 and on Wayland. It has not been compared on an NVIDIA card.

Settings → General → *Graphics* says whether the card draws Muninn, which one and through what, and four seconds after the window opens the same goes to the log in one `[graphics]` line. The name comes from WebGL because `app.getGPUInfo('complete')` came back without it on Linux (Electron 41.10.7); a worker of the app asks for it (`app/public/gpuProbe.js`). When no name arrives although Electron says everything is accelerated, both say it is unknown (`UNKNOWN drawing`), not software.

**To check on a real machine** (Arch, Hyprland, NVIDIA), from a terminal, closing Muninn between one and the next:

```bash
echo "type=$XDG_SESSION_TYPE wayland=$WAYLAND_DISPLAY x11=$DISPLAY"     # type other than «wayland» explains the XWayland window of 1.1.0
./Muninn-*.AppImage 2>&1 | grep -E '^\[(graphics|muninn)\]'            # expected: GPU drawing, card NVIDIA GeForce RTX 3080, window system wayland
hyprctl clients -j | jq '.[] | select(.class=="muninn") | {xwayland, pid}'   # in another terminal, with Muninn open: "xwayland": false
MUNINN_OZONE=x11 ./Muninn-*.AppImage                                   # the old way, to compare the length slider
MUNINN_ANGLE=default ./Muninn-*.AppImage                               # Chromium's own choice, then the same with gl-egl
WAYLAND_DISPLAY=/tmp/nothing ./Muninn-*.AppImage                       # no Wayland: it must open through X11
coredumpctl list muninn                                                # after closing Muninn normally there must be no new line
```

### Burning and AppImage

Burning uses `growisofs` (`sudo pacman -S dvd+rw-tools`), or `xorriso` / `cdrecord`. Drives and media are read from udev; nothing is written unless you press *Grabar el disco*. For development and reviews `MUNINN_FAKE_DRIVE=1` pretends a blank BD-R (`empty`, a drive with nothing in it) and `MUNINN_BURN_DRYRUN=1` makes every burn a simulation (nothing is written to any device).

```bash
npm run app:dist      # out/dist/Muninn-<version>-x86_64.AppImage (self-contained .NET server + exporter + app, ~400 MB)
node app/scripts/smoke-appimage.mjs   # launches the AppImage once and creates a small project (Playwright)
node app/scripts/review-lot1.mjs      # the lot-1 review: fixes, export profiles, burn dialog (simulated), check screen -> out/review/lot1/
node app/scripts/review-lot3.mjs      # the lot-3 review: looks (filters, fine adjustments, compare, frames, crop, Auto) -> out/review/lot3/
node renderer/scripts/look-sheet.mjs photo.jpg sheet.png [looks.json]   # one photo through many looks with the real exporter (contact sheet)
```

The AppImage does not bundle ffmpeg, the AI models, CUDA libraries or OpenBDAuth / tsMuxeR: it finds them on the machine (`MUNINN_MODELS`, `MUNINN_CUDA_LIBS`, `MUNINN_TOOLS`, ffmpeg in PATH) and says what is missing on the first-run screen.

### App icons

Every icon is drawn from the official SVG files of `docs/brand/svg` by one script. Do not edit the files of `app/build/icons` by hand.

```bash
node scripts/make-icons.mjs           # writes app/build/icons: linux/<n>x<n>.png (16 to 512), icon.ico, icon.icns (up to 1024)
node scripts/make-icons.mjs --check   # writes nothing; fails when a file does not match the SVG (app/test/icons.test.ts does the same in CI)
```

* The drawing depends on the size, as the brandbook says (page 4): `icono-micro-oscuro.svg` below 48 px, `icono-medio-oscuro.svg` below 128 px, `isotipo-oscuro.svg` from 128 px.
* `linux/` goes to the AppImage (`usr/share/icons/hicolor` and `.DirIcon`) and to `dist/icons`, where the app takes the window icon (on Windows the window uses the one of `Muninn.exe`, which has a drawing per size) and the icons of the launcher it writes under `~/.local/share` (`app/electron/desktopIntegration.ts`).
* On every start the launcher is written again when its AppImage, its text or any of its icons has changed. Then the date of `~/.local/share/icons/hicolor` is changed and `gtk-update-icon-cache` runs if that folder has a cache.
* `scripts/verify-dist.mjs` checks the icon inside each packed app.

## Run

```bash
python3 scripts/make-fixtures.py fixtures            # optional test media

./muninn auto --media fixtures \
  --music fixtures/music/song_a_120bpm.mp3 fixtures/music/song_b_96bpm.mp3 \
  --beats fixtures/music/song_a_120bpm.beats.json fixtures/music/song_b_96bpm.beats.json \
  --seed 7 --style travel --project out/project.json --render out/film.mp4

./muninn render out/project.json --out out/film.mp4 [--hw vaapi|nvenc]
./muninn render out/project.json --preview-frames 12      # PNGs in out/review/
./muninn transitions [--excluded]
```

### Agent server (MCP)

`muninn-server --mcp` lets an AI agent use Muninn over the Model Context Protocol: setup, permissions and how to add an action are in
[MCP.md](MCP.md). Its editing rules are the ones of the app (`app/src/agent`), built by `npm run app:build`.

### Montage with local AI

`muninn auto` analyses the library first (cached by file hash in `~/.cache/photostory/analysis`; a `hash-index.tsv` there remembers the hash of every file by path, size and date, so analysing the same folder again, or with a few new files, only works on what is new) and the director uses the result:

* **Selection.** Photos the analysis rejects (blurry, bad exposure, screenshots) and the non-best members of duplicate groups / bursts are left out. The reasons are kept in the project JSON (`films[].excluded[]`, and `clips[].why` for the photos kept), so a UI can answer "why is this photo missing?". Locked clips are never dropped. A person cluster that would not appear at all gets its best photo back, even if it was rejected (unless it is a screenshot).
* **Density.** `--max-photos N` and `--min-photo-seconds S` (default 2): when the library is bigger than the music allows the lowest scores go first (quality, +0.10 for photos with faces, +0.04 for several people). The best photo of every person is protected.
* **Ken Burns toward faces.** The move aims at the centre of the analysis `focusRegion`; the faces (main faces plus room for hair and chin) must stay inside the window at both ends of the move, so they stay in frame the whole time. Zoom in, zoom out or pan, all measured in the renderer's layout space (cover or blurred-contain, see `FocusKenBurns`). When the faces fill the frame the photo stays still; for saliency regions without faces a still-too-big region falls back to the random move.
* **Videos.** Each video enters at its best analysed segment (score; +0.20 when it overlaps speech and `--no-prefer-speech` is not given), widened to whole spoken phrases. The cut is the beat-grid cell, and the in-point is centred on the segment (speech: at its start). The original sound is kept (volume 1, the music ducks under it) for speech segments and muted otherwise.
* **Chapters.** Several songs: one chapter per song, titled like the chapter captions: the main town and the dates in words from real capture dates ("Gijón · 12–14 de julio de 2026"; mtime-only dates are never used), the dominant photo tags only when neither a place nor a date is known, fallback "Parte N". A single song: the analysis' suggested chapters (day / place / theme), each placed where its first photo appears, at least 10 s apart (closer ones merge into the previous one); the first one always starts at 0.
* **Opening slide.** The film starts with a slide of its own (not an overlay on the first photo): the first selected photo heavily blurred and darkened, the town large and the date smaller in Spanish ("Gijón" / "12–15 de agosto de 2025"), with a fade-in and then a random transition into the first clip. The town is the most frequent place of the selected media with GPS, found **offline** (GeoNames `cities1000`, CC-BY 4.0, installed by `tools/export-models/setup_models.sh` into `<tools>/geonames`, or `MUNINN_GEONAMES`; photo coordinates never leave the machine). Without a clear majority: "A · B" for two towns, else the region. The date comes only from real capture dates (mtime is never shown). No place and no date: no slide. It lasts about 4.5 s and ends on a downbeat while the music already plays, so the cuts stay on the beat and the film still ends with the music; the first chapter still starts at 0. The slide is `films[].intro` in the project JSON (`enabled`, `place`, `date`, `duration`, `backdrop`, `transition`, `locked`): edit it by hand, and `"locked": true` keeps it when the director is re-run. If the GeoNames data is missing a one-line warning is printed and no town is shown.
* **Beats** come from the ONNX beat_this analysis (cached by audio hash in `<cache>/beats`); the fixed 100 BPM grid is only used with `--no-ai` or when the model is missing. `--beats` still overrides.
* Everything is deterministic: same inputs + seed give an identical project JSON.

```bash
./muninn auto --media ~/photos --music a.mp3 b.mp3 --seed 7 --style travel --target-duration 110 \
  --project out/p.json --render out/film.mp4            # analysis runs, analysis.json is written next to the project
./muninn auto ... --analysis out/analysis.json       # reuse an analysis
./muninn auto ... --no-ai                            # old behaviour: every photo, random Ken Burns
./muninn analyze ~/photos --out analysis.json --report report.html   # analysis only (what the old muninn-analysis tool did)
```

### Photo and transition times

By default the director fits everything to the music (`auto`: cuts on downbeats, transitions by style and tempo). Both can be fixed, per film and per clip:

```bash
./muninn auto ... --photo-seconds 4 --transition-seconds 1.5     # every photo ~4 s, every transition 1.5 s
./muninn auto ... --photo-seconds 4 --no-snap-to-beat            # exact 4 s, cuts not nudged to the beat
./muninn auto ... --transition-seconds 0                         # hard cuts
./muninn retime out/p.json [--photo-seconds auto|N] [--transition-seconds auto|N] [--target-duration S] [--fit-music [--fit-scope both|photos|transitions]] [--no-fit-music] --out out/p2.json
```

* `films[].timing` in the project JSON: `{ "photoSeconds": "auto" | 4, "snapToBeat": true, "transitionSeconds": "auto" | 1.2 }`. `muninn auto` writes it; a UI edits it and calls `muninn retime`.
* **Fixed photo time**: the pictures decide the film length (intro + videos + photos x seconds). Each cut is nudged to the nearest downbeat (within 0.6 s) or beat, measured against the running total so the average stays at the requested time. Music: longer than the film = trimmed on a downbeat with the usual fade-out; shorter = the playlist repeats with a crossfade (one chapter per song, not per repetition). **Precedence:** `--target-duration` wins over the length the pictures add up to: the music is cut to it and the photos that do not fit are dropped (lowest score first); with too few photos the film is shorter than the target. Videos keep their own (best-segment) length. The opening slide keeps about its own length (4.5 s, moved to a downbeat within 1 s when snapping).
* `--min-photo-seconds` only applies to `auto` (density); with a fixed time the fixed time is the density.
* **Fixed transition time** (0 = cut) applies to all transitions, clamped to half of the shorter neighbouring clip.
* **Per clip**: `"durationLocked": true` on a clip keeps its `duration` (the visible time is `duration` minus half of each adjacent transition); `"transition": { "locked": true }` keeps name, params and length (still clamped to half of the shorter neighbour). Both survive `--lock-from previous.json` and `retime`; the other clips are scaled to take the rest of the music and their cuts go back to the beat. Clip `locked` (framing) is independent.
* `--fit-music` (`films[].timing.fitToMusic`) makes the film exactly as long as its music by scaling photos and / or transitions in proportion, never videos; see «Fit to the music» in `docs/APP_API.md`.
* `muninn render` renders durations as written and warns when film and music lengths differ by more than 1 s: run `muninn retime` after editing `timing` or locks. `retime` keeps clips, order, framing and transition names; songs trimmed away by an earlier fixed run do not come back (re-run `auto`).

### Blu-ray disc

```bash
./muninn disc out/film1.project.json out/film2.project.json --title "Viajes" --out out/disc.iso [--bdmv out/BDMV]
```

Every film of every project becomes a title. Steps: render the film (GPU renderer) -> encode a **Blu-ray compliant** stream (x264 `bluray-compat`, High@4.1, closed GOP of one second, VBV 30 Mbit / 25 Mbps max, AUD, NAL-HRD; the settings of `bluray/encode_bd.sh`) plus **two AC-3 tracks** (1 = full mix with music, 2 = original sound only; track 2 only if the film has unmuted original sound) -> stills for the menus -> OpenBDAuth project JSON -> headless export to ISO -> simulator + click-through + play-through checks (the command fails with exit code 3 and lists the problems if any check fails; the ISO is kept).

* **Video format** is chosen from the project frame rate: 23.976 -> 1080p23.976, 24 -> 1080p24, 25 -> 1080i50 (25 progressive frames flagged as 50 fields, x264 `fake-interlaced`), 29.97 / 30 -> 1080i59.94 (same trick); 50 and 60 are halved (1080p50/60 does not exist on a disc). Other sizes are scaled and padded to 1920x1080.
* **Chapters** are those of the project, with the ones put inside its videos (`clip.chapterMarks`, see `APP_API.md`; a chapter at 0 is always added).
* **Menus** (English or Spanish, as the app is set; shown here in Spanish): main menu "Reproducir todo" (with several films), one entry per film, "Capítulos", "Audio" (with a second audio track). The background is a clean frame of the film (never a transition) under a gentle dark overlay, with the title text; chapter pages show a thumbnail of every chapter start (5 per row, 2 rows per page, "Anterior"/"Siguiente" chain the pages); the audio page sets the audio track (PSR1) used by the next film played.
* **"Reproducir todo"**: OpenBDAuth has no play-all that is separate from a title, so Muninn's project carries one more film, `play_all`, last and without a video, and `bluray/openbdauth/play_all.py` writes its playlist while the disc is exported (nothing in OpenBDAuth's folder is edited). The playlist has one PlayItem per film, over the same clips: every film is on the disc once, the player shows one long title and the chapter keys go from one film to the next. When the films do not have the same video format (24 and 25 frames per second, say) the title plays their playlists one after the other instead. Afterwards the disc returns to the menu; the single-film buttons start the plain titles. A single film has no "Reproducir todo". `bluray/simulate_chain.py` shows what every button plays, `btn1: pl3[00000 00003] > menu`, and `DiscBuilder.ChainProblems` checks it on every disc. Python tests: `python3 bluray/test_play_all.py`.
### Menu templates, DVD, AVCHD, labels (lot 5)

```
./muninn disc film.project.json --template viaje --animated --menu-music song.mp3 --out out/disc.iso     # Blu-ray with a moving menu
./muninn disc film.project.json --template boda --menu-title "Nuestra boda" --menu-background photo.jpg   # static, custom texts and photo
./muninn disc film.project.json other.project.json --format dvd [--dvd-system pal|ntsc] --out out/dvd.iso  # DVD-Video with the same menus
./muninn disc film.project.json --format avchd --out out/avchd.iso                                         # AVCHD, no menus
./muninn disc film.project.json --template all --preview-menus out/menus                                   # only paint the menu pages
./muninn disc-art film.project.json --template cine --case bd|dvd [--bleed] --out out/art                  # label.png/pdf, cover.png/pdf
```

Templates: `cine`, `viaje`, `familia`, `boda`, `navidad`, `minimal`, `elegante`, `verano` (`MenuThemes`). `--animated` loops 16 s of the film (cross-faded so the join is invisible) or a slow zoom of the photo behind the main menu, encoded Blu-ray compliant with the menu texts baked in, plus the song as an AC-3 loop; OpenBDAuth plays both behind the button graphics (Blu-ray 1080 only: DVD and UHD menus stay still). DVD: ffmpeg MPEG-2 + AC-3, menu stills with spumux highlights, one dvdauthor titleset (play-all is a register, no film is stored twice); needs `dvdauthor` (`sudo pacman -S dvdauthor cdrtools`, or unpack the package into `<tools>/dl/dvdauthor`, or set `MUNINN_DVDAUTHOR_DIR`). The DVD is verified by `bluray/dvd_click.py` (libdvdnav through ctypes) and the AVCHD by ffprobe. Nothing here has been tested in a physical player.

### Ultra HD Blu-ray (4K)

```bash
./muninn disc out/film1.project.json --format uhd --title "Viajes" --out out/uhd.iso [--disc-size bd25|bd50|bd66|bd100] [--uhd-max-rate 60] [--uhd-crf 17] [--x265-preset medium]
./muninn render project.json --resolution 2160p     # also: ./muninn auto ... --resolution 2160p
```

`--format uhd` renders at 3840x2160, encodes **HEVC Main 10 SDR (BT.709)** with x265 `--uhd-bd` (closed GOP of one second, VBV cap 60 Mbit/s) plus the same two AC-3 tracks, and authors an unencrypted UHD BDMV (BD-ROM version 3) with the same HDMV menus. The frame rate snaps to 23.976 / 24 / 25 / 29.97 / 50 / 59.94 progressive (no fake interlacing, no halving). The medium is the smallest of BD-25 / 50 / 66 / 100 that holds the streams; a warning is printed when the streams do not fit `--disc-size` or when a BD-R XL (66/100 GB) is needed. OpenBDAuth itself only writes version 2 / H.264; `bluray/openbdauth/uhd_patch.py` converts its menu files at run time and checks the result (versions, ffprobe of every clip). **Default stays `bd`**: the UHD menus pass the simulator, libbluray and mpv but have not been seen on a real player. Speeds on this machine: render ~21 fps, x265 `medium` ~7 fps. Details, limits and sources: `bluray/UHD.md` (Spanish). Python tests of the converters: `python3 bluray/test_uhd_patch.py`.

* **OpenBDAuth** is driven through its own JSON project (`bdauthmax-disc-graph`, schema 2, version 1.40.1 pinned: other versions give a warning). `muninn disc` applies the one-word `--demux` patch to the local OpenBDAuth copy (idempotent) so the tsMuxeR fork 4.0.0 accepts its menu clips. Tools are found through `MUNINN_TOOLS` (default `<data>/tools`: `OpenBDAuth/`, `obda-venv-lite/bin/python` with Pillow only, `tsMuxer/bin/tsMuxeR`) or `--obda`, `--python`, `--tsmuxer`. Its temporary files go to the work folder (not `/tmp`).
* **Reuse.** Encoded streams live in `--work` (default `disc-work` next to the ISO) under a key made of the film, the output settings and the media files (size and time); the next run reuses them (`--rebuild` forces, `--clean-work` deletes). Menu font: Noto Sans (`--font` or `MUNINN_FONT`).
* Nothing is verified on real hardware yet: see `bluray/EVALUATION.md`.

`--intro auto|off` (default auto), `--intro-place "<text>"`, `--intro-date "<text>"` control the opening slide (a given text replaces the automatic one, also without AI).

Text and map (lot 2): `--chapter-captions` puts a "place · date" lower third at the start of every chapter (town from the photos' GPS, offline; real capture dates), `--credits` adds the closing slide ("Fin" and the music credits from the song tags) and `--map auto|off` (default off) adds an animated travel map at the start when the photos come from places more than 30 km apart. The map is drawn offline from the bundled Natural Earth data and the GeoNames cities (see `renderer/geo/LICENSES.md`): the coordinates of your photos never leave the machine. A more detailed map from online tiles exists only as an opt-in per project (Settings in the app, `films[].map.onlineTiles`).

Useful `auto` options: `--target-duration 90` (trim songs on a downbeat), `--fps 24000/1001` (Blu-ray), `--chapter-titles`, `--lock-from previous.json` (keep locked clips/transitions), `--hw`, `--cache`.
Without AI and without `--beats` a 100 BPM 4/4 grid is used (see `src/Muninn.Core/BEAT_ANALYSIS.md`).

The renderer can also run standalone: `node renderer/bin/muninn-renderer.mjs --plan plan.json --out video.mp4 [--hw vaapi|nvenc] [--crf 18]`.
The Electron window is created with `show: false`, so nothing appears on the desktop.

### Sound and voice

Four parallel audio tracks (music, original sound of the videos, voice, sound effects) with mute, solo, volume, fades and volume curves; the music ducks under voice and video speech. Everything below is local and optional:

```bash
tools/setup-audio.sh           # Piper voices (es_ES), whisper.cpp + model, RNNoise model
tools/setup-whisper-gpu.sh     # whisper.cpp with CUDA (no root; 12-23x faster; the CPU build stays as the fallback)
tools/setup-audio-library.sh   # ~120 CC0 / CC BY sounds and songs with credits
muninn say "Aquel verano..." --out voz.wav
muninn voiceover project.json --text "Aquel verano..." --at 12.5 --clear-voice
muninn subtitles project.json --write [--burn --highlight] --srt subtitulos.srt
muninn audio project.json --out mix.mp3 --loudness online
```

In the app, the **Sonido** button opens the panel: record with the microphone (countdown, level meter, plays the film meanwhile), write a text for the voice, browse the library, create subtitles from the speech, tune the mix. Details in `docs/APP_API.md`.

### Effects, particles, 3D transitions and your own shaders (lot 6g)

In **Aspecto → Efectos de imagen** there are 46 one-click effects in five families (Color, Dibujo, Lente, Espejo, Retro) with live thumbnails of your photo and one amount slider. **Añadir → Partículas** puts snow, rain, confetti, sparks, bubbles, petals, dust motes or hearts over the film (amount, speed, size, colour; the same seed always draws the same particles, so the preview equals the export). The transition picker has a **3D** family (cube, flip, page curl, door, globe, blinds, carousel, fly-through, lid). **Importar…** takes a `.glsl` file (a gl-transitions `vec4 transition(vec2 uv)` or an image effect `vec4 effect(vec2 uv)` using `getColor(uv)`), validates it and lists it under **Mis efectos**; they live in `~/.local/share/muninn/shaders`. Review helpers: `renderer/scripts/fx-looks.mjs` + `look-sheet.mjs`, `transition-sheet.mjs`, `particle-sheet.mjs`.

### RAW, canvas shapes, search, panoramas, 8K and HDR10 (lot 6f)

Camera RAW files (CR2, NEF, ARW, DNG, ORF, RW2 and more) are photos like any other: `dcraw_emu` (LibRaw) develops each one once into a cached JPEG, the date and GPS come from the RAW itself. The film can be 16:9, 9:16, 1:1, 4:5, 4:3 or 21:9 (**Ajustes > Formato de la película**), and the named export sizes follow it. **Igualar tonos** evens out light and colour between neighbouring photos, **Copiar / Pegar los ajustes** moves the look, framing, effects and transition of one scene to many, **Fuera** became a search box (what a photo shows, a date, a place, a person; Spanish, local CLIP) and overlapping shots are offered as one panorama (OpenCV). The Export dialog has **8K** (HEVC) and **HDR10**, checked against the memory and the encoder of the machine before it starts.

Artistic style (lot 6g): the Look editor of a photo has an "Estilo artístico" section (Mosaico, Caramelo, Abstracto, Princesa de la lluvia, Puntillismo) painted with the fast neural style networks of the ONNX model zoo (BSD-3-Clause, `setup_models.sh` fetches them); the picker shows your own photo in every style, the strength is a slider, and the editor preview and the export use the same painting. Photos only.

```bash
tools/export-models/setup_models.sh            # now also fetches the CLIP text encoder (search by content)
python -m venv "$MUNINN_TOOLS/stitch-env" && "$MUNINN_TOOLS/stitch-env/bin/pip" install opencv-python-headless   # panoramas
node app/scripts/verify-lot6f-export.mjs       # real 8K / HDR10 / canvas exports checked with ffprobe
node app/scripts/review-lot6f.mjs              # UI pass with screenshots (needs the RAW and panorama samples of out/lot6f)
```

Details and limits (HDR sources are tone mapped to SDR before the HDR10 container; the UHD disc stays SDR) in `docs/APP_API.md`.

## Performance

Muninn is measured with 5,000-photo libraries and 2-hour films: see [docs/PERFORMANCE.md](PERFORMANCE.md) (Spanish) for the numbers, the benchmark scripts (`scripts/make-scale-fixtures.py`, `scripts/perf-*.sh|mjs`, `app/scripts/perf-scale.mjs`) and the remaining limits.

## Naming note

The project was called Photostory before. The old `PHOTOSTORY_*` environment variables still work as a fallback for the `MUNINN_*` ones. Some cache and data folders keep their old names so existing caches are reused: `~/.cache/photostory/analysis` and, as a fallback when the new folder does not exist, `~/.local/share/photostory/` (models, CUDA libs, GeoNames). `photostory-media` and `photostory-tools` are the maintainer's own folders and are only used by dev scripts, through `MUNINN_TOOLS`.

## Licence

Muninn is free software: you can redistribute it and/or modify it under the terms of the **GNU General Public License as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version** (`GPL-3.0-or-later`). It is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; see [LICENSE](../LICENSE) for details.

Copyright (C) 2026 Pedro Manso.

Third-party components (transitions, fonts, map data, AI models and the external programs Muninn runs, such as FFmpeg) keep their own licences: see [THIRD_PARTY_NOTICES.md](../THIRD_PARTY_NOTICES.md).
