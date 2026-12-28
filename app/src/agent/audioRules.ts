// The voices, the sounds, the mix and the subtitles of a film, for the agent: what the tabs of the sound panel do.
import {
  addClip,
  addCue,
  allClips,
  creditLines,
  DUCK_LEVELS,
  duckLevel,
  type DuckLevel,
  editCueText,
  heardSubtitles,
  musicUnderVideoOf,
  newEffect,
  newVoice,
  removeClip,
  removeCue,
  setDucking,
  setMusicUnderVideo,
  setSubtitles,
  setTrack,
  sortedPoints,
  subtitlePreset,
  subtitlePresetOf,
  trackAudible,
  trackOf,
  updateClip,
  updateCue,
  VOICE_GAP,
} from '@/lib/audio';
import { eqIsFlat, fullEq, moveEqHandle, setBandQ } from '@/lib/eq';
import { t } from '@/lib/i18n';
import type { AudioClip, AudioEq, AudioTrackKind, Film, Project, SubtitleCue, SubtitlePreset, SubtitleTrack, VolumePoint } from '@/lib/types';
import { compact, filmOf, short, teller } from './common';
import { type Read, type Rule, RuleError, type RuleResult } from './rule';

/** Nothing here moves the pictures: the engine has nothing to fit. */
const alone = (project: Project): RuleResult => ({ project, step: { kind: 'none' } });

/** A second of the film where something is to begin. After the end nobody would hear or read it. */
function inside(at: number, args: Record<string, unknown>): number {
  const seconds = Number(args.filmSeconds);
  if (!(at >= 0 && at < seconds)) {
    throw new RuleError('outside-film', { at: short(at, 2), seconds: short(seconds, 1) });
  }
  return at;
}

function pieceOf(film: Film, id: unknown): AudioClip {
  const clip = allClips(film).find((c) => c.id === id);
  if (!clip) {
    throw new RuleError('no-piece', { piece: String(id) });
  }
  return clip;
}

const isVoice = (clip: AudioClip): boolean => clip.origin === 'speech' || clip.origin === 'recording' || clip.origin === 'import';

// ---- pieces ----

/** Voices one after the other from a second, or a new reading in the place of one that was read by Muninn. */
const placeVoices: Rule = (project, args) => {
  const sounds = args.sounds as (Pick<AudioClip, 'file' | 'duration'> & Partial<AudioClip>)[];
  if (args.insteadOf) {
    const { file, duration, text, voice } = sounds[0]!;
    return alone(updateClip(project, spoken(filmOf(project), args.insteadOf).id, { file, duration, text, voice, in: 0 }));
  }
  let at = Number(args.at);
  for (const sound of sounds) {
    const label = sound.label ?? (sound.origin === 'speech' ? t('audio.lanes.voiceOver') : undefined);
    project = addClip(project, 'voice', newVoice(filmOf(project), { ...sound, ...(label ? { label } : {}) }, inside(at, args)));
    at += sound.duration + VOICE_GAP;
  }
  return alone(project);
};

function spoken(film: Film, id: unknown): AudioClip {
  const clip = pieceOf(film, id);
  if (clip.origin !== 'speech') {
    throw new RuleError('not-spoken', { piece: clip.id });
  }
  return clip;
}

const placeSounds: Rule = (project, args) => {
  for (const at of args.at as number[]) {
    project = addClip(project, 'effects', newEffect(filmOf(project), args.clip as AudioClip, inside(at, args)));
  }
  return alone(project);
};

interface EqArgs {
  preset?: string;
  off?: boolean;
  lowHz?: number;
  lowDb?: number;
  highHz?: number;
  highDb?: number;
  bands?: { band: 1 | 2 | 3; hz?: number; db?: number; width?: number }[];
}

/** The equaliser after moving its handles as asked. */
function equaliser(eq: AudioEq | null | undefined, args: Record<string, unknown>, asked: EqArgs): AudioEq | null {
  if (asked.off) {
    return null;
  }
  const presets = (args.presets as { id: string; eq?: AudioEq | null }[]).filter((p) => p.eq);
  const preset = asked.preset === undefined ? undefined : presets.find((p) => p.id === asked.preset);
  if (asked.preset !== undefined && !preset) {
    throw new RuleError('unknown-option', { name: 'preset', value: asked.preset, known: presets.map((p) => p.id).join(', ') });
  }
  let next = fullEq(preset ? preset.eq : eq);
  if (asked.lowHz !== undefined || asked.lowDb !== undefined) {
    next = moveEqHandle(next, 'low', asked.lowHz ?? next.lowFreq, asked.lowDb ?? next.lowGain);
  }
  for (const band of asked.bands ?? []) {
    const i = (band.band - 1) as 0 | 1 | 2;
    const now = next.bands[i]!;
    next = moveEqHandle(next, i, band.hz ?? now.freq, band.db ?? now.gain);
    next = band.width === undefined ? next : setBandQ(next, i, band.width);
  }
  return asked.highHz === undefined && asked.highDb === undefined ? next : moveEqHandle(next, 'high', asked.highHz ?? next.highFreq, asked.highDb ?? next.highGain);
}

