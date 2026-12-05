# Security policy

## Supported versions

Muninn is at its first release. Security fixes go into the latest release only.

| Version | Supported |
|---|---|
| 1.0.x | Yes |
| Older | No |

## Reporting a vulnerability

Please **do not open a public issue** for a security problem.

Report it privately through GitHub: on the repository page open **Security**, then **Report a vulnerability** (private vulnerability reporting). If that is not available to you, write to the maintainer, Pedro Manso, at <pedromanso@vadere.ai> with the subject «Muninn security».

Include what you found, the version and operating system, the steps to reproduce it and what you think it allows. Do not include other people's personal data. If the report has proof-of-concept files, say so and wait for a reply before sending them.

You can expect an acknowledgement within a week. This is a small project, so fixes are made on a best-effort basis; we will tell you what we plan to do and, when it is fixed, credit you in the release notes if you wish.

## What is in scope

- The desktop app and the engine it runs: reading media files (photos, videos, audio, RAW), project files, the local server the app talks to over standard input and output, file paths and the commands Muninn runs on your behalf.
- The installers and the scripts in `tools/` and `scripts/`.

## What is out of scope

- Vulnerabilities in third-party programs Muninn runs (FFmpeg, tsMuxeR, OpenBDAuth, dvdauthor, whisper.cpp, Piper, PyTorch and the optional packs): report those to their own projects. Do tell us if Muninn uses one in an unsafe way.
- Problems that need the attacker to already control your computer or your account.
- The unsigned state of the installers. It is known and documented.

## Good to know

- Muninn works offline. Its only optional network use is downloading OpenStreetMap tiles when you switch detailed maps on, the AI models you choose to download in Settings (only the files listed in the app, each checked against a pinned SHA-256 before it is used), and the setup scripts you run yourself. The installer builds check the SHA-256 sum of every download (`scripts/win-deps.json`, `scripts/mac-bundle.json`, `scripts/shared-deps.json`; Pillow with `pip --require-hashes`). Of the setup scripts, `tools/setup-audio.sh` and `tools/setup-whisper-gpu.sh` check a pinned SHA-256 sum for every file they download, and `tools/export-models/setup_models.sh` does so for every model and source file it downloads, except the GeoNames place data, which is a live dataset; the Python packages it installs with `uv` (the export environment, the `gfpgan` package and the NVIDIA runtime libraries) are not pinned by hash. `tools/setup-audio-library.sh` does not check hashes: it builds the sound library from live catalogues and public preview files, so there is no fixed file to pin; each item is kept only if its licence can be confirmed when you run it.
- Media files are untrusted input. They are parsed by ffmpeg, LibRaw, libheif and the image and ONNX libraries, so keep your system and those libraries up to date.
