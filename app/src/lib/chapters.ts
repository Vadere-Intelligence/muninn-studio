import { editOf, isFrozen, rampIntegral, rampOf, speedOf } from './clipSpeed';
import { mapClip } from './edit';
import { t } from './i18n';
import type { ChapterMark, Clip, Film, Project } from './types';

// The chapters inside a video. A mark is a second of the source file, so it stays on its picture when the scene is trimmed, moved, cut or given another
// speed. Same rules as `FilmChapters` and `VideoFx.OffsetOf` in Muninn.Core, which make the chapters of the exported film and of the disc.

/** Two chapters closer than this (seconds of film) are one. */
export const MIN_GAP = 1;
const SLACK = 0.001;

export interface FilmChapter {
  title: string;
  time: number;
}

/** Second of the source file on screen `offset` seconds after the scene begins; null when the picture is frozen. */
export function sourceTimeAt(clip: Clip, offset: number): number | null {
  if (isFrozen(clip) || clip.duration <= 0) {
    return null;
  }
  const local = Math.min(clip.duration, Math.max(0, offset));
  const forward = editOf(clip).reverse ? clip.duration - local : local;
  const ramp = rampOf(clip);
  return (clip.in ?? 0) + (ramp ? clip.duration * rampIntegral(ramp, forward / clip.duration) : forward * speedOf(clip));
}

/** Seconds after the scene begins when second `sourceTime` of the file is on screen; null when the scene does not show it. */
export function offsetOf(clip: Clip, sourceTime: number): number | null {
  if (isFrozen(clip) || clip.duration <= 0) {
    return null;
  }
  const passed = sourceTime - (clip.in ?? 0);
  const ramp = rampOf(clip);
  let offset = passed / speedOf(clip);
  if (ramp) {
    const area = passed / clip.duration;
    if (area < -SLACK || area > rampIntegral(ramp, 1) + SLACK) {
      return null;
    }
    let low = 0;
    let high = 1;
    for (let i = 0; i < 40; i++) {
      const middle = (low + high) / 2;
      if (rampIntegral(ramp, middle) < area) {
        low = middle;
      } else {
        high = middle;
      }
    }
    offset = high * clip.duration;
  }
  if (editOf(clip).reverse) {
    offset = clip.duration - offset;
  }
  return offset < -SLACK || offset > clip.duration + SLACK ? null : Math.min(clip.duration, Math.max(0, offset));
}

/** The chapters the film really has: the ones of the montage and the ones inside its videos. `starts` is where every scene begins, in film seconds. */
export function filmChapters(film: Film, starts: ReadonlyMap<string, number>): FilmChapter[] {
  const marks: FilmChapter[] = [];
  for (const clip of film.tracks.visual) {
    const start = starts.get(clip.id);
    if (clip.kind !== 'video' || !clip.chapterMarks?.length || start === undefined) {
      continue;
    }
    for (const mark of clip.chapterMarks) {
      const offset = offsetOf(clip, mark.time);
      if (offset !== null) {
        marks.push({ title: mark.title, time: start + offset });
      }
    }
  }
  if (marks.length === 0) {
    return film.chapters;
  }
  marks.sort((a, b) => a.time - b.time);
  let result = [...film.chapters];
  const kept: FilmChapter[] = [];
  for (const mark of marks) {
    const last = kept[kept.length - 1];
    if (last && mark.time - last.time < MIN_GAP) {
      continue;
    }
    kept.push(mark);
    // the film always has a chapter at 0: a mark next to it gives it its name and does not move it
    result = mark.time < MIN_GAP ? result.filter((c) => c.time >= MIN_GAP) : result.filter((c) => c.time <= SLACK || Math.abs(c.time - mark.time) >= MIN_GAP);
  }
  result.push(...kept.map((m) => (m.time < MIN_GAP ? { ...m, time: 0 } : m)));
  if (!result.some((c) => c.time <= SLACK)) {
    result.push({ title: t('tools.chapters.start'), time: 0 });
  }
  return result.sort((a, b) => a.time - b.time);
}

/** «Capítulo N»: the first number no mark of the film uses. */
export function nextMarkTitle(film: Film): string {
  const used = new Set(film.tracks.visual.flatMap((c) => (c.chapterMarks ?? []).map((m) => m.title)));
  let n = 1;
  while (used.has(t('tools.chapters.name', { n }))) {
    n += 1;
  }
  return t('tools.chapters.name', { n });
}

/** Is there room for a chapter `offset` seconds after the scene begins (none of this video closer than `MIN_GAP`)? */
export function canMarkAt(clip: Clip, offset: number | null): boolean {
  if (offset === null || sourceTimeAt(clip, offset) === null) {
    return false;
  }
  return !(clip.chapterMarks ?? []).some((m) => {
    const other = offsetOf(clip, m.time);
    return other !== null && Math.abs(other - offset) < MIN_GAP;
  });
}

function withMarks(project: Project, clipId: string, change: (marks: ChapterMark[]) => ChapterMark[]): Project {
  return mapClip(project, clipId, (c) => {
    const next = change(c.chapterMarks ?? []).sort((a, b) => a.time - b.time);
    return { ...c, chapterMarks: next.length > 0 ? next : null };
  });
}

/** Puts a chapter `offset` seconds after the scene begins. The project comes back as it was when there is no room. */
export function addMark(project: Project, clipId: string, offset: number, title: string): Project {
  const clip = project.films[0]?.tracks.visual.find((c) => c.id === clipId);
  const time = clip && clip.kind === 'video' && canMarkAt(clip, offset) ? sourceTimeAt(clip, offset) : null;
  return time === null ? project : withMarks(project, clipId, (marks) => [...marks, { time: Math.round(time * 1000) / 1000, title }]);
}

/** Names a chapter; an empty name changes nothing. */
export function renameMark(project: Project, clipId: string, time: number, title: string): Project {
  const clean = title.trim();
  return clean ? withMarks(project, clipId, (marks) => marks.map((m) => (m.time === time ? { ...m, title: clean } : m))) : project;
}

export function removeMark(project: Project, clipId: string, time: number): Project {
  return withMarks(project, clipId, (marks) => marks.filter((m) => m.time !== time));
}
