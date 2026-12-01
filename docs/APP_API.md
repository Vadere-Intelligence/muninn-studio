# App API: `muninn-server` (JSON-RPC 2.0 over stdio)

The desktop app (`app/`, Electron) starts `src/Muninn.Server` (`muninn-server.dll`) as a child process and talks to it with **JSON-RPC 2.0, one JSON message per line** on stdin/stdout. stdout carries only protocol lines; everything else goes to stderr. The server calls the same libraries as the CLI (`Muninn.Core`, `Muninn.Analysis`) and never shells out to `./muninn`. It is stateless: the client holds the project and sends it with every call.

* Property names are camelCase and enums kebab-case, exactly like the project JSON (`ProjectJson`).
* Requests run concurrently. Notifications from the server have no `id`.
* Cache folder: `--cache <dir>` (or `MUNINN_APP_CACHE`), default `~/.cache/muninn/app`. Thumbnails, proxies and the preview audio live there; the app serves only that folder to the UI.

## Errors

| Code | Meaning |
|---|---|
| -32700 | Parse error (the line is not JSON) |
| -32600 | Invalid request (no `method`) |
| -32601 | Unknown method |
| -32602 | Invalid or missing params (also: folder or file does not exist, unknown resolution) |
| -32000 | Application error (the message says what failed) |
| -32800 | Cancelled (see `$/cancel`) |

## Notifications (server to client)

* `progress`: `{ requestId, task: "analysis" | "preview" | "render", stage, done, total, current?, fps? }`. `requestId` is the `id` of the request it belongs to (as text).
  * `analysis` stages, in order: `probing`, `hashing`, `photos`, `people`, `duplicates`, `videos`, `places`, `music`, `directing`.
  * `preview` stages: `proxies` (one step per clip), `audio`.
  * `render` stages: `preparing` (normalised inputs), `rendering` (`done`/`total` frames and `fps`), `done`.
* `log`: `{ requestId, line }`, free text.

## Client to server notifications

* `$/cancel` `{ id }`: cancels the request in flight with that id. Its reply is the error -32800.

## Methods

| Method | Params | Result |
|---|---|---|
| `server.info` | none | `{ version, cacheDir, methods[] }` |
| `project.new` | `{ mediaFolder, songs[], style?, seed?, timing?, intro?, name?, resolution?, useAi? }` | `{ project, plan }` |
| `project.open` | `{ path }` | `{ project, plan }` |
| `project.save` | `{ path, project }` | `{ path }` |
| `project.retime` | `{ project, timing?, targetDuration?, useAi? }` | `{ project, plan }` |
| `preview.prepare` | `{ project, width? }` (default 960) | `{ plan, audio, thumbnails }` |
| `media.list` | `{ folder }` | `{ photos[], videos[] }` |
| `media.thumbnail` | `{ path, size?, at? }` (240 px) | `{ path }` (cached JPEG) |
| `render.start` | `{ project, out, resolution?, hw?, crf? }` | `{ videoPath, chaptersPath, seconds, fps }` |
| `render.cancel` | none | `{ cancelled }` |

* `project.new` runs the whole `muninn auto` pipeline (probing, local AI analysis, beat analysis, director) with `progress` notifications. `style` is `soft | travel | energetic`, `timing` is the `films[].timing` block, `intro` is `auto | off`. `plan` is the render plan at the project's own size pointing at the **original** files (cheap to compute; useful for the timeline).
* `project.retime` re-fits photo and transition times to the music (same as `muninn retime`) without running the director again.
* `preview.prepare` builds what the editor plays in real time: `plan` is the same plan at preview size, with small proxies as assets (JPEG for photos, short-GOP H.264 for videos), `audio` is the mixed film audio (WAV, same `AudioMixer` as the export), `thumbnails` maps clip id to a 240 px JPEG. Everything is cached, so opening a project again is fast.
* `render.start` renders the film to MP4 (+ `.chapters.json`) with the export path of the CLI. `resolution` is `720p | 1080p | 2160p | WxH`, `hw` is `nvenc | vaapi | null`. One render at a time; `render.cancel` (or `$/cancel`) stops it.
* The render plan JSON is documented by `RenderPlan.cs` and `renderer/src/plan.ts`.
