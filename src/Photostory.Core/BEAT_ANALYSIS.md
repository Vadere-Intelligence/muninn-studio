# Beat analysis contract

One JSON file per song. `photostory auto` produces it itself with the ONNX `beat_this` analysis
(`Photostory.Analysis`, cached by audio hash); `photostory music` writes it to disk, and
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
