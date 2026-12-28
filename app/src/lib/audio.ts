import { getLocale, t } from './i18n';
import { mapClip } from './edit';
import type { AudioClip, AudioTrack, AudioTrackKind, Clip, Ducking, Film, Project, Song, SubtitleCue, SubtitlePreset, SubtitleTrack, VolumePoint } from './types';

/** Pure edits of the soundtrack (tracks, clips, music, ducking, subtitles). Every function returns a new project. */

/** The name of a track in the active language. */
export function trackLabel(kind: AudioTrackKind): string {
  return kind === 'music' ? t('audio.track.music') : kind === 'original' ? t('audio.track.original') : kind === 'voice' ? t('audio.track.voice') : t('audio.track.effects');
}

/** Lanes under the preview, top to bottom (the music lane has its own component). */
export const LANE_KINDS: AudioTrackKind[] = ['voice', 'effects', 'original'];

export const DUCK_LEVELS = {
  soft: { ratio: 4, threshold: 0.04 },
  normal: { ratio: 12, threshold: 0.015 },
  strong: { ratio: 20, threshold: 0.008 },
} as const;

export type DuckLevel = keyof typeof DUCK_LEVELS;

/** The voice enhancements, by id; the label is looked up when drawn. */
export const PRESETS = [{ id: 'voice-clear' }, { id: 'warm' }] as const;

/** The name of a voice enhancement in the active language. */
export function presetLabel(id: 'voice-clear' | 'warm'): string {
  return id === 'warm' ? t('audio.enhance.warmVoice') : t('audio.enhance.clear');
}

export function trackOf(film: Film, kind: AudioTrackKind): AudioTrack | undefined {
  return film.tracks.audio.find((t) => t.kind === kind);
}

function withFilm(project: Project, change: (film: Film) => Film): Project {
  const film = project.films[0];
  return film ? { ...project, films: [change(film), ...project.films.slice(1)] } : project;
}

function newTrack(kind: AudioTrackKind): AudioTrack {
  return { id: kind, kind, volume: 1, songs: [], clips: [] };
}

/** Changes the track of a kind, creating it when the film does not have one yet. */
export function withTrack(project: Project, kind: AudioTrackKind, change: (track: AudioTrack) => AudioTrack): Project {
  return withFilm(project, (film) => {
    const found = film.tracks.audio.some((t) => t.kind === kind);
    const audio = found ? film.tracks.audio.map((t) => (t.kind === kind ? change(t) : t)) : [...film.tracks.audio, change(newTrack(kind))];
    return { ...film, tracks: { ...film.tracks, audio } };
  });
}

export function allClips(film: Film): AudioClip[] {
  return film.tracks.audio.flatMap((t) => t.clips ?? []);
}

export function nextClipId(film: Film, prefix: string): string {
  const used = new Set(allClips(film).map((c) => c.id));
  for (let i = 1; ; i++) {
    const id = `${prefix}${i}`;
    if (!used.has(id)) {
      return id;
    }
  }
}

export function addClip(project: Project, kind: 'voice' | 'effects', clip: AudioClip): Project {
  return withTrack(project, kind, (t) => ({ ...t, clips: [...(t.clips ?? []), clip] }));
}

export function updateClip(project: Project, clipId: string, patch: Partial<AudioClip>): Project {
  const film = project.films[0];
  if (!film || !allClips(film).some((c) => c.id === clipId)) {
    return project;
  }
  return withFilm(project, (f) => ({ ...f, tracks: { ...f.tracks, audio: f.tracks.audio.map((t) => (t.clips?.some((c) => c.id === clipId) ? { ...t, clips: t.clips.map((c) => (c.id === clipId ? { ...c, ...patch } : c)) } : t)) } }));
}

export function removeClip(project: Project, clipId: string): Project {
  return withFilm(project, (f) => ({ ...f, tracks: { ...f.tracks, audio: f.tracks.audio.map((t) => (t.clips?.some((c) => c.id === clipId) ? { ...t, clips: t.clips.filter((c) => c.id !== clipId) } : t)) } }));
}

/** Moves a clip to another start (never before 0 and never past the end of the film). */
export function moveClip(project: Project, clipId: string, start: number, filmSeconds: number): Project {
  const clip = allClips(project.films[0]!).find((c) => c.id === clipId);
  if (!clip) {
    return project;
  }
  const latest = Math.max(0, filmSeconds - Math.min(clip.duration, 0.5));
  return updateClip(project, clipId, { start: Math.round(Math.min(latest, Math.max(0, start)) * 100) / 100 });
}

