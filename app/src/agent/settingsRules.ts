// What a whole section is like, for the agent: its style, its times, its shape and what Muninn does by itself.
import { canvasOf, reframeFor } from '@/lib/canvas';
import { dataLabel } from '@/lib/dataLabels';
import { depth3dAutoOn, depth3dCount } from '@/lib/depth3d';
import { coverFallbackTitle, registerUserLabels, renameWithCover, setTiming, transitionFamily, transitionFamilyLabel, transitionLabel } from '@/lib/edit';
import { highlightSettings, setHighlightSettings } from '@/lib/highlights';
import { isMotionPhoto, setFilmMotionMode } from '@/lib/motion';
import { canvasAllowsPairs, closePortraitNeighbours, PAIR_MAX_GAP_MINUTES, pairsOn } from '@/lib/pair';
import { structureApplies, structureOn } from '@/lib/structure';
import { markTheme } from '@/lib/themes';
import type { MotionMode, ReframeMode, Style, TimeSetting, TransitionInfo } from '@/lib/types';
import { compact, filmOf, short, teller } from './common';
import { type Arrange, type Read, type Rule, RuleError } from './rule';

/** The name of the whole film; that of a film with one section is on its opening slide too, while the person has not written another there. */
const title: Arrange = (document, args) => {
  const name = String(args.title).trim();
  if (!name) {
    throw new RuleError('empty-value', { name: 'title' });
  }
  if (document.films.length > 1) {
    return { document: name === document.name ? document : { ...document, name } };
  }
  const done = renameWithCover(document, name);
  return name === document.name && !done.cover ? { document } : { document: done.project, fit: done.cover ? [document.films[0]!.id] : [] };
};

const theme: Rule = (project, args) => {
  const id = args.theme === 'none' ? null : String(args.theme);
  const next = markTheme(project, id);
  return next === project ? { project, step: { kind: 'none' } } : { project: next, step: { kind: 'update', options: { theme: id ?? 'none' } } };
};

const pace: Rule = (project, args) => {
  const style = args.pace as Style;
  return style === project.style ? { project, step: { kind: 'none' } } : { project: { ...project, style }, step: { kind: 'update', options: { style } } };
};

const times: Rule = (project, args) => {
  const timing = { ...filmOf(project).timing, ...compact({ photoSeconds: args.photoSeconds as TimeSetting | undefined, transitionSeconds: args.transitionSeconds as TimeSetting | undefined }) };
  return { project: setTiming(project, timing), step: { kind: 'retime', timing } };
};

const motionPhotos: Rule = (project, args) => ({ project: setFilmMotionMode(project, args.show as MotionMode), step: { kind: 'update' } });

const longVideos: Rule = (project, args) => ({
  project: setHighlightSettings(project, compact({ auto: args.cut as boolean | undefined, seconds: args.seconds as number | undefined, pieces: args.pieces as number | undefined })),
  step: { kind: 'none' },
});

export const SETTINGS_ARRANGES: Readonly<Record<string, Arrange>> = { 'settings.title': title };

export const SETTINGS_RULES: Readonly<Record<string, Rule>> = {
  'settings.theme': theme,
  'settings.pace': pace,
  'settings.times': times,
  'settings.motion_photos': motionPhotos,
  'settings.long_videos': longVideos,
};

// ---- what the agent reads ----

const view: Read = (project, args) => {
  const film = filmOf(project);
  const told = teller(film, args.typed);
  const intro = film.intro;
  const shown = !!intro && intro.enabled !== false;
  const time = (v: TimeSetting): number | null => (v === 'auto' ? null : v);
  return compact({
    pace: project!.style,
    theme: film.theme ?? undefined,
    shape: canvasOf(project!.output),
    misfit: project!.reframe ?? 'bands',
    photoSeconds: time(film.timing.photoSeconds),
    transitionSeconds: time(film.timing.transitionSeconds),
    pairs: { on: pairsOn(film), possible: canvasAllowsPairs(project!), scenes: film.tracks.visual.filter((c) => c.pair).length, closePhotos: closePortraitNeighbours(film), minutes: PAIR_MAX_GAP_MINUTES },
    depth: { on: depth3dAutoOn(film), photos: depth3dCount(film).all },
    structure: { on: structureOn(film), applies: structureApplies(film) },
    longVideos: (({ auto, seconds, pieces }) => ({ cut: auto, seconds, pieces }))(highlightSettings(film)),
    motionPhotos: film.tracks.visual.some(isMotionPhoto) ? (film.motionPhotos ?? 'still') : undefined,
    opening: { shown, title: shown ? told(intro.place?.trim() || coverFallbackTitle(film) || '', intro.place?.trim() ? 'intro' : 'name') : undefined, subtitle: shown && intro.date ? told(intro.date) : undefined, transition: shown ? intro.transition?.name : undefined, transitionSeconds: shown && intro.transition ? short(intro.transition.duration, 2) : undefined },
  });
};

/** What the engine is to be asked for, with the shape of the film or how what does not fit is cut (`canvas.set`). */
const shape: Read = (project, args) => {
  const current = canvasOf(project!.output);
  const aspect = (args.shape as string | undefined) ?? (current === 'custom' ? '16:9' : current);
  return { aspect, reframe: (args.misfit as ReframeMode | undefined) ?? reframeFor(aspect, project!.reframe) ?? null };
};

/** The transitions by family and the effects of the person, with the names they see. */
const effects: Read = (_project, args) => {
  const mine = args.mine as { id: string; kind: 'transition' | 'effect'; label: string }[];
  registerUserLabels(mine);
  const all = (args.list as TransitionInfo[]).map((t) => ({ id: t.name, name: transitionLabel(t.name), family: t.family ?? transitionFamily(t.name) }));
  const wanted = args.family as string | undefined;
  const families = [...new Set(all.map((t) => t.family))].filter((f) => !wanted || f === wanted || transitionFamilyLabel(f) === wanted);
  if (wanted && families.length === 0) {
    throw new RuleError('no-family', { family: wanted, known: [...new Set(all.map((t) => t.family))].join(', ') });
  }
  return {
    families: families.map((f) => ({ id: f, name: transitionFamilyLabel(f), transitions: all.filter((t) => t.family === f).map(({ id, name }) => ({ id, name })) })),
    mine: mine.map((m) => ({ id: m.id, name: m.label, kind: m.kind })),
  };
};

/** The themes with the names the person sees. */
const themes: Read = (_project, args) => (args.themes as { id: string; name: string; blurb: string; style: string }[]).map((x) => ({ id: x.id, name: dataLabel('theme', x.id, x.name), feels: dataLabel('themeBlurb', x.id, x.blurb), pace: x.style }));

export const SETTINGS_READS: Readonly<Record<string, Read>> = {
  'settings.view': view,
  'settings.shape': shape,
  'settings.themes': themes,
  'effect.list': effects,
};

