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
  * `disc` stages: `render` (`done`/`total` frames, `fps`), `encode`, `menus`, `authoring`, `verify`, `done`. Extra fields: `current` (film name), `film` (1-based index) and `films` (count). `encode`, `authoring` and `verify` have no measurable progress (`total` 0).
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
| `project.retime` | `{ project, timing?, targetDuration?, useAi?, includePlan? }` | `{ project, plan? }` |
| `preview.prepare` | `{ project, width?, deferAudio? }` (default 960) | `{ plan, audio, audioPending, thumbnails, photosPending, photosCount }` |
| `preview.audio` | `{ path }` (the `audioPending` of a deferred prepare) | `{ audio }` |
| `preview.photos` | `{ token }` (the `photosPending` of a prepare) | `{ done, failed }` (waits for the background processing of restored / colourised photos) |
| `media.list` | `{ folder }` | `{ photos[], videos[] }` |
| `media.thumbnail` | `{ path, size?, at? }` (240 px) | `{ path }` (cached JPEG) |
| `render.start` | `{ project, out, resolution?, hw?, crf?, codec?, fps?, loudness?, format? }` | `{ videoPath, chaptersPath, seconds, fps }` |
| `export.formats` | none | `{ formats: [{ id, label, extension, hint, available }] }` |
| `render.cancel` | none | `{ cancelled }` |
| `media.songs` | `{ files[] }` | `{ songs: [{ file, title, artist \| null, duration }] }` |
| `media.waveform` | `{ file, buckets? }` (400, 8..4000) | `{ peaks[], duration }` |
| `media.info` | `{ path }` | `{ kind: "photo" \| "video" \| "audio", width, height, duration }` |
| `transition.list` | none | `{ transitions: [{ name, labelEs, family, tags[], weights: { soft, travel, energetic }, banned }] }` |
| `project.update` | `{ project, durations?, shuffleTransitions?, style?, useAi?, includePlan? }` | `{ project, plan? }` |
| `project.excluded` | `{ project }` | `{ items: [{ source, kind, reasonCodes[], reasons[], duplicateOf?, capturedAt? }] }` |
| `project.addMedia` | `{ project, sources[], useAi? }` | `{ project, plan }` |
| `disc.estimate` | `{ films: [{ project? \| path? }], format? }` (`bd` default, `uhd`, `dvd`, `avchd`) | `{ films: [{ name, seconds, bytes }], bytes, media: { key, name, usableBytes } \| null, fits, warnings[] }` |
| `disc.start` | `{ films: [{ project? \| path? }], out, title?, format?, hw?, menu?, dvdSystem? }` (`format`: `bd`, `uhd`, `dvd`, `avchd`) | `{ isoPath, bytes, menuMotion, media: { key, name } \| null, warnings[], problems[], seconds }` |
| `disc.themes` | none | `{ themes: [{ id, name, description, layout, font, backdrop, decor, thumbs, shape, light, colors: { text, muted, accent, highlight, top, bottom } }] }` |
| `disc.menuPreview` | `{ films: [{ project? \| path? }], title?, menu? }` | `{ theme, pages: [{ id, name, png, shape, animated, defaultButton, buttons: [{ id, label, role, x, y, w, h, target, filmId, contentRef, up, down, left, right }] }], problems[] }` |
| `disc.artwork` | `{ project, outDir, what?, template?, title?, subtitle?, case?, bleed? }` | `{ files[] }` |
| `export.extra` | `{ kind, out, project? \| source?, start?, seconds?, width?, fps?, perSecond?, format? }` | `{ path, bytes, files }` |
| `export.frame` | `{ project, at, out }` | `{ path }` |
| `disc.cancel` | none | `{ cancelled }` |
| `burn.devices` | none | `{ tool, tools: { growisofs, xorriso, cdrecord }, installHint, dryRun, drives: [{ path, name, writesBluRay, media: { kind, state, capacityBytes, capacityIsNominal, blank, rewritable } \| null }] }` |
| `burn.start` | `{ iso, device, speed?, verify?, dryRun? }` | `{ dryRun, verified, seconds, tool }` |
| `burn.cancel` | none | `{ cancelled }` |
| `text.templates` | none | `{ templates: [{ id, name, group, kind, text, duration, item }], groups[] }`: the text styles (Spanish names and groups); `item` is the partial look |
| `text.create` | `{ templateId, text? }` | `{ item }`: a `TextItem` built from a template (the same code the automatic captions use) |
| `project.autoText` | `{ project, useAi? }` | `{ project, plan }`: fills in missing places, applies the map, chapter-caption and credits switches of the film and fits the film to the music again |
| `map.suggest` | `{ project }` | `{ suggestion: MapSpec \| null, stops[], spreadKm, project }`: a map is suggested when there are at least two stops more than 30 km apart |
| `map.stops` | `{ project, clipIds? }` | `{ stops[], project }`: the places of the film (or of those clips) as map stops, in travel order |
| `gpx.import` | `{ project, path }` | `{ project, plan, summary: { name, points, km, hasTimes, placed, timed } }`: reads a GPX, stores it simplified in `films[].map.track`, places photos without GPS by capture time and refreshes the map |
| `gpx.clear` | `{ project }` | `{ project, plan }` |
| `miniMap.set` | `{ project, clipIds?, corner? }` | `{ project, plan }`: corner inset (`tl tr bl br`) on the clips, null `corner` takes it off |
| `theme.list` | none | `{ themes[] }`: id, Spanish name, blurb, style, swatch, font, what each sets and `menuTemplate` (the disc menu template the Blu-ray / DVD export starts with: viaje→viaje, boda→boda, navidad→navidad, familia→familia, elegante→elegante, retro→cine, cumpleanos→verano, aventura→viaje) |
| `blur.faces` | `{ project, clipId, style?, strength? }` | `{ items[], faces }`: finds the faces of a video scene (YuNet, 5 fps, 800 px frames, at most 60 s, cached by file and stretch in `video-faces/`) and returns one blur overlay per person, each with its `track` |
| `theme.apply` | `{ project, themeId, useAi? }` | `{ project, plan }` (`project.update` also takes `theme`, `none` clears) |
| `look.auto` | `{ source }` | `{ look }` (suggested adjustments of one photo) |
| `look.autoAll` | `{ project, clipIds? }` | `{ project, plan }` (Auto applied to every photo or the listed clips) |
| `look.importLut` | `{ path }` | `{ path, name, size }` (validates a `.cube`) |
| `look.faces` | `{ source }` | `{ available, faces, eyes: [{ x, y, r, red }], spots: [{ x, y, r }] }` (faces and eyes of one photo in the upright picture, 0..1, `r` = spot radius as a fraction of the height; `spots` are the eyes whose pupil looks red, ready for `look.redEye`; cached per file version) |
| `look.restoreInfo` | `{}` | `{ faces, upscale, colorize }` (which models are installed) |
| `look.restorePreview` | `{ source, mode: "faces" \| "old" \| "off", amount?, colorize?, colorizeAmount? }` | `{ before, after, faces, seconds }` (two JPEGs in the app cache, the second is the photo restored as the export would do it, then colourised when `colorize` is true; `off` is only valid together with `colorize`; cached by file, mode, amounts and colour settings) |
| `look.colorInfo` | `{ source }` | `{ available, info: { kind: "color" \| "gray" \| "tinted", suggest, meanChroma } }` (is the photo black and white or toned, so "Colorear" is offered; cached per file version) |
| `look.upscaleInfo` | `{ project }` | `{ available, items: [{ clipId, width, height, scale }] }` (photos too small for the frame) |
| `system.check` | none | `{ ok, items: [{ id, label, required, ok, detail, hint }] }` |