export function setTrack(project: Project, kind: AudioTrackKind, patch: Partial<AudioTrack>): Project {
  return withTrack(project, kind, (t) => ({ ...t, ...patch }));
}

export function setDucking(project: Project, patch: Partial<Ducking>): Project {
  return withFilm(project, (f) => ({ ...f, ducking: { ...f.ducking, ...patch } }));
}

/** The film's level for the music while a video scene plays (1 = unchanged). */
export function musicUnderVideoOf(film: Film): number {
  return clamp01(film.musicUnderVideo ?? 1);
}

/** The level a video scene really uses: its own when it has one, else the film's. */
export function sceneMusicLevel(film: Film, clip: Clip): number {
  return clip.musicUnderVideo == null ? musicUnderVideoOf(film) : clamp01(clip.musicUnderVideo);
}

export function setMusicUnderVideo(project: Project, level: number): Project {
  return withFilm(project, (f) => ({ ...f, musicUnderVideo: clamp01(level) }));
}

/** Sets the music level of one video scene; null goes back to "as in the film". */
export function setSceneMusicLevel(project: Project, clipId: string, level: number | null): Project {
  return mapClip(project, clipId, (c) => {
    if (level === null) {
      const { musicUnderVideo: _own, ...rest } = c;
      return rest;
    }
    return { ...c, musicUnderVideo: clamp01(level) };
  });
}

function clamp01(v: number): number {
  return Number.isFinite(v) ? Math.min(1, Math.max(0, v)) : 1;
}

export function duckLevel(film: Film): DuckLevel {
  const d = film.ducking;
  if (!d?.ratio) {
    return 'normal';
  }
  const found = (Object.keys(DUCK_LEVELS) as DuckLevel[]).find((k) => DUCK_LEVELS[k].ratio === d.ratio);
  return found ?? 'normal';
}

/** Changes a song. How it sounds (volume, fades) goes for the repeats that fill a fixed photo time too: they are the same song. */
export function updateSong(project: Project, index: number, patch: Partial<Song>): Project {
  const sound = !Object.keys(patch).some((k) => !['volume', 'fadeIn', 'fadeOut'].includes(k));
  return withTrack(project, 'music', (t) => {
    const song = t.songs[index];
    const same = (s: Song): boolean => sound && !!s.repeat && s.file === song?.file && (s.in ?? 0) === (song.in ?? 0);
    return { ...t, songs: t.songs.map((s, i) => (i === index || same(s) ? { ...s, ...patch } : s)) };
  });
}

/** The song from another second of its file (`length` seconds long). Its loop goes when it would begin before it. */
export function songFrom(song: Song, start: number, length: number): Partial<Song> {
  return { in: start, duration: Math.max(1, Math.min(song.duration, length - start)), loop: song.loop && song.loop.start < start ? null : song.loop };
}

/** The song for these seconds, which are the person's: the pictures take its time. */
export function songLasting(seconds: number): Partial<Song> {
  return { duration: seconds, whole: true };
}

/** «Repetir un tramo»: the middle half of the song goes round again and it lasts longer; or no loop. */
export function songLoop(song: Song, on: boolean): Partial<Song> {
  const start = song.in ?? 0;
  return on ? { loop: { start: Math.round((start + song.duration * 0.25) * 10) / 10, end: Math.round((start + song.duration * 0.75) * 10) / 10 }, duration: Math.round(song.duration * 1.6 * 10) / 10 } : { loop: null };
}

// ---- voice and sounds ----

/** A piece of voice at a second of the film. */
export function newVoice(film: Film, sound: { file: string; duration: number } & Partial<AudioClip>, at: number): AudioClip {
  return { id: nextClipId(film, 'v'), start: Math.round(Math.max(0, at) * 100) / 100, volume: 1, fadeIn: 0.03, fadeOut: 0.12, ...sound };
}

/** Between two files added at once, seconds. */
export const VOICE_GAP = 0.5;

/** A sound of the library at a second of the film. */
export function newEffect(film: Film, sound: AudioClip, at: number): AudioClip {
  return { ...sound, id: nextClipId(film, 'e'), start: Math.round(at * 100) / 100 };
}

// ---- envelopes ----

export function sortedPoints(points: VolumePoint[] | undefined): VolumePoint[] {
  return [...(points ?? [])].sort((a, b) => a.time - b.time);
}