/** The volume drawn over a piece; without points, none. */
function curve(points: { at: number; volume: number }[], clip: AudioClip): VolumePoint[] {
  if (points.length === 1) {
    throw new RuleError('curve-needs-two');
  }
  const after = points.find((p) => p.at > clip.duration + 0.01);
  if (after) {
    throw new RuleError('outside-piece', { at: after.at, seconds: short(clip.duration, 2) });
  }
  return sortedPoints(points.map((p) => ({ time: short(p.at, 2), gain: short(p.volume, 2) })));
}

/** Longest fade of a piece (the editor of the piece ends there). */
const longestFade = (clip: AudioClip): number => Math.max(0.5, Math.min(5, clip.duration / 2));

const change: Rule = (project, args) => {
  const clip = pieceOf(filmOf(project), args.piece);
  const enhance = args.enhance as string | undefined;
  if ((args.clean !== undefined || enhance !== undefined) && !isVoice(clip)) {
    throw new RuleError('voice-only', { piece: clip.id });
  }
  for (const fade of [args.fadeIn, args.fadeOut]) {
    if (typeof fade === 'number' && fade > longestFade(clip)) {
      throw new RuleError('fade-too-long', { seconds: short(longestFade(clip), 1) });
    }
  }
  const patch: Partial<AudioClip> = compact({
    start: typeof args.at === 'number' ? Math.round(inside(args.at, args) * 100) / 100 : undefined,
    volume: args.volume as number | undefined,
    fadeIn: args.fadeIn as number | undefined,
    fadeOut: args.fadeOut as number | undefined,
    label: typeof args.name === 'string' ? args.name.trim() : undefined,
    envelope: args.curve ? curve(args.curve as { at: number; volume: number }[], clip) : undefined,
    denoise: args.clean as boolean | undefined,
  });
  if (enhance !== undefined) {
    patch.enhance = enhance === 'none' ? null : enhance;
  }
  if (args.equalizer) {
    patch.eq = equaliser(clip.eq, args, args.equalizer as EqArgs);
  }
  return alone(updateClip(project, clip.id, patch));
};

const remove: Rule = (project, args) => {
  const ids = (args.pieces as string[]).map((id) => pieceOf(filmOf(project), id).id);
  return alone([...new Set(ids)].reduce(removeClip, project));
};

// ---- the mix ----

interface TrackArgs {
  volume?: number;
  muted?: boolean;
  alone?: boolean;
  clean?: boolean;
  enhance?: string;
  equalizer?: EqArgs;
}

const mix: Rule = (project, args) => {
  for (const kind of ['original', 'music', 'voice', 'effects'] as const) {
    const asked = args[kind] as TrackArgs | undefined;
    if (!asked) {
      continue;
    }
    const patch: Parameters<typeof setTrack>[2] = compact({ volume: asked.volume, muted: asked.muted, solo: asked.alone, denoise: asked.clean });
    if (asked.enhance !== undefined) {
      patch.enhance = asked.enhance === 'none' ? null : asked.enhance;
    }
    if (asked.equalizer) {
      patch.eq = equaliser(trackOf(filmOf(project), kind)?.eq, args, asked.equalizer);
    }
    project = setTrack(project, kind, patch);
  }
  const lower = args.lowerMusic as { on?: boolean; amount?: DuckLevel; forVoices?: boolean; forVideos?: boolean; forEffects?: boolean } | undefined;
  if (lower) {
    const level = lower.amount && DUCK_LEVELS[lower.amount];
    project = setDucking(project, compact({ enabled: lower.on, ratio: level?.ratio, threshold: level?.threshold, voice: lower.forVoices, original: lower.forVideos, effects: lower.forEffects }));
  }
  return alone(typeof args.musicUnderVideos === 'number' ? setMusicUnderVideo(project, args.musicUnderVideos) : project);
};

// ---- subtitles ----

const shortestCue = 0.1;

function timesOf(start: number, end: number, args: Record<string, unknown>): { start: number; end: number } {
  inside(start, args);
  if (end < start + shortestCue) {
    throw new RuleError('subtitle-times', { start: short(start, 2), end: short(end, 2) });
  }
  return { start, end };
}

