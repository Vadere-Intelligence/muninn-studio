// The songs of a film, for the agent. Every change goes through `musicEdit.ts`, as in the app: the film is put together again on the new music.
import { creditLines, songFrom, songLasting, songLoop, updateSong } from '@/lib/audio';
import { musicSongs, removeClips, withoutRepeats } from '@/lib/edit';
import { fadeMusicEnd, FIT_TOLERANCE, fitOnce, fitReport, keepFitted, photosToLeaveOut, repeatMusic, runsPastMusic, setFitScope, songsSeconds, trimMusicTo, wholeSongs } from '@/lib/fitMusic';
import { changeMusic, NEW_MUSIC, NEW_MUSIC_FITTED, notPlayed, songsOf, withAdded, withNotPlayed } from '@/lib/musicEdit';
import { photosHaveNewLengths, voicesAtOnce } from '@/lib/musicNotices';
import { songTitle } from '@/lib/format';
import type { ServerStep } from '@/lib/session';
import type { Film, FitScope, Project, Song, SongInfo } from '@/lib/types';
import { compact, filmOf, short } from './common';
import { type Read, type Rule, RuleError, type RuleResult } from './rule';

/** What the editor does with a change of the songs: `changeMusic`, on a film that nobody has on screen. */
function changed(project: Project, change: (songs: Song[]) => Song[], step?: Parameters<typeof changeMusic>[2]): RuleResult {
  let done: RuleResult = { project, step: { kind: 'none' } };
  changeMusic({ current: () => project, edit: (fn, asked) => (done = { project: fn(project), step: asked as ServerStep }) }, change, step);
  return done;
}

/** The songs of the list, which are those that can be changed: what the engine repeats to fill the film is not one. */
function songsIn(film: Film): Song[] {
  const songs = withoutRepeats(musicSongs(film));
  if (songs.length === 0) {
    throw new RuleError('no-songs');
  }
  return songs;
}

function positions(value: unknown, count: number): number[] {
  const order = Array.isArray(value) ? (value as unknown[]) : [];
  const valid = order.length === count && new Set(order).size === count && order.every((n) => Number.isInteger(n) && (n as number) >= 1 && (n as number) <= count);
  if (!valid) {
    throw new RuleError('bad-order', { count });
  }
  return order as number[];
}

function songAt(film: Film, position: unknown): number {
  const songs = songsIn(film);
  const at = Number(position) - 1;
  if (at >= songs.length && at < musicSongs(film).length) {
    throw new RuleError('song-repeats', { position: Number(position), count: songs.length });
  }
  if (!songs[at]) {
    throw new RuleError('no-song', { position: Number(position), count: songs.length });
  }
  return at;
}

/** The songs of the film in another order: `order` has the present position (from 1) of each song, first the one that is to sound first. */
const reorder: Rule = (project, args) => {
  const songs = songsIn(filmOf(project));
  const order = positions(args.order, songs.length);
  const next = order.map((n) => songs[n - 1]!);
  // the same song twice, one in the place of the other, is no other music
  return changed(project, (now) => (JSON.stringify(next) === JSON.stringify(songs) ? now : next));
};

/** Songs of the person's (`files`, as `media.songs` gives them) and of Muninn's (`library`, as `library.use` does). */
const add: Rule = (project, args) => {
  const files = (args.files as SongInfo[] | undefined) ?? [];
  const songs = [...songsOf(files), ...((args.library as Song[] | undefined) ?? [])];
  const list = withoutRepeats(musicSongs(filmOf(project)));
  const count = list.length;
  const before = args.before === undefined || args.before === null ? count : Number(args.before) - 1;
  if (before > count || before < 0) {
    throw new RuleError('no-song', { position: before + 1, count });
  }
  return changed(project, (now) => {
    const added = withAdded(list, songs).slice(count);
    // put where asked, as when they are dragged there after adding them
    return added.length === 0 ? now : [...list.slice(0, before), ...added, ...list.slice(before)];
  });
};

const remove: Rule = (project, args) => {
  const film = filmOf(project);
  const songs = songsIn(film);
  const gone = new Set((args.songs as number[]).map((n) => songAt(film, n)));
  if (gone.size >= songs.length) {
    throw new RuleError('needs-a-song');
  }
  return changed(project, () => songs.filter((_, i) => !gone.has(i)));
};

