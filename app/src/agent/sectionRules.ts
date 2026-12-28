// The sections of a film, for the agent. They are told by their position, from 1, as the agent sees them.
import { duplicateClips, pasteClips, sceneItems } from '@/lib/edit';
import { addFilms, moveScenes, moveSection, putBack, removeSection, renameSection, viewOf } from '@/lib/sections';
import type { Film, Project } from '@/lib/types';
import { sceneIds } from './common';
import { type Arrange, RuleError } from './rule';

function sectionAt(document: Project, position: unknown): Film {
  const film = document.films[Number(position ?? 1) - 1];
  if (!film) {
    throw new RuleError('no-section');
  }
  return film;
}

/** The films of another project after the sections there are (`sectionJob.ts` does the same with one just made). */
const add: Arrange = (document, args) => ({ document: addFilms(document, args.film as Project).doc });

const rename: Arrange = (document, args) => {
  const title = String(args.title).trim();
  if (!title) {
    throw new RuleError('empty-value', { name: 'title' });
  }
  return { document: renameSection(document, sectionAt(document, args.section).id, title) };
};

const move: Arrange = (document, args) => {
  const film = sectionAt(document, args.section);
  const position = Number(args.position);
  if (position < 1 || position > document.films.length) {
    throw new RuleError('bad-position', { count: document.films.length });
  }
  return { document: moveSection(document, film.id, position - 1 - document.films.indexOf(film)) };
};

const remove: Arrange = (document, args) => {
  const film = sectionAt(document, args.section);
  if (document.films.length === 1) {
    throw new RuleError('last-section');
  }
  return { document: removeSection(document, film.id) };
};

const moveScenesTo: Arrange = (document, args) => {
  const from = sectionAt(document, args.section);
  const to = sectionAt(document, args.toSection);
  const ids = sceneIds(from, args.scenes);
  if (from === to) {
    throw new RuleError('same-section');
  }
  const next = moveScenes(document, from.id, ids, to.id);
  if (!next) {
    throw new RuleError('all-scenes');
  }
  return { document: next, fit: [from.id, to.id] };
};

/** Copies of some scenes with what hangs on them: after the last of them, or where they are asked to go. */
const copyScenes: Arrange = (document, args) => {
  const from = sectionAt(document, args.section);
  const to = args.toSection === undefined || args.toSection === null ? from : sectionAt(document, args.toSection);
  const ids = sceneIds(from, args.scenes);
  const after = typeof args.after === 'string' ? sceneIds(to, [args.after])[0]! : null;
  const view = viewOf(document, to.id);
  const made =
    from === to && after === null
      ? duplicateClips(view, ids)
      : pasteClips(view, from.tracks.visual.filter((c) => ids.includes(c.id)), after, sceneItems(from, ids));
  return { document: putBack(document, to.id, made.project), fit: [to.id] };
};

export const SECTION_RULES: Readonly<Record<string, Arrange>> = {
  'section.add': add,
  'section.rename': rename,
  'section.move': move,
  'section.remove': remove,
  'section.move_scenes': moveScenesTo,
  'scene.copy': copyScenes,
};