* `project.new` runs the whole `muninn auto` pipeline (probing, local AI analysis, beat analysis, director) with `progress` notifications. `style` is `soft | travel | energetic`, `timing` is the `films[].timing` block, `intro` is `auto | off`. `plan` is the render plan at the project's own size pointing at the **original** files (cheap to compute; useful for the timeline).
* `project.update` and `project.retime` leave the render plan out of the reply when `includePlan` is `false` (default `true`): the editor takes its plan from `preview.prepare`, so for a film of 1,600 scenes this saves about 0.7 MB per edit.
* `project.retime` re-fits photo and transition times to the music (same as `muninn retime`) without running the director again.
* `preview.prepare` builds what the editor plays in real time: `plan` is the same plan at preview size, with small proxies as assets (JPEG for photos, short-GOP H.264 for videos), `audio` is the mixed film audio (WAV, same `AudioMixer` as the export), `thumbnails` maps clip id to a 240 px JPEG. Everything is cached, so opening a project again is fast.
* `preview.prepare` with `deferAudio: true` returns as soon as the picture is ready. When the mix is not cached yet, `audio` is null and `audioPending` is the path it will have: the server builds it in the background (one mix at a time, a newer one replaces an older one) and `preview.audio` waits for it. The app keeps playing the previous mix meanwhile ("Actualizando música…"). Without `deferAudio` the call waits for the mix as before. Video proxies are reused when a clip only changes length.
* `render.start` renders the film to MP4 (+ `.chapters.json`) with the export path of the CLI. `resolution` is `720p | 1080p | 2160p | WxH` (a different shape, e.g. `1080x1920`, reframes every photo's fit and face-aware Ken Burns for that frame; analysis is cached), `codec` is `h264 | hevc`, `fps` overrides the project's frame rate, `loudness` is `file` (-16 LUFS) or `online` (-14 LUFS), `hw` is `auto | nvenc | vaapi | null`: `auto` uses a hardware encoder only if a one-frame test encode works and goes back to the CPU if it fails mid-render. The soundtrack uses two-pass EBU R128 (measure, then apply with the measured values). One render at a time; `render.cancel` (or `$/cancel`) stops it.
* `render.start` `format` picks the container (default `mp4`): `mkv` and `mov` keep the H.264 / HEVC picture as it is; `prores` (MOV, ProRes 422 HQ, 10-bit 4:2:2, PCM sound: for editing), `webm` (VP9), `webm-av1` (AV1, SVT-AV1), `mpeg2` (`.mpg`, 12 Mb/s, MP2 sound), `avi` (Xvid, or ffmpeg's MPEG-4 when libxvid is missing; MP3 sound) and `avi-mjpeg` re-encode it in the last step (the renderer's picture is the source, so the quality never goes above the chosen `crf`). The soft subtitle track goes into `mp4`, `mkv` (`srt`), `mov`, `prores` (`mov_text`) and `webm` (`webvtt`); `mpeg2` and `avi` keep only the `.srt` next to the file and have no chapters. The file extension is the caller's: the muxer is forced with `-f`. `export.formats` says which formats this ffmpeg can encode (`available`); asking for one that it cannot is an error. The app shows the list under "Personalizado" and asks for the matching extension in the save dialog.
* The render plan JSON is documented by `RenderPlan.cs` and `renderer/src/plan.ts`.

## Editing (step 2)

The client edits the project JSON directly (order of `tracks.visual`, removed clips, transition name / `duration` / `locked`, `kenBurns` rectangles, video `in` and `volume`, intro text and `enabled`, the `songs` list of the music track, project and film `name`, `timing`) and then asks the server to put it back in order.

* `media.songs`: title and artist come from the tags (ID3, Vorbis comments, MP4 atoms); without a title the cleaned file name is used. `duration` is the full length in seconds.
* `media.waveform`: `peaks` are `buckets` values in 0..1 (the loudest slice is 1) of a mono 8 kHz decode; `duration` is the full file length. Cached by file size and date.
* `media.info`: `duration` is 0 for photos; for videos it is the source length (use it for trim handles). Width and height are the display size after rotation (0 for audio).
* `transition.list`: the whole catalogue with the weight each style gives it (`banned` when all three are 0).
* `project.update` normalises and re-fits the project (same retiming as `project.retime`, no analysis):
  * `durations`: `{ [clipId]: seconds | null }`, **visible** seconds of the clip; sets `durationLocked` and the clip `duration` (visible plus half of each neighbouring transition). `null` unlocks.
  * Every clip but the last gets a transition (a missing one is picked with the style weights, never the same as its neighbour); the last one gets none. Locked transitions are kept.
  * `shuffleTransitions` (seed) re-picks all unlocked transitions; `style` changes `project.style` and re-picks the unlocked ones.
  * The intro backdrop becomes the first photo. Music songs with `duration` 0 play in full (the server probes them). Durations, music, chapters, titles and fades follow the new order and the music (automatic mode) or the new pictures (fixed photo time).
  * A film without clips fails with -32602 (`La película no tiene escenas.`).
* `project.excluded`: `reasons` are plain Spanish, `reasonCodes` stable ids (`blurry`, `dark`, `bright`, `exposure`, `screenshot`, `document`, `meme`, `blank`, `duplicate`, `burst`, `low-score`, `other`). `duplicateOf` is the source of the photo that was kept instead. `capturedAt` is ISO 8601 (EXIF or file date).
* `project.addMedia`: probes the files, builds clips like the director does (note "Añadida por ti" in `why`; photos go through the face / saliency analysis, cached by file hash, so they get the same smart Ken Burns; videos keep their original sound, ducked, and the film gets its "original" audio track if it had none), inserts them by capture date, removes them from `excluded` and normalises like `project.update`. Sources that are already in the film are ignored.
* `disc.estimate` / `disc.start` expand every film of every project given (a project object or a project file path). Sizes assume 15 Mbit/s (Blu-ray) or 30 Mbit/s (UHD) video plus 384 kbit/s per AC-3 track, with the play-all copies counted. `disc.start` runs `Muninn.Disc` exactly like `muninn disc` (simulator and click-through included, work folder removed at the end); problems found by the checks come back in `problems` and are not errors. One disc at a time; `disc.cancel` or `$/cancel` stops it.

## Montage rules the app relies on

* Automatic pace: every style has a pleasant time per photo (soft 5.5 s, travel 4.5 s, energetic 3 s). When the music is longer than the pictures need, whole trailing songs are dropped and the last one is trimmed on a downbeat with a longer fade-out; when it is shorter, the density rules apply as before. Fixed photo time and `targetDuration` are not affected.
* `project.new` names the project after its intro text (`Place · Date`, `IntroText.Title`), or `Mi película`; never after the folder. The app builds the same title from the edited slide while the name is still the automatic one.
* Chapters of several songs carry the `song` they were made for. When songs are reordered, added or removed, each song's chapter takes the title of the pictures that now play during it (and the chapter cards follow). In automatic mode the retimer re-applies the pace of project creation after every edit: trailing songs go first and the last one is trimmed on a downbeat when the music is longer than the pictures need; music is never added back. `songs[].title` / `artist` come from the tags.
* The preview audio is cached by what the mix really depends on (songs, crossfades, fades and the sound of the video clips), so edits that do not touch the sound do not mix it again.

## Disc burning and first-run check (lot 1)

* `burn.devices` reads `/sys/class/block/sr*` and the udev database (`udevadm info --query=property`): nothing is sent to the drive. Media is blank / rewritable / full, with the nominal capacity of its type (25 GB for BD-R and BD-RE) unless a tool reports the real one. Programs are searched in PATH in this order: `growisofs` (package `dvd+rw-tools`), `xorriso` (`libisoburn`), `cdrecord`; with none, `installHint` says what to install.
* `burn.start` checks the media (Blu-ray writer, BD-R blank or BD-RE, enough room), burns with the first program found (`growisofs -dvd-compat [-speed=N] -Z device=image`) and reads the disc back to compare SHA-256 with the image (`verify`, default true). Progress: `task: "burn"`, stages `burning`, `verifying`, `done`, `done/total` in thousandths. One burn at a time.
* **Never written during development.** `MUNINN_BURN_DRYRUN=1` turns every burn into a simulation whatever the client sends (the simulated verify reads the image itself, no device is opened); `MUNINN_FAKE_DRIVE=1` lists a pretend blank BD-R and implies the simulation; `MUNINN_NO_BURN_TOOLS=1` pretends no program is installed.
* `system.check` is what the first-run screen shows: ffmpeg, ffprobe, the exporter, the 8 AI models (required) and the optional parts (hardware encoder, CUDA, GeoNames, libheif, disc tools, burning program), each with a fix hint (Arch package or environment variable).
* Packaged app: the AppImage carries the self-contained server, the exporter bundle (the app executable also acts as the headless exporter through `MUNINN_RENDERER_MAIN`), `bluray/` scripts and fonts; the server finds them through `MUNINN_ROOT`, `MUNINN_ELECTRON`, `MUNINN_RENDERER_MAIN` and `MUNINN_FONT_DIR`. External parts come from the machine (`MUNINN_MODELS`, `MUNINN_CUDA_LIBS`, `MUNINN_TOOLS`, `MUNINN_GEONAMES`, ffmpeg in PATH).

## Text and travel map (lot 2)

**Text layer.** `films[].textItems[]` holds any number of `TextItem`s (title, caption, lower third, title card, credits). Each one is timed against a clip (`anchor: "clip"`, `clipId`, `start` seconds after the clip begins; it follows the clip when the film is re-timed or reordered), an absolute time (`"time"`) or the end of the film (`"end"`, used by the credits). The look is stored in the item (font among the bundled families, `size` as a fraction of the reference height `min(h, 0.75 w)`, colour, outline, shadow, box, bar, `scrim`, `align`, `x`/`y` in the frame, `maxWidth`) and the animation in `animation { in, inSeconds, out, outSeconds, emphasis, easing }`:

* `in`: `none fade slide-up slide-down slide-left slide-right typewriter pop blur-in letters words zoom roll` (roll scrolls the whole block, for credits);
* `out`: `none fade slide-up slide-down slide-left slide-right pop blur-out`; `emphasis`: `none slow-zoom float`;
* a line that starts with `# ` is a heading (credits); lines after the first use `secondary` when set.

`x`/`y` is the left edge, centre or right edge (by `align`) and the top, centre or bottom (top below 1/3, bottom above 2/3) of the block. The renderer keeps the block inside the safe area (`safeRect`; in vertical frames the lowest 20 % stays free). `template` names the style it came from; `auto` is `chapter-caption` or `credits` for text Muninn writes itself, and `locked` marks one the user edited (it is kept when the automatic text is refreshed).

**Automatic text.** `films[].autoText { chapterCaptions, captionTemplate, credits { enabled, template, closing, showMusic, lines[], duration } }`. Chapter captions are "place · date" (or two lines for lower-third styles): the place is the most frequent town of the chapter's clips (`clips[].place`, from the offline geocoder; ties go to the earliest), the date is the range of their real capture dates (`clips[].takenAt`). The first chapter does not repeat the opening slide. Credits are "Fin", "# Música" with the songs (from their tags) and the user's own lines, as one item that ends with the film.

**Travel map.** A clip with `kind: "map"` (no source file) and `map { stops[], style, transport, title?, online?, auto? }`. `style`: `classic`, `dark`, `vintage` (Papel antiguo). `transport`: `car plane walk train boat dot`. `films[].map { mode: "auto" | "off", style, transport, onlineTiles }`: with `auto` the film gets one map at its start when it has places far apart; a map the user edits (`auto: false`) is never touched. The plan carries the map in `clips[].map` (`kind: "map"`, empty `asset`) and the renderer draws it with Canvas 2D from the bundled offline data (Natural Earth + GeoNames); `online` follows `films[].map.onlineTiles`, the per-project opt-in for a detailed map from online tiles (tile numbers of the route's area only, at most 36 tiles per map, User-Agent `Muninn`, disk cache for 30 days, attribution drawn on the map).

**Plan.** `plan.texts[]` is `{ id, startFrame, frames, item }` for every visible item; `plan.clips[]` may carry `map`. Plans made before lot 2 have neither.

## Look ("Aspecto", lot 3)

* `clip.look` and `film.look` hold a `Look` (all fields optional, camelCase): `preset` (id of one of 15 filters, `none` switches the film's filter off for that clip) and `intensity`; `lut` (path of a `.cube`, `""` = off) and `lutIntensity`; `exposure` (stops, -2..2), `brightness`, `contrast`, `saturation`, `vibrance`, `warmth`, `tint`, `highlights`, `shadows` (-1..1), `sharpen`, `dehaze`, `denoise`, `vignette`, `grain`, `glow` (0..1); `leak` (`warm | sunset | cool | golden | bokeh | bokeh-gold`) and `leakAmount`; `frame` `{ style: thin | white | polaroid | rounded | shadow, color?, size? }`. Clip only: `crop` (rect in the straightened picture), `rotate` (0/90/180/270), `straighten` (degrees), `redEye` (`[{ x, y, r }]`), `upscale` (`auto | on | off`), `restore` (`off | faces | old`) and `restoreAmount` (0..1, default 1), `colorize` (boolean) and `colorizeAmount` (0..1, default 0.8). At most 16 `redEye` spots are drawn.
* The film's look adds to each clip's own (sums, clamped); a clip's own filter, LUT, leak and frame win.
* The render plan carries `plan.look`, `clip.look` and `plan.luts` (`{ [path]: { size, data } }`, `data` = base64 of uint16 little-endian RGB, red fastest). Missing or broken `.cube` files are left out.
* `look.auto` reads a 320 px copy: exposure from the mean (damped), contrast from the 1 to 99 percentile spread, shadows / highlights from the 5 / 95 percentiles, grey-world warmth and tint (limited), vibrance 0.2, sharpen 0.25. A photo that is already fine gets almost nothing.
* The export (`render.start`, `muninn render`) runs photos through Real-ESRGAN when `look.upscale` is `on`, or `auto` and the photo (after crop, rotation and the tightest Ken Burns window) has fewer pixels than the frame needs (scale >= 1.2). The result is cached in `<cache>/photos-sr/` by file version and target size. Model: `realesrgan_x4v3.onnx` in `MUNINN_MODELS` (see `tools/export-models/MODELS.md`); without it photos are used as they are.

## Sound and voice (lot 4)

Project model (`ProjectJson`, all optional, old projects load unchanged):

* `films[].tracks.audio[]` has four kinds: `music` (playlist of `songs`), `original` (sound of the videos), `voice` and `effects` (both hold `clips`). Every track has `volume`, `muted`, `solo`, `envelope` (keyframes in film seconds), and `denoise` / `enhance` / `eq` (cleaning of the whole track; used for `original`, and for `music`, `voice` and `effects` too). With any `solo` track only solo tracks are heard.
* `songs[]` also carry `volume`, `fadeIn`, `fadeOut`, `envelope` (seconds from the start of the song as played), `loop` (`{ start, end }` in file seconds: play from `in` to `end`, then repeat the section until `duration` is filled), `libraryId`, `credit`. The retimer keeps all of these (and `in`) when it re-fits the film.
* `clips[]` (`AudioClip`): `id`, `file`, `start` (film seconds), `in`, `duration` (0 = to the end of the file; the app always fills it in), `volume`, `fadeIn`, `fadeOut`, `envelope` (seconds from the start of the clip, straight lines between points, gain 0..4), `label`, `origin` (`import | recording | speech | library`), `text` and `voice` (spoken clips), `denoise`, `enhance` (`voice-clear | warm | bass-up | bass-down | radio | phone | bright`), `eq`, `libraryId`, `credit`.
* `films[].ducking`: `enabled`, `threshold`, `ratio`, `attackMs`, `releaseMs` and the sources that make the music go down: `voice` (default true), `original` (true), `effects` (false). The key is padded to the length of the film, so the music is never cut where the voice stops.
* `films[].subtitles`: `{ enabled, burn, language, style: { size (% of picture height), position: bottom|top, background, highlight }, cues: [{ id, start, end, text, words: [{ text, start, end }] }] }`. On export the MP4 carries them as a selectable `mov_text` track (language `spa`) and a `.srt` is written next to it. With `burn: true` they are painted on the picture **through the text layer** (same renderer, fonts, safe area and animation as titles and captions; libass is no longer used): `Muninn.Core.Audio.SubtitleLayer` turns every cue into a `TextItem` (id `sub-<cue id>`, `template` `subtitle-<preset>`) that only exists in the render plan, never in the project, so the editor's preview, the export, `export.frame` and the discs show the same thing and edited cues keep working. `style.preset` chooses the look: `classic` (white, outlined), `box` (dark band), `karaoke` (the word being said is drawn again in `#f4b24b` using `TextItem.highlight`, which needs the word times) and `cine` (Cormorant Garamond italic, wide spacing, slow fade); without a preset an older film gets `box` when `background` is on, `karaoke` with `highlight`, else `classic`. `style.size` (% of the picture height, x1.3 in vertical frames) and `position` (`bottom` / `top`) still apply; the text layer keeps the block inside the safe area, so in 9:16 it stays above the phone's own controls. Hand-edited text drops the word times of its cue (the cue is then drawn plain, whatever the look).

Methods:

| Method | Params | Result |
|---|---|---|
| `audio.tools` | none | `{ speech: { available, voices[] }, subtitles: { available, models[], gpu }, denoise: { neural }, presets: [{ id, label, eq }], library: { installed, count }, formats[] }` |
| `audio.import` | `{ files[] }` | `{ items: [{ file, title, duration }] }` |
| `audio.fromRecording` | `{ path, denoise? }` (a WebM/Opus the app saved in the cache) | `{ file, duration }` (48 kHz mono WAV in `<cache>/voice`; the WebM is deleted) |
| `tts.voices` | none | `{ voices: [{ id, name, gender, model, speaker, license, credit }] }` |
| `tts.speak` | `{ text, voice?, speed? }` (speed 0.5..2) | `{ file, duration, voice, credit }` (cached by text, voice and speed in `<cache>/tts`) |
| `subtitles.generate` | `{ project, language?, model? }` (`es`, `small`) | `{ cues[] }`. Mixes the speech (video sound + voice-over, no music) and runs whisper.cpp (on the graphics card when `whisper-cuda/` is installed, see below); progress task `subtitles` |
| `subtitles.save` | `{ cues[], path, format? }` (`srt` or `vtt`) | `{ path }` |
| `library.list` | `{ query?, kind?, category? }` (`kind`: `music`, `effect`, `ambience`, `sound` = effects and ambiences) | `{ installed, total, items[], categories[] }` |
| `library.preview` | `{ id }` | `{ path, duration }` (a copy in `<cache>/library-preview` that the UI can play) |
| `library.use` | `{ id }` | `{ item, file, song \| null, clip \| null }` ready to put in the project, with its `credit` |
| `audio.credits` | `{ project }` | `{ lines[] }` credit lines for CC BY music and sounds |
| `audio.export` | `{ project, out, format?, loudness? }` (`wav`, `mp3`, `flac`; `file`, `online`, `disc`) | `{ path, seconds, bytes }`; the same mix and two-pass loudness as the film |

* The mic is the only permission the app grants (audio only). The UI records with `MediaRecorder`, hands the bytes to the main process (`saveRecording`, written to `<cache>/recordings`) and calls `audio.fromRecording`.
* Optional parts live in `MUNINN_TOOLS` (default `~/projects/photostory-tools`): `piper/` (Piper 2023.11.14-2 and the `es_ES` voices), `whisper/` (`whisper-cli` and `ggml-*.bin`), `models/rnnoise-bd.rnnn` (neural noise reduction; without it `afftdn` is used), `library/` (`manifest.json` and the files). `tools/setup-audio.sh` and `tools/setup-audio-library.sh` install them. `system.check` lists them as optional items.
* CLI: `muninn say "text" --out voz.wav`, `muninn voiceover project.json --text "..." --at 12.5 [--clear-voice]`, `muninn subtitles project.json [--srt f.srt] [--write] [--burn] [--highlight]`, `muninn audio project.json --out mix.mp3 [--loudness online]`.

## Discs, menus and output extras (lot 5)

* **`menu`** (in `disc.start` and `disc.menuPreview`) is the `MenuCustomization` of `Muninn.Disc`, every field optional: `template` (`cine`, `viaje`, `familia`, `boda`, `navidad`, `minimal`, `elegante`, `verano`), `title`, `subtitle`, `labels` (`play_all`, `chapters`, `audio`, `back`, `previous`, `next`, `chapters_title`, `audio_title`, a film id such as `film1`, a chapter id such as `film1_c2`), `backgroundImage` (a photo; HEIC and rotated JPEGs are normalised), `animated` (Blu-ray 1080 only), `backgroundClip` (a video to loop; default a stretch of the first film), `clipStart`, `loopSeconds` (5 to 30, default 16), `musicFile` + `musicStart` (a song looped in the main menu) and `chapterImages` (chapter id to image file). The order of `films` is the order on the disc.
* **`disc.themes`** is the catalogue the app draws its template row from (colours and layout, no pictures).
* **`disc.menuPreview`** paints the pages of the menu with the same `MenuLayout` and `MenuPainter` the disc uses, but takes the stills straight from the project's photos and videos (no render, no encode, about a second). `png` is a file in the app cache (1920x1080). `buttons` carry the rectangle on that picture and the arrow-key links the disc will contain (`up`, `down`, `left`, `right` are button ids): the app's simulator runs on exactly these. `problems` lists any button that cannot be reached with a remote or any page that cannot be reached from the main menu (empty when fine).
* **`disc.start`** with `format: "dvd"` makes a DVD-Video (MPEG-2, PAL 720x576 or NTSC 720x480 by the project frame rate, or `dvdSystem` `pal`/`ntsc`; 16:9 anamorphic; AC-3) with dvdauthor + spumux, one title per film with chapters, and verifies the ISO with libdvdnav (every button of every menu page is pressed with the arrow keys and OK, and the title and chapter it reaches are compared with what the menu says). It needs `dvdauthor` (`system.check` item `dvd-tools`). `format: "avchd"` writes an AVCHD image (1080 H.264 capped at 17 Mbit/s, AC-3, `BDMV` and `CERTIFICATE` folders by tsMuxeR's AVCHD mode) with all films in one playlist, a chapter at each film start and no menus; it is checked with ffprobe only (no AVCHD player is available here). A moving menu background on `dvd` or `uhd` is ignored with a warning.
* **`disc.artwork`** writes the printable label (118 mm round, 41 mm hole: transparent PNG at 300 dpi and an A4 PDF at real size) and the case cover (wrap-around back, spine and front: 273 x 148 mm for a Blu-ray case, `case: "dvd"` 273 x 183 mm; PNG and PDF; `bleed` adds 3 mm) from the film's own pictures, title and chapter list, in the colours and type of the chosen `template`. `what` is `label`, `cover` or `both`.
* **`export.extra`** makes `kind` `gif` (palette GIF of `seconds` from `start`, `width` px, `fps`), `frames` (a folder of numbered `jpg` or `png`, `perSecond` of them) or `audio` (`mp3`, `flac`, `m4a`, `wav`). With `project` the server first renders a 720p copy in the cache (progress as a normal `render`) and deletes it afterwards; with `source` it uses a finished video. **`export.frame`** draws one picture of the scene on screen at `at` seconds through the renderer's preview path (no full render). Sharing on YouTube has no method: the app exports with the *YouTube 4K* profile and opens `https://www.youtube.com/upload` (no keys, no sign-in).
### Red eyes and restoration (lot 3b)

* **Red eyes.** `look.faces` takes the 5 YuNet landmarks of every face, looks around each eye for the biggest compact blob of strongly red pixels (red far above green and blue, three strictness steps so reddish skin does not count) and reports it as a spot sized 1.7x the pupil. The app suggests "Quitar ojos rojos" when `spots` is not empty and applies them to `look.redEye`; the manual editor (zoomable) lets the user click pupils (a click snaps to a detected eye when close, a click on a mark removes it). The renderer turns the red of the spot into a dark neutral, weighted by how red each pixel is, so skin around the pupil is not touched.
* **Restoration.** `look.restore` = `faces` restores every face found with GFPGAN v1.4 (`gfpgan_v14.onnx`, Apache-2.0, GPU through ONNX Runtime CUDA): YuNet finds the faces, the 5 landmarks are fitted (similarity transform) to the FFHQ 512 template, the 512 crop is restored and pasted back through a soft super-ellipse mask (`restoreAmount` scales the blend). `old` ("Restaurar foto antigua") first removes dust and thin scratches with a classic filter (`DustCleaner`: specks and lines that stand out from both sides, replaced by the median of the clean pixels around), then enlarges with Real-ESRGAN (unless `upscale` is `off`) and finally restores the faces. Everything happens in the export (`render.start`, `muninn render`) in that order; results are cached in `<cache>/photos-clean/` and `<cache>/photos-faces/` by file version, mode and amount. Without the models the clip is used as it is. The editor's player shows the result too (see **Processed photos in the preview**); the before / after in the inspector (`look.restorePreview`) shows it large.
* Limits: faces smaller than 12 px between the eyes are skipped; YuNet may miss faces in very blurry small scans before they are enlarged (in `old` mode it looks again after the enlargement).
* **Colourising (lot 3c).** `look.colorize: true` colourises a black and white or sepia photo with DDColor-T (`ddcolor_tiny.onnx`, Apache-2.0, 258 MB, GPU through ONNX Runtime CUDA, about 1 s per photo). It is the last step of the photo chain, after cleaning, enlarging and faces. The model sees only the lightness of the photo at a fixed 512 x 512 (as a grey picture) and answers with the colour (Lab a and b) at that size; `ChromaTransfer` interpolates that colour up to the full size and joins it to the full-size lightness of the photo, so every detail of the original stays. `colorizeAmount` (default 0.8, steps of 0.05) scales the colour; chroma above Lab 42 is held back (the model sometimes overdoes greens and cyans) and colours outside sRGB lose saturation instead of being clipped (no hue shift). Two caches in `<cache>/photos-color/`: the colour the model made (by file version only, a small `.ab` file) and the finished PNG (by file version and strength), so moving the strength only repeats the cheap transfer. Without the model the clip is used as it is. `look.colorInfo` reads a 320 px copy and measures the chroma in Lab: `gray` (mean chroma <= 3 and at most 4 % of the pixels with a visible chroma), `tinted` (mean chroma <= 36 and the chroma vectors of the pixels pointing along one hue, resultant length >= 0.95, and the colour a function of the tone: the lightness bands explain >= 80 % of the variance of a and b: sepia, cyanotype) or `color`; `suggest` is true for the first two and the inspector then offers "Colorear" in one click.
* **Processed photos in the preview (lot 3c).** `PhotoPipeline` (Core) is the one chain the export and the preview share (clean, enlarge, faces, colour). `preview.prepare` shows the plain proxy of a clip whose look asks for restoration or colour and whose finished picture is not in the cache yet, lists those clips and, when any, starts a background job (one at a time: a different list replaces the running one, an empty list stops it) that runs the very same chain as the export on the 4K normalised photo, so its caches (`photos-clean/`, `photos-sr/`, `photos-faces/`, `photos-color/`) are filled for the export too. The reply carries `photosPending` (a token) and `photosCount`; the app waits on `preview.photos` (the badge "Procesando…" over the player and in the top bar), then calls `preview.prepare` again and gets the finished picture as the clip's proxy (`<cache>/photos-preview/<key>.path` records where it is; the key holds the file version, restoration and colour settings, the amount of enlargement the frame needs and the frame size, but not the other adjustments). A step that fails is reported in `failed` and the clip keeps showing the plain photo; the export tries again.

## Layers and composition (lot 6b)

**Overlays.** `films[].overlays[]` holds any number of `OverlayItem`s (picture in picture, photo laid on a scene, video, green screen, sticker, logo). Timing works like a text (`anchor` `clip` + `clipId` + `start`, `time` or `end`, `duration`). Placement is in fractions of the frame: `x`/`y` centre, `width` (of the frame width), `aspect` (box width/height, 0 = the source's), `rotation` degrees, `opacity`. `kind` is `photo`, `video` or `sticker`; `source` is a file or `sticker:<id>` (45 bundled stickers, own work, CC0, in `renderer/stickers`). Look: `radius` (of the shorter side), `mask { shape: none|circle|rounded|heart|star|soft, feather, gradient { angle, from, to } }`, `border`/`borderColor`, `shadow`, `fit` (`cover`/`contain`) with `focusX`/`focusY`/`zoom`, `blend` (`normal multiply screen overlay`), `key { mode: none|chroma|luma, color, tolerance, softness, spill, invert }`. Motion: `motion { x, y, width, rotation, opacity, easing }` is the end of a glide from the item's own values; `animation { in, inSeconds, out, outSeconds, emphasis }` with in `none fade pop zoom spin slide-*`, out `none fade pop zoom slide-*`, emphasis `none bounce float spin pulse sway`. Everything is a function of the time, so preview and export agree. `role` `pip` or `logo` keeps the overlay inside `safeRect` (also in 9:16).

**Collage.** A clip with `kind: "collage"` and `collage { template, cells[{ source, sourceWidth, sourceHeight, focusX, focusY }], gap, radius, background ("blur" or a colour), entrance (none fade pop slide), stagger, motion }`. 12 templates for 2, 3, 4 and 6 photos (grids, diagonal, mosaic, polaroids), each with a landscape and a portrait layout (`renderer/src/collage-templates.json`).

**Methods.** `overlay.stickers` (catalogue and groups), `overlay.create { project, source, role?, clipId?, start? }` (probes a photo or video and returns `{ item }` with the defaults of its role: `pip`, `photo`, `logo`, `sticker`), `collage.templates`, `collage.create { project, clipIds, templateId }` (replaces the photo scenes with one collage scene, pulling in the next photos when too few; returns `{ project, plan, clipId }`).

**Plan.** `plan.overlays[]` is `{ id, startFrame, frames, asset, assetWidth, assetHeight, item }` (`asset` is the normalised file: PNG/WebP/GIF read as they are, other photos upright, videos cut and re-timed to the frames shown; empty for stickers). A collage clip carries `collage { spec, cells[{ asset, assetWidth, assetHeight }] }`. Plans without them still work. The preview returns thumbnails for collages under `<clipId>` and `<clipId>#<n>`.

## Tracking, sound of overlays, speed and camera (lot 6d)

**Object tracking.** `track.start { project, clipId, box { x, y, w, h }, at?, seconds? }` follows the object inside `box` (fractions of the upright source picture) through the video scene `clipId`, forwards and backwards from `at` (seconds after the scene starts on the film, default 0) and returns `{ track: TrackSpec, frames, fps }`. The tracker is our own and needs no models or native libraries (it works offline on any machine): normalised cross-correlation of the colour patch on 480 px frames at 20 fps, searched around the predicted place, refined to a fraction of a pixel and renewed slowly; when the match drops under 0.5 for 12 frames the object is lost and the position is held (`lostAt`). At most 90 s of source are looked at. A text (`textItems[].track`) or an overlay (`overlays[].track`) carries the result:

* `TrackSpec { clipId, sourceIn, keyframes[{ t, x, y, manual? }], boxW, boxH, smoothing (0..1, up to 0.8 s of Gaussian), offsetX, offsetY (fractions of the frame), lostAt? }`. `t` is in **source seconds** after `sourceIn`, so trimming (`in`) or changing the speed of the scene afterwards keeps the track right; `x`/`y` are the centre of the object in the source picture. `manual` keyframes are the user's corrections (the app drops the automatic points within 0.12 s of one).
* The resolver bakes the keyframes into `path[{ t, x, y }]` of the plan item (`plan.texts[].item.path`, `plan.overlays[].item.path`): one point per frame of the item, in frame fractions, with the way the scene fills the frame (`cover` or `contain-blur`), speed, smoothing and offset applied. The renderer only reads `path` (`pathAt`): a path wins over the item's own `x`/`y` and its `motion`; a tracked text is centred on the point whatever its alignment says. `path` is never saved in the project file.
* A track whose scene is gone (or is no longer a video) is ignored and the item stays where its own `x`/`y` says.

**Lot 6e.** Panoramas stay longer in the director's timing (`Panoramas.TimeFactor`: 1.6x to 2.5x a normal photo in proportion to width, 2x for 360° pictures, still counted in beats; not in fixed-time mode). `Clip.panorama` also takes `planet` and `unfold` (360° pictures as a stereographic tiny planet, spinning or opening into a normal view): `PlanClip.planet`, drawn by `renderer/src/planet.ts` (pure `planetView(mode, progress)` plus the shader). Blur patches are overlays of kind `blur` (`source` `blur:soft` or `blur:mosaic`, `strength` 0..1; `overlay.create` accepts `blur:soft` / `blur:mosaic`); the overlay shader reads the frame drawn so far, so they need no media and take the usual mask, track and timing. `Look.blur` is a soft focus of the whole picture. Copying or duplicating a scene copies its manual texts and overlays (`sceneItems` / `pasteClips` in `app/src/lib/edit.ts`).

**Sound of videos on top.** `OverlayItem.hasAudio` (set by `overlay.create` from the probe), `volume` (0 mutes, default 1) and `audioTrack` (`original`, default, or `effects`). The mixer adds each audible video overlay to that track (`atrim` from `in` for the time it is on screen, `adelay` to its place, its entrance and exit seconds as fades), so it follows the track's volume, envelope, mute and solo, the ducking of that source and the loudness normalisation; the preview mix is cached by the ffmpeg arguments, so any change of it mixes again. `AudioMixer.HasOriginalSound` counts them (the disc gets its second audio track).

**Speed, freeze and stabilising.** `Clip.stabilize` runs vid.stab in two passes (`vidstabdetect` on the stretch the scene uses, cached in `<cache>/stabilize`, then `vidstabtransform` while the scene is normalised; HDR and frozen scenes are left alone, and a ffmpeg without vid.stab plays the scene as it is). `Clip.speed` (0.25 to 4, default 1) and `Clip.freeze`: `duration` stays the time on the film and the source plays `duration * speed` seconds (`setpts` in the normaliser, chained `atempo` in the mix). A frozen scene holds the frame at `in` (no sound).

**Camera waypoints.** `KenBurns.via[]` (optional list of `Rect`) are passed through between `from` and `to`, evenly spaced in the eased time. The app has 8 presets (Acercar, Alejar, Derecha, Izquierda, Subir, Bajar, Latido, Recorrido).

**Split screen.** Nothing new in the model: an overlay with `width: 0.5`, `aspect: (0.5 * W) / H` and `x: 0.25` / `0.75` fills a half of the frame (the app writes it with "Pantalla dividida"; `role: "photo"` so it is not kept inside the safe area).

### Free equaliser and tone presets

* `AudioClip.eq` and `AudioTrack.eq` (`AudioEq`): `{ lowGain, lowFreq, bands: [{ freq, gain, q }] (up to 3), highGain, highFreq }`, gains in dB (-18..18, the app draws +-12). It becomes ffmpeg's `bass` (low shelf, 20..1000 Hz), `equalizer` (peaking, Q 0.1..10) and `treble` (high shelf, 1..20 kHz) in the chain of the clip or track, after the noise reduction and the voice preset; a band with 0 dB adds nothing. A clip without its own `eq` takes its track's. The preview and the export use the same `AudioMixer` graph, so what you hear is what is exported.
* Tone presets (`enhance` ids and the `presets` of `audio.tools`, each with the curve it stands for in `eq`): `bass-up` (Más graves), `bass-down` (Menos graves), `radio`, `phone` (Teléfono), `bright` (Brillo), next to the voice presets `voice-clear` and `warm` (EQ + compressor, no curve). The app's quick-setting list copies the curve into `eq`, where it can be tuned by hand.

### Whisper on the graphics card

* `AudioTools.WhisperGpu()` looks for `<tools>/whisper-cuda/whisper-cli` (CUDA build of whisper.cpp 1.8.2, built without root by `tools/setup-whisper-gpu.sh`: nvcc, nvvm and headers from NVIDIA's PyPI wheels, runtime from `cuda13-libs`) and runs it with `LD_LIBRARY_PATH` set to its folder and `cuda13-root/lib`. If it is missing, cannot start or exits with an error, the CPU build (`whisper/whisper-cli`) does the job; `MUNINN_WHISPER_GPU=0` switches the card off, `MUNINN_WHISPER_CUDA` and `MUNINN_CUDA_LIBS` move the folders. `audio.tools` reports `subtitles.gpu`.
* Model choice: `ggml-small.bin` (default, "Rápida") and `ggml-medium.bin` ("Mejor"; `WHISPER_MODEL=medium tools/setup-audio.sh`). The app keeps the choice in "Ajustes" > "Más opciones" > "Calidad de los subtítulos" (browser storage of the person, not the project) and the subtitles tab uses it.
* Measured on an RTX 4060 Laptop, 2 minutes of Spanish speech, word times (`-ml 1`): small 47.4 s on the CPU (10 threads) against 3.9 s on the card (12x); medium 163.1 s against 7.0 s (23x). Same 380 / 381 words.