function wordsOf(text: string): string {
  const clean = text.trim();
  if (!clean) {
    throw new RuleError('empty-value', { name: 'text' });
  }
  return clean;
}

function cueOf(film: Film, id: unknown): SubtitleCue {
  const cue = film.subtitles?.cues.find((c) => c.id === id);
  if (!cue) {
    throw new RuleError('no-subtitle', { subtitle: String(id) });
  }
  return cue;
}

const byTime = (s: SubtitleTrack): SubtitleTrack => ({ ...s, cues: [...s.cues].sort((a, b) => a.start - b.start) });

/** The language goes with the film that is exported: for the first ones it is the one that is said, or none that is known. */
const languageOf = (s: SubtitleTrack, said: unknown): string => (said as string | undefined) ?? (s.cues.length > 0 ? s.language : undefined) ?? 'und';

const writeCues: Rule = (project, args) => {
  if (args.insteadOfAll) {
    project = setSubtitles(project, (s) => ({ ...s, cues: [] }));
  }
  project = setSubtitles(project, (s) => ({ ...s, language: languageOf(s, args.language) }));
  for (const line of args.lines as { start: number; end: number; text: string }[]) {
    const times = timesOf(line.start, line.end, args);
    const known = new Set((filmOf(project).subtitles?.cues ?? []).map((c) => c.id));
    project = addCue(project, line.start);
    const id = filmOf(project).subtitles!.cues.find((c) => !known.has(c.id))!.id;
    project = updateCue(editCueText(project, id, wordsOf(line.text)), id, times);
  }
  return alone(setSubtitles(project, byTime));
};

const changeCues: Rule = (project, args) => {
  for (const asked of args.changes as { subtitle: string; start?: number; end?: number; text?: string }[]) {
    const cue = cueOf(filmOf(project), asked.subtitle);
    if (asked.text !== undefined && asked.text !== cue.text) {
      project = editCueText(project, cue.id, wordsOf(asked.text));
    }
    const times = { start: asked.start ?? cue.start, end: asked.end ?? cue.end };
    if (times.start !== cue.start || times.end !== cue.end) {
      project = updateCue(project, cue.id, { ...timesOf(times.start, times.end, args), words: [] });
    }
  }
  return alone(setSubtitles(project, byTime));
};

const removeCues: Rule = (project, args) => {
  const film = filmOf(project);
  if (args.all) {
    return alone(film.subtitles ? setSubtitles(project, (s) => ({ ...s, cues: [] })) : project);
  }
  return alone([...new Set(args.subtitles as string[])].reduce((p, id) => removeCue(p, cueOf(film, id).id), project));
};

/** What Muninn has heard, in the place of the subtitles there were. */
const heardCues: Rule = (project, args) => alone(heardSubtitles(project, args.language as string, args.cues as SubtitleCue[]));

const styleCues: Rule = (project, args) => {
  const film = filmOf(project);
  if (!film.subtitles?.cues.length) {
    throw new RuleError('no-subtitles');
  }
  const look = args.look as SubtitlePreset | undefined;
  return alone(
    setSubtitles(project, (s) => ({
      ...s,
      ...compact({ enabled: args.shown as boolean | undefined, burn: args.burnedIn as boolean | undefined, language: args.language as string | undefined }),
      style: { ...s.style, ...(look ? subtitlePreset(look) : {}), ...compact({ position: args.position as 'bottom' | 'top' | undefined, size: args.size as number | undefined }) },
    })),
  );
};

export const AUDIO_RULES: Readonly<Record<string, Rule>> = {
  'voice.place': placeVoices,
  'sound.place': placeSounds,
  'audio.change': change,
  'audio.remove': remove,
  'audio.mix': mix,
  'subtitles.write': writeCues,
  'subtitles.change': changeCues,
  'subtitles.remove': removeCues,
  'subtitles.heard': heardCues,
  'subtitles.style': styleCues,
};

// ---- what the agent reads ----

const eqView = (eq: AudioEq | null | undefined): object | undefined => {
  if (eqIsFlat(eq)) {
    return undefined;
  }
  const full = fullEq(eq);
  return { lowHz: full.lowFreq, lowDb: full.lowGain, bands: full.bands.map((b, i) => ({ band: i + 1, hz: b.freq, db: b.gain, width: b.q })), highHz: full.highFreq, highDb: full.highGain };
};

