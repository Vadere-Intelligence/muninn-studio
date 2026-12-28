import type { PackageState } from './projectFile';
import type { CollageSpec, Look, MapSpec, MapTransport, MiniMapCorner, OverlayItem, RenderPlan, TextItem } from 'muninn-renderer';
import type { RetouchHistory } from './retouchHistory';

export type { CollageSpec, Look, MapSpec, OverlayItem, TextItem };

export type TimeSetting = 'auto' | number;

/** What «Ajustar a la música» stretches or shrinks: videos never change. */
export type FitScope = 'both' | 'photos' | 'transitions';

export interface Timing {
  photoSeconds: TimeSetting;
  snapToBeat: boolean;
  transitionSeconds: TimeSetting;
  /** Fit to the music: the film is exactly as long as its music while this is on (the music is never trimmed to the pictures). */
  fitToMusic?: boolean;
  fitScope?: FitScope;
  /** Written by the engine: the factor last applied to the photos / transitions. */
  fitFactor?: number | null;
  fitTransitionFactor?: number | null;
  /** Written by the engine: while it matches the film, the one-off fit stays (see `Timing.FitStamp`). */
  fitStamp?: string | null;
  /** Written by the engine: what the last fit was made under (see `Timing.FitSettings`). */
  fitSettings?: string | null;
}

/** Written by the engine next to a length it had to change: the length the thing has on its own, good while it still lasts `now`. The app only carries it. */
export interface OwnLength {
  seconds: number;
  now: number;
}

/** Written by the engine: the scene that something placed on film time belongs to, good while it still starts at `start`. The app only carries it. */
export interface SceneHook {
  to: string;
  at: number;
  of: number;
  start: number;
  /** Over a video: the second of its file that was on screen. */
  source?: number | null;
}

export interface Rect {
  x: number;
  y: number;
  w: number;
  h: number;
}

export interface KenBurns {
  from: Rect;
  to: Rect;
  easing: 'linear' | 'ease-in-out' | 'ease-in' | 'ease-out';
  /** Waypoints the camera passes through between `from` and `to`. */
  via?: Rect[] | null;
  /** Pause and speed of each point, parallel to `from, via..., to`. Absent: the old equal split of the time. */
  timing?: KenBurnsStop[] | null;
}

export interface KenBurnsStop {
  /** Seconds the camera rests on the point. */
  hold?: number;
  /** Speed of the stretch that arrives at the point: 0.5 slow, 1 normal, 2 fast. */
  speed?: number;
}

export interface Transition {
  name: string;
  duration: number;
  params?: Record<string, unknown>;
  locked?: boolean;
  /** Fit to the music: base length of the transition (written by the engine). */
  fitWeight?: number | null;
  own?: OwnLength | null;
}

export interface VideoEdit {
  speed?: number;
  reverse?: boolean;
  slowQuality?: 'auto' | 'blend' | 'flow' | 'rife';
  stabilize?: 'off' | 'soft' | 'normal' | 'strong';
  rotate?: 0 | 90 | 180 | 270;
  flipHorizontal?: boolean;
  flipVertical?: boolean;
  deinterlace?: boolean;
  denoise?: 'off' | 'light' | 'strong';
  /** Shows the frame at `in` for the whole scene (no sound). */
  freeze?: boolean;
  /** Speed ramp: the speed changes along the scene (2 to 8 keys, `at` 0..1 along the scene). Replaces `speed`; the scene's own sound is dropped. */
  ramp?: { at: number; speed: number }[] | null;
  /** Objects removed from the picture (optional ProPainter pack, non-commercial use only). */
  erase?: VideoEraseOp[] | null;
}

/** The mask of the object on one frame the user marked: `t` is source seconds, `mask` a run-length text (see `EraseOp.mask`). */
export interface VideoEraseKey {
  t: number;
  maskWidth: number;
  maskHeight: number;
  mask: string;
}

