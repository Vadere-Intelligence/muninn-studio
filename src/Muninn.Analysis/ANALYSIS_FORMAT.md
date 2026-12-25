# Analysis output format (version 1)

JSON, UTF-8, `System.Text.Json` camelCase, nulls omitted, times in seconds unless stated. Produced by `muninn analyze` (`Muninn.Cli`, which replaced the separate `Muninn.Analysis.Tool`)
and by `LibraryAnalyzer` / `MusicAnalyzer` in `Muninn.Analysis`. DTOs: `Contract/AnalysisDocument.cs`.

## 1. `analysis.json` (one per media library)

```jsonc
{
  "version": 1,
  "generatedAt": "2026-12-01T16:33:00+00:00",
  "mediaRoot": "/abs/path/to/library",
  "stats": { "photos": 120, "videos": 3, "photosIncluded": 87, "failed": 0, "photosPerSecond": 7.4, "elapsedSeconds": 31.2,
             "device": "CUDA (ONNX Runtime GPU)", "errors": [] },
  "photos": [ PhotoEntry... ],
  "videos": [ VideoEntry... ],
  "people": [ { "id": "person1", "faceCount": 14, "photoCount": 9, "sampleFaceRef": { "mediaId": "p1a2b3c4d5e", "faceIndex": 0 } } ],
  "groups": [ { "id": "g1", "kind": "burst|duplicate", "mediaIds": ["p..", ".."], "bestId": "p..", "explanation": "Chosen x.jpg (quality 0.70): sharper (...)..." } ],
  "suggestedChapters": [ { "title": "Playa · 10/08/2025", "start": "ISO", "end": "ISO", "mediaIds": ["p..","v.."], "topTags": ["beach"], "placeId": "place1" } ]
}
```

### PhotoEntry

| Field | Meaning |
|---|---|
| `id` | `p` + first 10 hex of the content hash (suffix `-2`, `-3` for identical files) |
| `path`, `hash` | absolute path; SHA-256 of the file (cache key) |
| `width`, `height` | oriented size of the original (EXIF rotation applied) |
| `takenAt` | EXIF DateTimeOriginal (wall clock, offset from EXIF when present, else `+00:00`); falls back to file mtime (see `takenAtSource`) |
| `takenAtSource` | `exif` (real capture date), `container` (video creation_time, videos only) or `mtime` (file modification time: kept in `takenAt` for ordering only, never shown in titles or menus) |
| `gps` | `{lat, lon, alt?}` from EXIF, omitted if absent |
| `place` | `{name, region?, country?, countryName?}` nearest town from the offline GeoNames reverse geocoder (omitted without GPS or without the data; resolved when the document is built, not cached) |
| `sharpness` | 0..1. 75th percentile tile of the Laplacian variance at a fixed 768 px long side, noise floor subtracted, log scaled. `< 0.30` is "blurry" |
| `sharpnessRaw` | the raw variance behind it |
| `exposure` | `{score 0..1, meanLuma 0..255, clippedDark, clippedBright}` (fractions of pixels <= 8 / >= 247). `score < 0.20` is rejected |
| `noise` | 0 (clean) .. 1 (very noisy); Immerkaer estimate on the smoothest 10 % of 16x16 blocks, sigma/6 |
| `aesthetic` | LAION predictor on the CLIP ViT-L/14 embedding, ~3..8 (higher is better) |
| `quality` | composite 0..1: `0.30 sharp + 0.35 clamp((aes-3.5)/3.5) + 0.20 exposure + 0.15 (1-noise)` |
| `tags[]` | `{label, labelEs, score}` CLIP zero-shot (softmax over the label list in `clip_tags.json`), top 5 with score >= 0.05 |
| `faces[]` | `{box:{x,y,w,h} normalised 0..1, score, personId?, eyesClosed, eyeOpenness 0..1, cutOff}` |
| `focusRegion` | `{x,y,w,h, source}` normalised; where Ken Burns should aim. `source`: `faces` (union of the main faces plus margin for hair/chin/shoulders), `saliency` (frequency-tuned saliency centroid/spread) or `center` |
| `duplicateGroupId` | id into `groups[]` when the photo has near-duplicates / belongs to a burst |
| `isBestInGroup` | false for the rejected members of a group |
| `include` | the proposal: false when excluded (see `reasons`) |
| `reasons[]` | human readable: `excluded: blurry (...)`, `excluded: burst of IMG_1.jpg (g3), lower score`, `excluded: looks like screenshot (0.81)`, `best of 5 similar photos (g2)`, `warning: ...` |
| `placeId` | `placeN`, GPS cluster (DBSCAN, 3 km) when the photo has GPS |