/** The pieces of voice and sound in the order they begin: all of them a few at a time, or some of them. */
const pieces: Read = (project, args) => {
  const film = filmOf(project);
  const told = teller(film, args.typed);
  const end = Number(args.filmSeconds);
  const wanted = args.pieces as string[] | undefined;
  const all = film.tracks.audio.flatMap((track) => (track.clips ?? []).map((clip) => ({ clip, kind: track.kind }))).sort((a, b) => a.clip.start - b.clip.start);
  const list = wanted ? all.filter((x) => wanted.includes(x.clip.id)) : all;
  const from = Number(args.fromPosition ?? 1) - 1;
  const most = Number(args.most ?? 50);
  const voices = all.filter((x) => x.kind === 'voice').map((x) => x.clip);
  return {
    count: list.length,
    next: from + most < list.length ? from + most + 1 : null,
    pieces: list.slice(from, from + most).map(({ clip, kind }) => {
      const past = clip.start + clip.duration - end;
      const over = kind === 'voice' ? voices.filter((o) => o !== clip && o.start < clip.start + clip.duration && clip.start < o.start + o.duration).map((o) => o.id) : [];
      return compact({
        id: clip.id,
        track: kind,
        name: clip.label ? told(clip.label, `label/${clip.id}`) : undefined,
        made: clip.origin,
        file: clip.file,
        start: short(clip.start, 2),
        seconds: short(clip.duration, 2),
        says: clip.text ? told(clip.text, `says/${clip.id}`) : undefined,
        voice: clip.voice ?? undefined,
        volume: clip.volume ?? 1,
        fadeIn: clip.fadeIn || undefined,
        fadeOut: clip.fadeOut || undefined,
        curve: clip.envelope?.length ? clip.envelope.map((p) => ({ at: p.time, volume: p.gain })) : undefined,
        equalizer: eqView(clip.eq),
        clean: clip.denoise || undefined,
        enhance: clip.enhance ?? undefined,
        secondsAfterTheEnd: past > 0.05 ? short(past, 1) : undefined,
        silent: trackAudible(film, trackOf(film, kind)!) ? undefined : true,
        overOtherVoices: over.length > 0 ? over : undefined,
      });
    }),
  };
};

const mixView: Read = (project) => {
  const film = filmOf(project);
  const track = (kind: AudioTrackKind): object | undefined => {
    const found = trackOf(film, kind);
    return (
      found &&
      compact({
        volume: kind === 'music' ? undefined : found.volume,
        heard: trackAudible(film, found),
        muted: found.muted || undefined,
        alone: found.solo || undefined,
        clean: found.denoise || undefined,
        enhance: found.enhance ?? undefined,
        equalizer: eqView(found.eq),
      })
    );
  };
  const ducking = film.ducking ?? {};
  return {
    ...compact({ original: track('original'), music: track('music'), voice: track('voice'), effects: track('effects') }),
    lowerMusic: { on: ducking.enabled !== false, amount: duckLevel(film), forVoices: ducking.voice !== false, forVideos: ducking.original !== false, forEffects: !!ducking.effects },
    musicUnderVideos: musicUnderVideoOf(film),
    credits: creditLines(film),
  };
};

const cuesView: Read = (project, args) => {
  const film = filmOf(project);
  const told = teller(film, args.typed);
  const subs = film.subtitles;
  const cues = subs?.cues ?? [];
  const style = subs?.style ?? {};
  const from = Number(args.fromPosition ?? 1) - 1;
  const most = Number(args.most ?? 50);
  // one at a time is on screen: the one that begins while another is there waits, and may not be seen
  const covered = cues.filter((c, i) => cues.slice(0, i).some((o) => o.end > c.start + 0.01)).map((c) => c.id);
  const look = subtitlePresetOf(style);
  return {
    count: cues.length,
    next: from + most < cues.length ? from + most + 1 : null,
    shown: subs ? subs.enabled !== false : false,
    burnedIn: !!subs?.burn,
    language: cues.length > 0 ? subs?.language : undefined,
    look,
    position: style.position ?? 'bottom',
    size: style.size ?? 5.2,
    covered: covered.length > 0 ? covered : undefined,
    // «karaoke» lights up each word as it is said, which needs to know when
    withoutWordTimes: look === 'karaoke' ? cues.filter((c) => !c.words?.length).length || undefined : undefined,
    subtitles: cues.slice(from, from + most).map((c) => ({ id: c.id, start: short(c.start, 2), end: short(c.end, 2), says: told(c.text, `cue/${c.id}`) })),
  };
};

/** The words of a piece that was read by Muninn, to read it again with another voice. */
const spokenText: Read = (project, args) => {
  const clip = spoken(filmOf(project), args.piece);
  return { text: clip.text ?? '', voice: clip.voice ?? null };
};

export const AUDIO_READS: Readonly<Record<string, Read>> = { 'audio.pieces': pieces, 'audio.mix': mixView, 'subtitles.view': cuesView, 'voice.spoken': spokenText };