export function gainAt(points: VolumePoint[] | undefined, time: number): number {
  const p = sortedPoints(points);
  if (p.length === 0) {
    return 1;
  }
  if (time <= p[0]!.time) {
    return p[0]!.gain;
  }
  for (let i = 0; i < p.length - 1; i++) {
    const a = p[i]!;
    const b = p[i + 1]!;
    if (time < b.time) {
      return a.gain + ((b.gain - a.gain) * (time - a.time)) / Math.max(0.001, b.time - a.time);
    }
  }
  return p[p.length - 1]!.gain;
}

/** Adds a keyframe (replacing one that is very close); a first point also adds the end so the line has two. */
export function addPoint(points: VolumePoint[] | undefined, time: number, gain: number, length: number): VolumePoint[] {
  const t = Math.round(Math.min(length, Math.max(0, time)) * 100) / 100;
  const g = Math.round(Math.min(2, Math.max(0, gain)) * 100) / 100;
  const base = sortedPoints(points).filter((p) => Math.abs(p.time - t) > 0.15);
  const next = [...base, { time: t, gain: g }].sort((a, b) => a.time - b.time);
  if (next.length === 1) {
    return [{ time: 0, gain: 1 }, ...(t > 0.1 ? next : []), { time: length, gain: 1 }].sort((a, b) => a.time - b.time);
  }
  return next;
}

// ---- subtitles ----

/** A film without subtitles gets a track in the language of the window: its first lines are written by hand. */
export function setSubtitles(project: Project, change: (s: SubtitleTrack) => SubtitleTrack): Project {
  return withFilm(project, (f) => ({ ...f, subtitles: change(f.subtitles ?? { enabled: true, language: getLocale(), cues: [] }) }));
}

/** What was heard takes the place of the subtitles there were, with the language it was heard in: the track may have had another one. */
export function heardSubtitles(project: Project, language: string, cues: SubtitleCue[]): Project {
  return setSubtitles(project, (s) => ({ ...s, enabled: true, language, cues }));
}

/** A look of the subtitles with what goes with it. */
export function subtitlePreset(preset: SubtitlePreset): NonNullable<SubtitleTrack['style']> {
  return { preset, highlight: preset === 'karaoke', background: preset === 'box' };
}

export function subtitlePresetOf(style: NonNullable<SubtitleTrack['style']>): SubtitlePreset {
  return style.preset ?? (style.highlight ? 'karaoke' : style.background === false ? 'classic' : 'box');
}

export function updateCue(project: Project, id: string, patch: Partial<SubtitleCue>): Project {
  return setSubtitles(project, (s) => ({ ...s, cues: s.cues.map((c) => (c.id === id ? { ...c, ...patch } : c)) }));
}

export function removeCue(project: Project, id: string): Project {
  return setSubtitles(project, (s) => ({ ...s, cues: s.cues.filter((c) => c.id !== id) }));
}

export function addCue(project: Project, at: number): Project {
  return setSubtitles(project, (s) => {
    let n = 1;
    while (s.cues.some((c) => c.id === `s${n}`)) {
      n++;
    }
    const cue: SubtitleCue = { id: `s${n}`, start: Math.round(at * 10) / 10, end: Math.round((at + 2.5) * 10) / 10, text: t('text.panel.placeholder') };
    return { ...s, cues: [...s.cues, cue].sort((a, b) => a.start - b.start) };
  });
}

/** Text that changed by hand loses its word times (they no longer match). */
export function editCueText(project: Project, id: string, text: string): Project {
  return updateCue(project, id, { text, words: [] });
}

export function cueAt(film: Film, time: number): SubtitleCue | null {
  const s = film.subtitles;
  if (!s || s.enabled === false) {
    return null;
  }
  return s.cues.find((c) => time >= c.start && time < c.end) ?? null;
}

/** Credit lines the film needs (CC BY music and sounds), once each. */
export function creditLines(film: Film): string[] {
  const lines: string[] = [];
  const add = (c?: string | null): void => {
    if (c && c.trim() && !lines.includes(c)) {
      lines.push(c);
    }
  };
  for (const t of film.tracks.audio) {
    t.songs.forEach((s) => add(s.credit));
    [...(t.clips ?? [])].sort((a, b) => a.start - b.start).forEach((c) => add(c.credit));
  }
  return lines;
}

/** Visual hint of a track's state for the lanes. */
export function trackAudible(film: Film, track: AudioTrack): boolean {
  const anySolo = film.tracks.audio.some((t) => t.solo && !t.muted);
  return !track.muted && (!anySolo || !!track.solo);
}
