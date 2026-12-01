import type { RenderPlan } from 'muninn-renderer';

export type TimeSetting = 'auto' | number;

export interface Timing {
  photoSeconds: TimeSetting;
  snapToBeat: boolean;
  transitionSeconds: TimeSetting;
}

export interface Clip {
  id: string;
  kind: 'photo' | 'video';
  source: string;
  duration: number;
  why?: string[];
}

export interface Song {
  file: string;
  duration: number;
  title?: string;
}

export interface Film {
  id: string;
  name: string;
  tracks: { visual: Clip[]; audio: { kind: string; songs: Song[] }[] };
  chapters: { title: string; time: number }[];
  timing: Timing;
  intro?: { place?: string; date?: string; enabled?: boolean } | null;
  excluded: { source: string; kind: string; reasons: string[] }[];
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

export interface PreviewReply {
  plan: RenderPlan;
  audio: string | null;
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
  task: 'analysis' | 'preview' | 'render';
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
