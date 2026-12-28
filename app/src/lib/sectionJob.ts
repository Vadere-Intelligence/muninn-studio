import { canvasOf } from './canvas';
import { fullPlaylist } from './fillMusic';
import { baseName } from './format';
import { t } from './i18n';
import { rpc, type CallHandle } from './rpc';
import { sectionLengths } from './sectionInfo';
import { addSection, newSectionName, viewOf } from './sections';
import { arrangeSongs, NEW_MUSIC_FITTED } from './musicEdit';
import type { BlankProjectRequest, EditReply, Loaded, NewProjectRequest, PreviewReply, Progress, Project, ProjectReply } from './types';

/** Where a new section comes from: photos and music as a new film, by hand, or a film saved before (with all its sections). */
export type SectionSource = { film: NewProjectRequest } | { blank: BlankProjectRequest } | { saved: string };

type Skipped = Loaded['skipped'];

/** The film `path` with one more section. Nothing is written: the editor opens on the new one, saves it and can undo it. */
export function makeSection(path: string, source: SectionSource, onProgress: (p: Progress) => void): { promise: Promise<Loaded>; cancel: () => void } {
  let current: { cancel: () => void } = { cancel: () => undefined };
  const step = async <T>(call: CallHandle<T>): Promise<T> => {
    current = call;
    return call.promise;
  };

  /** The film to add, in the shape this one has: both are drawn on the same picture. */
  const make = async (doc: Project): Promise<{ project: Project; skipped?: Skipped }> => {
    const aspect = canvasOf(doc.output);
    const shape = aspect === 'custom' ? {} : { aspect };
    if ('film' in source) {
      const { fillMusic, libraryIds, ...server } = source.film;
      const made = (await step(rpc<ProjectReply>('project.new', { ...server, ...shape }, onProgress))) as ProjectReply & { skipped?: Skipped };
      const songs = fillMusic ? await fullPlaylist(made.project, source.film.songs, libraryIds).catch(() => null) : null;
      const project = songs ? (await step(rpc<EditReply>('project.update', { project: arrangeSongs(made.project, () => songs, true), includePlan: false, ...NEW_MUSIC_FITTED.options }))).project : made.project;
      return { project, skipped: made.skipped };
    }
    if ('blank' in source) {
      const { mediaFolder } = source.blank;
      const name = mediaFolder ? baseName(mediaFolder) : t('sections.defaultName', { number: doc.films.length + 1 });
      return (await step(rpc<ProjectReply>('project.blank', { name, ...source.blank, ...shape }, onProgress))) as ProjectReply & { skipped?: Skipped };
    }
    const { project } = await step(rpc<ProjectReply>('project.open', { path: source.saved }));
    const same = project.output.width === doc.output.width && project.output.height === doc.output.height;
    return { project: same || aspect === 'custom' ? project : (await step(rpc<ProjectReply>('canvas.set', { project, aspect, reframe: doc.reframe ?? undefined, includePlan: false }))).project };
  };

  const promise = (async (): Promise<Loaded> => {
    const opened = await step(rpc<ProjectReply>('project.open', { path }));
    const { project: doc } = opened;
    const { project: made, skipped } = await make(doc);
    let next = doc;
    let section = '';
    for (const film of made.films) {
      const view = viewOf(made, film.id);
      const folder = 'film' in source && source.film.mediaFolder ? baseName(source.film.mediaFolder) : null;
      const name = newSectionName(next, [view.name, folder], t('misc.app.defaultFilmName'), (number) => t('sections.defaultName', { number }));
      const added = addSection(next, view, name);
      next = added.doc;
      section ||= added.id;
    }
    const preview = await step(rpc<PreviewReply>('preview.prepare', { project: viewOf(next, section), width: 960, deferAudio: true }, onProgress));
    const lengths = await sectionLengths(next).catch(() => null);
    return {
      project: doc,
      added: { document: next, section },
      preview,
      path,
      request: null,
      skipped,
      seconds: lengths ? [...lengths.values()].reduce((sum, s) => sum + s, 0) : null,
      missing: opened.missing,
      mediaTotal: opened.mediaTotal,
      lastPlaces: opened.lastPlaces,
      notice: opened.notice,
      recoveredFrom: opened.recoveredFrom,
      package: opened.package ?? null,
      history: opened.history ?? null,
    };
  })();
  return { promise, cancel: () => current.cancel() };
}