/** One removal of an object from a video clip: the object is marked on `keys` frames and followed in between; `start`..`end` (source seconds) is the part filled. */
export interface VideoEraseOp {
  id: string;
  enabled?: boolean | null;
  start: number;
  end: number;
  keys: VideoEraseKey[];
  grow?: number | null;
}

/** A face at one moment: centre and size as fractions of the upright source picture; `t` in source seconds (0 for a photo). */
export interface FaceKey {
  t: number;
  x: number;
  y: number;
  w: number;
  h: number;
  /** Not seen at this moment: the tracker's prediction. */
  held?: boolean;
}

export interface FaceTrackData {
  id: string;
  personId: string;
  keys: FaceKey[];
  manual?: boolean;
}

export interface FacePerson {
  id: string;
  sightings: number;
  best?: FaceKey | null;
}

export interface FaceAnalysisData {
  version: number;
  from: number;
  seconds: number;
  persons: FacePerson[];
  tracks: FaceTrackData[];
}

export type FaceBlurStyle = 'blur' | 'pixelate' | 'block';
export type FaceBlurScope = 'all' | 'only' | 'except';

/** «Difuminar caras» on a photo or video scene (Muninn.Core `FaceBlurSpec`). */
export interface FaceBlurSpec {
  enabled: boolean;
  style: FaceBlurStyle;
  strength: number;
  margin: number;
  scope: FaceBlurScope;
  people: string[];
  removed: string[];
  manual: FaceTrackData[];
  analysis?: FaceAnalysisData | null;
}

export type ReframeMode = 'smart' | 'centre' | 'bands';

/** Levels (0 to 1.5) of the three parts the sound of a video scene is split into. */
export interface SoundSeparation {
  voices: number;
  music: number;
  noise: number;
}

/** «Foto en 3D» of a scene (Muninn.Core `Depth3dSpec`). */
export interface Depth3dSpec {
  /** False keeps the settings but plays the photo flat. */
  enabled: boolean;
  /** How far the camera travels, 0..1 (absent = 0.5). */
  amount?: number | null;
  motion?: 'orbit' | 'slide' | 'dolly' | null;
  /** True when the director chose it («Fotos en 3D automáticas»). */
  auto?: boolean | null;
}

/** The right photo of a diptych scene (Muninn.Core `PairSpec`): the scene's own fields describe the left one. */
export interface PairSpec {
  source: string;
  sourceWidth: number;
  sourceHeight: number;
  kenBurns?: KenBurns | null;
  look?: Look | null;
  /** «Historial de retoques» of this photo (see retouchHistory.ts). */
  retouches?: RetouchHistory | null;
  fit: 'cover' | 'contain-blur';
  faceBlur?: FaceBlurSpec | null;
  reframe?: { keys: { t: number; x: number; y: number }[]; source: string } | null;
  place?: { name: string; region?: string | null; country?: string | null; lat?: number | null; lon?: number | null } | null;
  takenAt?: string | null;
  why?: string[];
}

/** A chapter put by hand inside a video; `time` is a second of the source file. */
export interface ChapterMark {
  time: number;
  title: string;
}