/** One song: how loud it is and how it comes in and leaves, which the pictures do not notice, and the part of it that is heard, which they do. */
const set: Rule = (project, args) => {
  const film = filmOf(project);
  const song = songsIn(film)[songAt(film, args.song)]!;
  const at = musicSongs(film).indexOf(song);
  const file = Number(args.fileSeconds) || (song.in ?? 0) + song.duration;
  let next = updateSong(project, at, compact({ volume: args.volume as number | undefined, fadeIn: args.fadeIn as number | undefined, fadeOut: args.fadeOut as number | undefined }));
  const now = (): Song => musicSongs(filmOf(next))[at]!;
  let retime = false;
  const edit = (patch: Partial<Song>): void => {
    next = updateSong(next, at, patch);
    retime = true;
  };
  if (typeof args.from === 'number' && args.from !== (song.in ?? 0)) {
    if (args.from > file - 1) {
      throw new RuleError('song-too-short', { seconds: short(file, 1) });
    }
    edit(songFrom(now(), args.from, file));
  }
  const loop = args.repeat as { start?: number; end?: number; off?: boolean } | undefined;
  if (loop?.off) {
    if (now().loop) {
      edit(songLoop(now(), false));
    }
  } else if (loop) {
    if (!now().loop) {
      edit(songLoop(now(), true));
    }
    const own = now().loop!;
    const wanted = { start: loop.start ?? own.start, end: loop.end ?? own.end };
    if (wanted.start < (now().in ?? 0) || wanted.end < wanted.start + 1 || wanted.end > file + FIT_TOLERANCE) {
      throw new RuleError('wrong-repeat', { from: short(now().in ?? 0, 1), to: short(file, 1) });
    }
    if (wanted.start !== own.start || wanted.end !== own.end) {
      edit({ loop: wanted });
    }
  }
  if (typeof args.seconds === 'number' && args.seconds !== now().duration) {
    if (!now().loop && args.seconds > file - (now().in ?? 0) + FIT_TOLERANCE) {
      throw new RuleError('song-too-short', { seconds: short(file - (now().in ?? 0), 1) });
    }
    edit(songLasting(args.seconds));
  }
  return { project: next, step: retime ? NEW_MUSIC : { kind: 'none' } };
};

// ---- the film and its music ----

const lengthsOf = (args: Record<string, unknown>): ReadonlyMap<string, number> => new Map(((args.lengths as { file: string; duration: number }[] | undefined) ?? []).filter((s) => s.duration > 0).map((s) => [s.file, s.duration]));

const FITS: Readonly<Record<string, (project: Project, film: Film, args: Record<string, unknown>) => RuleResult | null>> = {
  once: (project) => fitOnce(project),
  keep: (project) => keepFitted(project, true),
  'stop-keeping': (project, film) => (film.timing.fitToMusic ? keepFitted(project, false) : { project, step: { kind: 'none' } }),
  'whole-songs': (project, film, args) => {
    const songs = wholeSongs(film, lengthsOf(args));
    return songs && changed(project, () => songs, NEW_MUSIC_FITTED);
  },
  'repeat-music': (project, film) => {
    const songs = repeatMusic(film);
    return songs && changed(project, () => songs, NEW_MUSIC_FITTED);
  },
  'shorten-music': (project, film) => {
    const songs = trimMusicTo(film, fitReport(film).longest);
    return songs && changed(project, () => songs, NEW_MUSIC_FITTED);
  },
  'fade-music': (project, film) => {
    const songs = fadeMusicEnd(film);
    return songs && changed(project, () => songs, { kind: 'update' });
  },
  'leave-photos-out': (project, film) => {
    const ids = photosToLeaveOut(film, fitReport(film).photosToDrop);
    return ids.length > 0 ? { project: removeClips(project, ids), step: { kind: 'update', options: { fitNow: true } } } : null;
  },
};

const fit: Rule = (project, args) => {
  const film = filmOf(project);
  songsIn(film);
  if (film.tracks.visual.length === 0) {
    throw new RuleError('needs-a-scene');
  }
  if (typeof args.givesWay === 'string') {
    const scoped = setFitScope(project, args.givesWay as FitScope);
    if (!args.how) {
      return scoped;
    }
    project = scoped.project;
  }
  const done = FITS[String(args.how)]?.(project, filmOf(project), args);
  if (!done) {
    throw new RuleError('nothing-to-fit');
  }
  return done;
};

