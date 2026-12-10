# Beat analysis contract

One JSON file per song. `muninn auto` produces it itself with the ONNX `beat_this` analysis
(`Muninn.Analysis`, cached by audio hash); `muninn music` writes it to disk, and
`--beats <json>...` (matched to `--music` files by position) overrides the automatic analysis.

```json
{
  "version": 1,
  "file": "song.mp3",
  "duration": 183.4,
  "bpm": 118.5,
  "beats": [0.41, 0.92, 1.42],
  "downbeats": [0.41, 2.44],
  "energy": [{ "t": 0.0, "v": 0.12 }, { "t": 0.5, "v": 0.2 }]
}
```

| Field | Type | Notes |
|---|---|---|
| `version` | int | Always `1`. |
| `file` | string | Informational (the song the analysis belongs to). |
| `duration` | number | Seconds. |
| `bpm` | number | Global tempo, > 0. Used to scale transition durations and shot lengths. |
| `beats` | number[] | Beat times in seconds, ascending, at least two. |
| `downbeats` | number[] | Bar starts in seconds (subset of `beats`). Optional: if empty, every 4th beat is used. |
| `energy` | `{t, v}[]` | Optional loudness/energy curve, `v` in 0..1. Reserved for the director (not used for cutting yet). |

Times are relative to the start of the audio file.

## Fallback

Only when the AI is switched off (`--no-ai`) or the beat model is missing, and no `--beats` file is given,
the director uses a constant grid: **100 BPM, 4/4**,
first downbeat at 0 s (`BeatAnalysis.Fallback`). Cuts still land on that grid, but
not on the real music beats.

## How the director uses it

* Cuts land on downbeats (every bar). When there are more items than bars it refines
  to every 2 beats, then every beat.
* Photos stay 1-2 bars at fast tempo (>= 130 BPM) up to 2-4 bars at slow tempo (< 100 BPM).
* Transition length is a multiple of the beat length (`60 / bpm`).

## Song structure (optional, «Seguir la estructura de la canción»)

When a film asks for it (`films[].followSongStructure`, `muninn auto --follow-song-structure`) each song also gets a structure,
`SongStructureAnalyzer` in `Muninn.Core/Beats`, built on the beat analysis above. No model, nothing from the network; ffmpeg decodes the audio
(22.05 kHz, at most the first 20 minutes) and the result is cached by audio hash and a fingerprint of the downbeats.

```json
{ "version": 1, "duration": 96, "sections": [
  { "start": 0, "end": 16, "energy": 0.1, "label": "intro", "group": 0 },
  { "start": 16, "end": 32, "energy": 0.4, "label": "verse", "group": 1 },
  { "start": 32, "end": 48, "energy": 0.9, "label": "chorus", "group": 2 } ] }
```

How it works:

1. The song is cut into bars at the downbeats (a regular grid at the song's tempo when there are fewer than three downbeats).
2. Every bar gets loudness, spectral centroid, eight band energies and a chroma vector (a 2048-point FFT, hop 1024).
3. A bar-to-bar self-similarity matrix (Gaussian of the distance between the standardised feature vectors) gives a Foote checkerboard novelty curve;
   the step in loudness (mean energy of the next four bars minus the previous four) is added to it.
4. Section boundaries are the peaks of that curve (local maximum within two bars, above mean + half a standard deviation, at least 0.25), strongest first, at
   least four bars apart and from both ends. A section longer than 20 bars is split at its strongest remaining peak (novelty at least 0.12, 8 bars from both ends), because real tracks are mastered flat and only the harmony changes. So a boundary is always a downbeat and a section is at least four bars. Fewer than eight bars = one section.
5. `energy` is 0..1 relative to the song itself (5th to 95th percentile of the bar loudness, 80 %, and brightness, 20 %); a song whose loudness varies by
   less than 2.5 dB gets 0.5 everywhere.
6. Sections whose bars match one by one from their start (mean similarity at least 0.72, energies within 0.3, lengths within 2.5x) share a `group`.
   The repeated group with the highest mean energy (above 0.55) is the `chorus` (its energy is at least 0.8); the first section is the `intro` (only when it is at most 45 % of the song) when it is
   calmer than 0.6 or than the next one, the last is the `outro` when it is below 0.5 or calmer than the one before, a section that is not repeated between
   two choruses is a `bridge`, the rest are `verse`.

Limits: it measures loudness and timbre, not melody or lyrics, so a song that builds slowly gets few sections and a quiet chorus is not found; a chorus that is
not repeated is only a loud verse (its `energy` is still high, which is what the director uses); sections in a song with a weak or wrong beat analysis (or the fixed
100 BPM grid) are cut on the wrong bars; the beat analysis of a song with a changing tempo gives drifting bars; with a trimmed song start (`song.in`) the sections are
not shifted. The labels are a guess to show the person and to pick the chorus; the director follows `energy` and the boundaries.