export interface Clip {
  id: string;
  kind: 'photo' | 'video' | 'map' | 'collage';
  source: string;
  sourceWidth: number;
  sourceHeight: number;
  in?: number;
  duration: number;
  own?: OwnLength | null;
  fit: 'cover' | 'contain-blur';
  kenBurns?: KenBurns | null;
  look?: Look | null;
  /** «Historial de retoques»: the steps that made `look`, in order (see retouchHistory.ts). Absent in projects made before it. */
  retouches?: RetouchHistory | null;
  transition?: Transition | null;
  hasAudio?: boolean;
  volume?: number;
  /** Video only: how loud the music plays while this scene is on screen (0..1). Missing or null = as the film says. */
  musicUnderVideo?: number | null;
  /** Video only: «Separar sonido», the levels of the voices, the music and the noise of the scene's own sound (1 = as filmed; missing = all at 100 %). */
  separation?: SoundSeparation | null;
  /** Video only: speed, direction, stabilisation, freeze, turn and clean-up chosen by hand. The one set of video fields. */
  video?: VideoEdit | null;
  /** Legacy flat fields of older project files (lot 6d): read through `editOf`, moved into `video` by the first edit and by the server. */
  speed?: number;
  stabilize?: boolean;
  freeze?: boolean;
  locked?: boolean;
  durationLocked?: boolean;
  /** Fit to the music: base visible seconds of the scene; its time is this times the film's factor (written by the engine, never for videos). */
  fitWeight?: number | null;
  why?: string[];
  /** Map clips only. */
  map?: MapSpec | null;
  /** Collage clips only. */
  collage?: CollageSpec | null;
  /** Photos only: a second portrait photo shown beside this one in the same scene (a diptych). The scene's own photo is the left one. */
  pair?: PairSpec | null;
  /** Photos only: «Foto en 3D», the camera moves a little and the foreground moves against the background. Never together with `pair`. Absent = a flat photo. */
  depth3d?: Depth3dSpec | null;
  /** Photos and videos: a small map in a corner with the position along the GPX track. */
  miniMap?: { corner: MiniMapCorner } | null;
  /** Photos: how a panoramic photo is shown (`pan`, `sweep` for 360 degrees, `off` to show it whole); absent = from its shape. */
  panorama?: 'pan' | 'sweep' | 'off' | 'planet' | 'unfold' | null;
  place?: { name: string; region?: string | null; country?: string | null; lat?: number | null; lon?: number | null } | null;
  takenAt?: string | null;
  /** Photos only: the clip of a motion photo (Samsung, Google or Apple); null or absent = a plain photo. */
  motion?: MotionSpec | null;
  /** Video only: the chapters inside this video (see chapters.ts). */
  chapterMarks?: ChapterMark[] | null;
  /** Photos and videos: hides faces with a tracked blur. */
  faceBlur?: FaceBlurSpec | null;
  /** The path of the crop window that follows the subject (smart reframe); the server writes it. */
  reframe?: { keys: { t: number; x: number; y: number }[]; source: string } | null;
}

export interface VolumePoint {
  time: number;
  gain: number;
  /** On the line of a whole track: the clip the point goes with (written by the engine). */
  hook?: SceneHook | null;
}

export interface LoopRange {
  start: number;
  end: number;
}

export interface Song {
  file: string;
  in?: number;
  duration: number;
  title?: string;
  artist?: string | null;
  bpm?: number;
  volume?: number;
  fadeIn?: number;
  fadeOut?: number;
  envelope?: VolumePoint[];
  loop?: LoopRange | null;
  libraryId?: string | null;
  credit?: string | null;
  /** Its length is the person's (added to a film that was already made, or set by hand): the pictures take its time (`Song.Whole`). */
  whole?: boolean;
  /** Written by the engine: a repeat that fills a fixed photo time, not a song the person put (`Song.Repeat`). */
  repeat?: boolean;
  own?: OwnLength | null;
}

export type AudioOrigin = 'import' | 'recording' | 'speech' | 'library';

/** A piece of sound on a voice or effects track. */
export interface AudioClip {
  id: string;
  file: string;
  /** Seconds on the film timeline. */
  start: number;
  volume?: number;
  in?: number;
  duration: number;
  hook?: SceneHook | null;
  fadeIn?: number;
  fadeOut?: number;
  envelope?: VolumePoint[];
  label?: string | null;
  origin?: AudioOrigin;
  text?: string | null;
  voice?: string | null;
  denoise?: boolean;
  enhance?: string | null;
  eq?: AudioEq | null;
  libraryId?: string | null;
  credit?: string | null;
}

/** Peaking band of the free equaliser: Hz, dB and Q. */
export interface EqBand {
  freq: number;
  gain: number;
  q: number;
}

/** Free equaliser: low shelf, three bands, high shelf (dB). */
export interface AudioEq {
  lowGain: number;
  lowFreq: number;
  bands: EqBand[];
  highGain: number;
  highFreq: number;
}

export type MotionMode = 'still' | 'motion' | 'motion-still';