/** «Alargar la película»: the songs asked for that the engine left out come back, and the film is as long as all of them. */
const lengthen: Rule = (project, args) => {
  const left = notPlayed(withoutRepeats(args.asked as Song[]), filmOf(project));
  return changed(project, (now) => (left.missing.length > 0 || left.cut ? withNotPlayed(now, left) : now), NEW_MUSIC_FITTED);
};

export const MUSIC_RULES: Readonly<Record<string, Rule>> = {
  'music.reorder': reorder,
  'music.add': add,
  'music.remove': remove,
  'music.set': set,
  'music.fit': fit,
  'music.lengthen': lengthen,
};

// ---- what the agent reads ----

const nameOf = (song: Song): string => song.title?.trim() || songTitle(song.file);

/** How the film and its music go together, after a change of the songs (`asked`: the list it was made for) or as they are. */
const report: Read = (project, args) => {
  const film = filmOf(project);
  const songs = withoutRepeats(musicSongs(film));
  const now = fitReport(film);
  const left = args.asked ? notPlayed(withoutRepeats(args.asked as Song[]), film) : { missing: [], cut: null };
  const whole = wholeSongs(film, lengthsOf(args));
  const past = runsPastMusic(film);
  // the end of a file is not a cut: what is lost has to be heard
  const full = left.cut ? left.cut.duration || (lengthsOf(args).get(left.cut.song.file) ?? Infinity) - (left.cut.song.in ?? 0) : 0;
  const cut = left.cut && full - left.cut.song.duration > 1 ? left.cut.song : null;
  const longer = whole ? songsSeconds(film, whole) - now.musicSeconds : 0;
  return {
    songs: songs.length,
    filmSeconds: short(now.filmSeconds, 1),
    musicSeconds: short(now.musicSeconds, 1),
    endTogether: songs.length > 0 && Math.abs(now.miss) <= Math.max(FIT_TOLERANCE, 1),
    keptFitted: now.active,
    givesWay: now.scope,
    secondsCut: longer > 1 ? short(longer, 1) : undefined,
    leftOut: left.missing.length > 0 ? left.missing.map((s) => compact({ title: nameOf(s), file: s.file, libraryId: s.libraryId ?? undefined })) : undefined,
    cut: cut ? { title: nameOf(cut), seconds: short(cut.duration, 1) } : undefined,
    pastTheMusic: past ? short(past.past, 1) : undefined,
    problem: now.problem === 'none' ? undefined : now.problem,
    shortest: short(now.shortest, 1),
    longest: short(now.longest, 1),
    photosToDrop: now.photosToDrop || undefined,
  };
};

const view: Read = (project) => {
  const film = filmOf(project);
  const track = film.tracks.audio.find((a) => a.kind === 'music');
  const list = withoutRepeats(musicSongs(film));
  let start = 0;
  return {
    songs: musicSongs(film).map((s) => {
      const at = start;
      start += s.duration - (track?.crossfade ?? 0);
      return compact({
        // a repeat has no place in the list
        position: s.repeat ? undefined : list.indexOf(s) + 1,
        title: nameOf(s),
        artist: s.artist || undefined,
        file: s.file,
        library: s.libraryId ?? undefined,
        start: short(at, 1),
        seconds: short(s.duration, 1),
        from: s.in ? short(s.in, 1) : undefined,
        volume: s.volume ?? 1,
        fadeIn: s.fadeIn || undefined,
        fadeOut: s.fadeOut || undefined,
        repeats: s.loop ? { start: s.loop.start, end: s.loop.end } : undefined,
        fixedLength: s.whole || undefined,
        addedToFill: s.repeat || undefined,
      });
    }),
    crossfade: short(track?.crossfade ?? 0, 2),
    credits: creditLines(film),
  };
};

/** What the editor says once after the engine has worked on a film whose songs were changed (`was`: the film before, as it was then). */
const notices: Read = (project, args) => {
  const [was, now] = [args.was as Film, filmOf(project)];
  return { said: [photosHaveNewLengths(was, now) ? 'new-lengths' : null, voicesAtOnce(now) && !voicesAtOnce(was) ? 'voices-at-once' : null].filter((x) => x !== null) };
};

export const MUSIC_READS: Readonly<Record<string, Read>> = { 'music.notices': notices, 'music.report': report, 'music.view': view };