Exclusion rules (in `Selection.Decide`): screenshot/document/meme/blank tag >= 0.45; sharpness < 0.30; exposure score < 0.20; non-best member of a group.
The best of a group maximises `quality` + people terms (more faces up to 4: +0.10 max, closed eyes: -0.30 x fraction, cut-off faces: -0.15 x fraction)
+ a small resolution bonus (original beats a chat-app resize).
`eyesClosed` is a landmark-based **heuristic** (contrast of the eye patch on the aligned face; sunglasses and tiny/low-confidence faces are never flagged).

### VideoEntry

`{ id ("v"-less: first 12 hex of the hash), path, hash, width, height, duration, fps, takenAt?, takenAtSource ("container"|"mtime"), gps?, shots[{start,end}], segments[], hasSpeech[{start,end}], meanAesthetic, facesSeen, tags[] }`

* `shots`: cuts found by 16-bin RGB histogram difference at 10 fps (min shot 1 s).
* `segments[]`: **one best window (up to 5 s) per shot, ordered by `score` descending** (the first is the best moment of the video). `{start,end,score 0..1,reasons[]}`.
  Score = per-sample (2 fps) `0.35 aesthetic + 0.25 sharpness + 0.15 exposure + 0.15 good face`, reduced by up to 50 % for camera shake
  (jerk of the global motion at 10 fps), plus 0.10 for audio energy and 0.10 for speech overlap. Reasons: `sharp`, `faces visible`, `stable|slight shake|shaky`, `good aesthetic`, `speech`, `lively audio`, `soft focus`.
* `hasSpeech`: Silero VAD ranges (seconds); the director ducks the music there.

## 2. Beat analysis, one file per song (`<name>.beats.json`)

```json
{ "version": 1, "file": "/abs/song.mp3", "duration": 123.456, "bpm": 96.0,
  "beats": [0.52, 1.14], "downbeats": [0.52, 3.02],
  "energy": [ { "t": 0.0, "v": 0.31 }, { "t": 0.5, "v": 0.38 } ] }
```

* `beats`/`downbeats`: seconds, from beat_this (`final0`, ONNX) with its "minimal" post-processor (no DBN). Downbeats are a subset of beats.
* `bpm`: 60 / mean of the beat intervals within 15 % of the median interval.
* `energy`: RMS per 0.5 s window, `t` = window start, normalised so the 98th percentile is 1.0 (clipped to 0..1).

## 3. Cache

`~/.cache/photostory/analysis/<sha256>.photo.json` / `.video.json` (or `--cache-dir`). Photo files hold the raw measurements, CLIP embedding, hashes and face
embeddings, so duplicate groups, people clusters, tags, selection and chapters are always recomputed from the cache without re-running any model.
`<sha256>.framing.json` is the same without CLIP (no embedding, aesthetic score or tags): what a photo added by hand gets, until something needs the rest.
A video over 64 MB is not read whole: its name in the cache is the SHA-256 of its size and sixteen blocks of 1 MB spread over the file (`AnalysisCache.HashVideo`).
`AnalysisCache.Schema` is bumped whenever a measurement changes; stale entries are ignored. `--no-cache` forces recomputation.

## 4. Commands (`muninn`)

```
muninn analyze <mediaDir> --out analysis.json [--gpu|--cpu] [--no-cache] [--cache-dir D] [--no-video] [--report report.html] [--music-dir dir] [--face-sim 0.45]
muninn music <file...> --out-dir <dir> [--gpu|--cpu]
muninn report analysis.json --html report.html [--music-dir dir]
muninn parity reference.json <audio...>      # beat_this C# vs Python
muninn device
muninn auto ...                              # runs the analysis itself (cached), or reuses one with --analysis analysis.json
```

The old `gputest` and `faces` debug commands of the separate tool were dropped.

Beat analysis of songs used by `muninn auto` is cached in `<cache>/beats/<sha256 of the audio>.v1.beats.json`.