/** The clip a motion photo carries (Muninn.Core `MotionSpec`, see «Motion photos» in docs/APP_API.md). */
export interface MotionSpec {
  kind: 'samsung' | 'google' | 'apple';
  offset: number;
  length: number;
  companion?: string | null;
  video?: string | null;
  hash?: string | null;
  /** Second of the clip that shows the still photo (-1 = unknown). */
  keyTime: number;
  /** Length of the whole clip. */
  seconds: number;
  hasAudio: boolean;
  width: number;
  height: number;
  fps: number;
  /** Result of the frame differencing (null or absent = not measured). */
  moving?: boolean | null;
  /** The scene's choice; null or absent = what the film says. */
  mode?: MotionMode | null;
  sound: boolean;
  volume: number;
  stabilize: boolean;
}

/** `plan.clips[].motion`: mirror of `PlanMotion` in renderer/src/plan.ts (the renderer does not export it). */
export interface PlanMotion {
  mode: 'motion' | 'motion-still';
  asset: string;
  assetWidth: number;
  assetHeight: number;
  frames: number;
  blend?: number;
}

export type AudioTrackKind = 'music' | 'original' | 'voice' | 'effects';

export interface AudioTrack {
  id: string;
  kind: AudioTrackKind;
  volume: number;
  songs: Song[];
  crossfade?: number;
  ownCrossfade?: OwnLength | null;
  clips?: AudioClip[];
  muted?: boolean;
  solo?: boolean;
  envelope?: VolumePoint[];
  denoise?: boolean;
  enhance?: string | null;
  eq?: AudioEq | null;
}

export interface Ducking {
  enabled?: boolean;
  threshold?: number;
  ratio?: number;
  attackMs?: number;
  releaseMs?: number;
  voice?: boolean;
  original?: boolean;
  effects?: boolean;
}

export interface SubtitleWord {
  text: string;
  start: number;
  end: number;
}

export interface SubtitleCue {
  id: string;
  start: number;
  end: number;
  text: string;
  words?: SubtitleWord[];
  hook?: SceneHook | null;
}

export type SubtitlePreset = 'classic' | 'box' | 'karaoke' | 'cine';

export interface SubtitleTrack {
  enabled?: boolean;
  burn?: boolean;
  language?: string;
  style?: { size?: number; position?: 'bottom' | 'top'; background?: boolean; highlight?: boolean; preset?: SubtitlePreset | null };
  cues: SubtitleCue[];
}

export interface Intro {
  enabled?: boolean;
  place?: string | null;
  date?: string | null;
  duration?: number;
  backdrop?: string | null;
  transition?: Transition | null;
  locked?: boolean;
  own?: OwnLength | null;
  /** Look of the text: classic, serif, script, cinema, typewriter or bold. */
  style?: string | null;
}

export interface ExcludedMedia {
  source: string;
  kind: string;
  reasons: string[];
}

export interface Film {
  id: string;
  name: string;
  /** The style of this section when the project has several («Secciones», see `lib/sections.ts`). Absent = the project's. */
  style?: string | null;
  tracks: { visual: Clip[]; audio: AudioTrack[] };
  ducking?: Ducking;
  /** How loud the music plays while a video scene is on screen (0..1). Missing = 1, unchanged. */
  musicUnderVideo?: number;
  subtitles?: SubtitleTrack | null;
  chapters: { title: string; time: number }[];
  timing: Timing;
  /** Written by the engine: the songs the film was last put together on, so it sees when they are other ones. The app only carries it. */
  timedTo?: {
    songs: { file: string; in: number; duration: number }[];
    arranged?: boolean;
    /** The scenes as the engine left them, once `arranged`: what is put on the film since belongs to the scene that was there. */
    scenes?: { id: string; start: number; seconds: number; first?: number | null; last?: number | null }[] | null;
  } | null;
  intro?: Intro | null;
  look?: Look | null;
  excluded: ExcludedMedia[];
  textItems?: TextItem[];
  overlays?: OverlayItem[];
  autoText?: AutoTextSettings;
  map?: MapSettings;
  /** Id of the film theme that is applied (Viaje, Boda...). */
  theme?: string | null;
  /** «Juntar fotos verticales»: two consecutive portrait photos that belong together share a scene on a landscape canvas. Absent = off (every older project). */
  pairPortraits?: boolean | null;
  /** «Fotos en 3D automáticas»: the director gives 3D to the photos whose depth has a clear foreground. Absent = off (every older project). */
  depth3dAuto?: boolean | null;
  /** «Seguir la estructura de la canción»: the cuts follow the sections of the music (shorter shots in the loud parts, cuts on the section changes). Absent = off. */
  followSongStructure?: boolean;
  /** «Empezar desde cero»: a film the person makes by hand. It may have no scenes, and new scenes join with a plain fade. Absent = an automatic film. */
  manual?: boolean;
  /** The default mode of every motion photo of the film; null or absent = still. */
  motionPhotos?: MotionMode | null;
  /** «Mejores momentos»: whether long videos are trimmed when they are added, and how much is kept. Absent = on (off in a film made by hand), 6 s, one piece. */
  highlights?: HighlightSettings;
}

