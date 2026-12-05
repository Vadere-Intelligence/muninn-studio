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

- Muninn works offline. Its only optional network use is downloading OpenStreetMap tiles when you switch detailed maps on, and the setup scripts you run yourself, which download models and tools with checked SHA-256 sums.
- Media files are untrusted input. They are parsed by ffmpeg, LibRaw, libheif and the image and ONNX libraries, so keep your system and those libraries up to date.
