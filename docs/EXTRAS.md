# Optional extras that are installed by hand

Muninn downloads its AI models and (once the `library-1` package is published) the sound library with a button. A few extras cannot be
downloaded by the app yet, and this page says how to install them. Everything goes into the **tools folder** of Muninn, the same one the app reads:

| System | Tools folder |
|---|---|
| Linux | `~/.local/share/muninn/tools` (or `$XDG_DATA_HOME/muninn/tools`) |
| macOS | `~/Library/Application Support/Muninn/tools` |
| Windows | `%LOCALAPPDATA%\Muninn\tools` |

The scripts live in this repository. Get them once:

```sh
git clone --depth 1 https://github.com/Vadere-Intelligence/muninn-studio.git
cd muninn-studio
```

Every script downloads pinned versions, checks each file against its SHA-256 (except GeoNames, which has no fixed file: see below) and can be run again safely. Restart Muninn afterwards (or open
«Comprobar el equipo» again): it finds the extras by itself.

## Voice-over (Piper) and automatic subtitles (Whisper)

Linux x86_64 only for now: on Windows and macOS the app says they are not available yet. Needs `curl`, `tar`, `cmake` and a C++ compiler (`sudo pacman -S base-devel cmake` on Arch, `sudo apt install build-essential cmake` on Debian/Ubuntu).

```sh
bash tools/setup-audio.sh                     # Piper with two Spanish voices, whisper.cpp with the "small" model, RNNoise
WHISPER_MODEL=medium bash tools/setup-audio.sh # adds the better (slower) subtitle model
bash tools/setup-whisper-gpu.sh               # optional: whisper.cpp built for an NVIDIA GPU
```

Why there is no button yet: whisper.cpp publishes no Linux program, so it is compiled on the computer; Piper's program comes as a `tar.gz` with
its own libraries for each system. Both are planned for a later version.

## Place names offline (GeoNames)

Used to write the name of the town on the cover. Data © GeoNames, CC BY 4.0. Photo coordinates never leave the computer.

```sh
bash tools/export-models/setup_models.sh   # also fetches the AI models; the GeoNames step is number 6
```

Or by hand: download `cities1000.zip`, `admin1CodesASCII.txt` and `countryInfo.txt` from <https://download.geonames.org/export/dump/>
into `<tools folder>/geonames` and unzip `cities1000.txt` there.

Why there is no button yet: GeoNames publishes a new dump every day, so there is no fixed file whose SHA-256 the app could check. The plan is to
publish a fixed copy as a release asset of this repository, like the sound library.

## Removing objects from a video (non-commercial use only)

About 3 GB, licence S-Lab 1.0 (non-commercial use only): it is never bundled with Muninn. Needs `curl`, `tar` and Python 3.10–3.12 (or `uv`).

```sh
bash tools/video-erase/setup.sh
```

See [VIDEO_ERASE.md](VIDEO_ERASE.md) for what it installs and how to use it on Windows and macOS.

## Sound library (until the button works)

```sh
bash tools/setup-audio-library.sh
```