/** «Recortar los vídeos largos automáticamente». */
export interface HighlightSettings {
  auto?: boolean;
  /** Seconds kept in all (3 to 20). */
  seconds?: number;
  /** Pieces kept (1 to 3). */
  pieces?: number;
}

export interface CreditsSettings {
  enabled: boolean;
  template: string;
  closing: string;
  showMusic: boolean;
  lines: string[];
  duration: number;
}

export interface AutoTextSettings {
  chapterCaptions: boolean;
  captionTemplate: string;
  credits: CreditsSettings;
}

export interface MapSettings {
  mode: 'auto' | 'off';
  style: 'classic' | 'dark' | 'vintage';
  transport: MapTransport;
  onlineTiles: boolean;
  color?: string | null;
  /** The GPS track loaded from a GPX, as [lat, lon] or [lat, lon, unix seconds]. */
  track?: number[][] | null;
}

export interface Project {
  version: number;
  name: string;
  seed: number;
  style: string;
  /** What happens with media of another shape than the film: smart crop, centred crop or bars. Absent = bars. */
  reframe?: ReframeMode | null;
  output: { width: number; height: number; fps: { num: number; den: number }; /** Canvas shape: 16:9, 9:16, 1:1, 4:5, 4:3, 21:9 or custom (read only: the server derives it from the size). */ aspect?: string };
  films: Film[];
}

/** `project.addMedia`: the project, how many scenes really went in and the files left out (a folder added with `skipUnusable`). */
export interface AddMediaReply extends ProjectReply {
  added?: number;
  skipped?: { file: string; reason?: string; message: string }[];
}

/** Why a file with the same name was not taken for a missing one: it is another file, or several could be it. */
export type RelinkDoubt = 'different' | 'several';

export interface ProjectReply {
  project: Project;
  plan: RenderPlan;
  /** Files of the project that are not where they were (project.open, project.relink). */
  missing?: string[];
  /** How many files the project uses, with the missing ones (project.open, project.relink). */
  mediaTotal?: number;
  /** project.open: where a missing file was when the film was saved, if the project names it by another path now. */
  lastPlaces?: Record<string, string>;
  relinked?: number;
  /** project.relink: old path → new path of each file found. */
  found?: Record<string, string>;
  /** project.relink: files with the name of a missing one that were not taken, and why. */
  doubts?: Record<string, RelinkDoubt>;
  notice?: string | null;
  recoveredFrom?: string | null;
  /** project.open of a `.muninn`: what the person must know about the photos and videos of the file (see `PackageState`). */
  package?: PackageState | null;
  /** A `.muninn` project: the undo history it was saved with (see `projectFile.ts`), or null. */
  history?: unknown;
  /** A `.muninn` project: files that had moved and were found again. */
  relocated?: number;
  /** A `.muninn` copy with its photos: the folder they were unpacked to. */
  mediaFolder?: string | null;
}

