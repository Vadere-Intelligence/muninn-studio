import type { Look, MapSpec, RenderPlan, TextItem } from 'muninn-renderer';

export type { Look, MapSpec, TextItem };

export type TimeSetting = 'auto' | number;

export interface Timing {
  photoSeconds: TimeSetting;
  snapToBeat: boolean;
  transitionSeconds: TimeSetting;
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
}

export interface Transition {
  name: string;
  duration: number;
  params?: Record<string, unknown>;
  locked?: boolean;
}

export interface Clip {
  id: string;
  kind: 'photo' | 'video' | 'map';
  source: string;
  sourceWidth: number;
  sourceHeight: number;
  in?: number;
  duration: number;
  fit: 'cover' | 'contain-blur';
  kenBurns?: KenBurns | null;
  look?: Look | null;
  transition?: Transition | null;
  hasAudio?: boolean;
  volume?: number;
  locked?: boolean;
  durationLocked?: boolean;
  why?: string[];
  /** Map clips only. */
  map?: MapSpec | null;
  place?: { name: string; region?: string | null; country?: string | null; lat?: number | null; lon?: number | null } | null;
  takenAt?: string | null;
}

export interface Song {
  file: string;
  in?: number;
  duration: number;
  title?: string;
  artist?: string | null;
  bpm?: number;
}

export interface AudioTrack {
  id: string;
  kind: 'music' | 'original' | 'voice';
  volume: number;
  songs: Song[];
  crossfade?: number;
}

export interface Intro {
  enabled?: boolean;
  place?: string | null;
  date?: string | null;
  duration?: number;
  backdrop?: string | null;
  transition?: Transition | null;
  locked?: boolean;
}

export interface ExcludedMedia {
  source: string;
  kind: string;
  reasons: string[];
}

export interface Film {
  id: string;
  name: string;
  tracks: { visual: Clip[]; audio: AudioTrack[] };
  chapters: { title: string; time: number }[];
  timing: Timing;
  intro?: Intro | null;
  look?: Look | null;
  excluded: ExcludedMedia[];
  textItems?: TextItem[];
  autoText?: AutoTextSettings;
  map?: MapSettings;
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
  transport: 'car' | 'plane' | 'walk' | 'train' | 'boat' | 'dot';
  onlineTiles: boolean;
}

export interface Project {
  version: number;
  name: string;
  seed: number;
  style: string;
  output: { width: number; height: number; fps: { num: number; den: number } };
  films: Film[];
}

export interface ProjectReply {
  project: Project;
  plan: RenderPlan;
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
}

export interface TransitionInfo {
  name: string;
  labelEs?: string;
  family?: string;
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
}

export interface Progress {
  task: 'analysis' | 'preview' | 'render' | 'disc';
  stage: string;
  done: number;
  total: number;
  current?: string | null;
  fps?: number;
}

/** Everything the editor needs once a project is loaded and its preview is prepared. */
export interface Loaded {
  project: Project;
  preview: PreviewReply;
  path: string | null;
  request: NewProjectRequest | null;
}
