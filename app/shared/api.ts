// Contract between the Electron preload (window.muninn) and the UI. Kept narrow on purpose: the UI cannot reach Node or the file system.

export const RPC_METHODS = [
  'server.info',
  'project.new',
  'project.open',
  'project.save',
  'project.retime',
  'preview.prepare',
  'media.list',
  'media.thumbnail',
  'render.start',
  'render.cancel',
  'media.songs',
  'media.waveform',
  'media.info',
  'transition.list',
  'project.update',
  'project.excluded',
  'project.addMedia',
  'disc.estimate',
  'disc.start',
  'disc.cancel',
] as const;

export type RpcMethod = (typeof RPC_METHODS)[number];

export interface RpcEvent {
  method: 'progress' | 'log';
  params: Record<string, unknown>;
}

export interface RecentProject {
  path: string;
  name: string;
  openedAt: number;
}

export interface PathInfo {
  path: string;
  kind: 'folder' | 'audio' | 'project' | 'photo' | 'video' | 'other';
}

export interface AppInfo {
  version: string;
  /** Hardware H.264 encoder to use for exports, if the machine has one. */
  hw: 'nvenc' | null;
  home: string;
}

export interface MuninnApi {
  /** Calls the .NET server. `callId` identifies the call so it can be cancelled. */
  call<T = unknown>(method: RpcMethod, params: unknown, callId: number): Promise<T>;
  cancel(callId: number): void;
  onEvent(listener: (event: RpcEvent) => void): () => void;
  appInfo(): Promise<AppInfo>;
  pickFolder(): Promise<string | null>;
  pickSongs(): Promise<string[]>;
  pickProject(): Promise<string | null>;
  pickPhotos(): Promise<string[]>;
  pickIsoPath(defaultName: string): Promise<string | null>;
  /** A fresh path for the project file of a new film, in the user's Muninn folder. */
  defaultProjectPath(name: string): Promise<string>;
  pickProjectSavePath(defaultName: string): Promise<string | null>;
  pickExportPath(defaultName: string): Promise<string | null>;
  /** Classifies dropped paths (folder, song, project). */
  classify(paths: string[]): Promise<PathInfo[]>;
  pathForFile(file: File): string;
  showInFolder(path: string): void;
  recent: {
    list(): Promise<RecentProject[]>;
    add(entry: { path: string; name: string }): Promise<void>;
    remove(path: string): Promise<void>;
  };
}

declare global {
  interface Window {
    muninn: MuninnApi;
  }
}