/** Reply of project.update / project.retime, which the editor calls with `includePlan: false`: the plan comes from preview.prepare. */
export interface EditReply {
  project: Project;
  plan?: RenderPlan;
}

export interface ExcludedItem {
  source: string;
  kind: string;
  reasonCodes: string[];
  reasons: string[];
  duplicateOf?: string | null;
  capturedAt?: string | null;
}

export interface SongInfo {
  file: string;
  title: string;
  artist: string | null;
  duration: number;
  /** Set by the server when the file cannot be used as music (plain Spanish). */
  error?: string | null;
}

export interface TransitionInfo {
  name: string;
  labelEs?: string;
  family?: string;
  /** Absolute path of the mask picture of a luma / displacement transition. */
  mask?: string | null;
  tags: string[];
  weights: Record<Style, number>;
  banned: boolean;
}

export interface PreviewReply {
  plan: RenderPlan;
  audio: string | null;
  /** Set when the mix is being built in the background (call `preview.audio` with it). */
  audioPending?: string | null;
  thumbnails: Record<string, string>;
  /** Set when photos with restoration or colour are being processed in the background (call `preview.photos` with it): they show as they are until then. */
  photosPending?: string | null;
  photosCount?: number;
  /** Files of the project that could not be found. */
  missing?: string[];
}

export type Style = 'soft' | 'travel' | 'energetic';

export interface NewProjectRequest {
  mediaFolder: string;
  songs: string[];
  style: Style;
  seed: number;
  timing?: Timing;
  intro?: 'auto' | 'off';
  name?: string;
  /** Film theme id (see `theme.list`); absent = none. */
  theme?: string | null;
  /** What the film does with its motion photos (default still). */
  motionPhotos?: MotionMode;
  /**
   * «Alargar la película hasta que acabe la música» (app only, never sent to the server): every chosen song plays to its end and the film is fitted
   * to them, instead of ending with the pictures.
   */
  fillMusic?: boolean;
  /** Library id of each chosen song that comes from Muninn's music (app only): a song put back by `fillMusic` keeps its credit. */
  libraryIds?: Record<string, string>;
}

/** «Empezar desde cero» (`project.blank`): an empty film, or the photos of a folder in date order, made by hand. */
export interface BlankProjectRequest {
  /** Its photos and videos go in by capture date, with no automatic editing; null = an empty film. */
  mediaFolder: string | null;
  /** Songs for the music track, in this order; nothing is fitted to them. */
  songs: string[];
  name?: string;
}

export interface Progress {
  task: 'analysis' | 'preview' | 'render' | 'disc' | 'subtitles' | 'audio' | 'library' | 'import' | 'clean' | 'erase' | 'videoErase' | 'separate' | 'photobook' | 'save';
  stage: string;
  done: number;
  total: number;
  current?: string | null;
  fps?: number;
  /** Seconds left, when the task can estimate it (video removal). */
  eta?: number | null;
}

/** Everything the editor needs once a project is loaded and its preview is prepared. */
export interface Loaded {
  project: Project;
  preview: PreviewReply;
  path: string | null;
  request: NewProjectRequest | null;
  /** Files the server could not use when creating the film (`project.new` reply `skipped`), with the reason in plain Spanish. */
  skipped?: { file: string; reason?: string; message: string }[];
  missing?: string[];
  mediaTotal?: number;
  lastPlaces?: Record<string, string>;
  /** Set when the project was rebuilt from the last saved copy: a calm one-time notice for the editor. */
  notice?: string | null;
  recoveredFrom?: string | null;
  /** A `.muninn`: what happened to the photos and videos inside it (a dialog when it opens, and a line in «Fichero del proyecto»). */
  package?: PackageState | null;
  /** The undo history saved in a `.muninn` (restored by the editor's session). */
  history?: unknown;
  /** This film with one more section, just made or picked: the editor opens on it (`preview` is its), as a step to undo (`lib/sections.ts`). */
  added?: { document: Project; section: string } | null;
  /** How long the whole film is when it has several sections (`preview` only knows one of them). */
  seconds?: number | null;
}
