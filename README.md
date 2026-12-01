# Photostory

Personal app to turn photos, videos and music into a film — with random transitions, beat-synced cuts, AI-assisted editing, multiple audio tracks and Blu-ray discs with menus.

Status: phase 0 (CLI prototype). See [docs/PLAN.md](docs/PLAN.md) (Spanish).

## Layout

| Path | What |
|---|---|
| `src/Photostory.Core` | .NET 10 library: project model (JSON), director (auto-montage), beat analysis contract, timeline resolver / render plan, media probing, input normalisation, audio mix, mux + chapters |
| `src/Photostory.Cli` | `photostory` command (`auto`, `render`, `transitions`) |
| `tests/Photostory.Core.Tests` | xUnit tests |
| `renderer/` | TypeScript (npm workspace): WebGL2 renderer + headless Electron exporter. Consumes the render plan JSON, contains no montage logic |
| `bluray/` | Blu-ray authoring experiments (separate task) |
| `scripts/make-fixtures.py` | synthetic photos/videos/songs for tests (written to `fixtures/`, gitignored) |

Flow of `photostory render`: normalise inputs (ffmpeg) → write `<out>/work/<film>/<film>.plan.json` → Electron renders frames with WebGL2 and pipes raw RGBA to an ffmpeg encoder → ffmpeg mixes the audio (acrossfade, ducking, EBU R128 -16 LUFS) → mux with chapters → `film.mp4` + `film.chapters.json`.

## Requirements

* Linux with `ffmpeg`/`ffprobe` (libx264, zscale/tonemap, sidechaincompress, loudnorm) and `heif-convert` (libheif) for HEIC.
* .NET SDK 10.
* Node.js 24+ and npm. If there is no system npm, use the local one:

  ```bash
  export PATH=/home/drheavymetal/projects/photostory-tools/node/bin:$PATH
  ```

## Install and build

```bash
export PATH=/home/drheavymetal/projects/photostory-tools/node/bin:$PATH   # only if npm is not installed system-wide
npm install            # installs Electron, esbuild, vitest, gl-transitions in the root workspace
npm run build          # renderer bundle (renderer/dist) + dotnet build -c Release
npm test               # vitest (renderer) + xUnit (core)
```

`npm run build -w renderer` also regenerates the transition library from `gl-transitions` (`renderer/src/transitions.generated.ts` and `src/Photostory.Core/Data/transitions.json`).

## Run

```bash
python3 scripts/make-fixtures.py fixtures            # optional test media

./photostory auto --media fixtures \
  --music fixtures/music/song_a_120bpm.mp3 fixtures/music/song_b_96bpm.mp3 \
  --beats fixtures/music/song_a_120bpm.beats.json fixtures/music/song_b_96bpm.beats.json \
  --seed 7 --style travel --project out/project.json --render out/film.mp4

./photostory render out/project.json --out out/film.mp4 [--hw vaapi|nvenc]
./photostory render out/project.json --preview-frames 12      # PNGs in out/review/
./photostory transitions [--excluded]
```

Useful `auto` options: `--target-duration 90` (trim songs on a downbeat), `--fps 24000/1001` (Blu-ray), `--chapter-titles`, `--lock-from previous.json` (keep locked clips/transitions), `--hw`, `--cache`.
Without `--beats` a 100 BPM 4/4 grid is used (see `src/Photostory.Core/BEAT_ANALYSIS.md`).

The renderer can also run standalone: `node renderer/bin/photostory-renderer.mjs --plan plan.json --out video.mp4 [--hw vaapi|nvenc] [--crf 18]`.
The Electron window is created with `show: false`, so nothing appears on the desktop.
