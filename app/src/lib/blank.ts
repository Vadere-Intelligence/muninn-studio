import type { BlankProjectRequest, Project } from './types';

/** «Empezar desde cero»: what the start screen has chosen so far, as far as a film made by hand cares. */
export interface BlankChoice {
  folder: string | null;
  /** The folder has no photos or videos (it is not offered then). */
  emptyFolder: boolean;
  songs: string[];
  /** «Sin música»: the songs chosen are not used. */
  noMusic: boolean;
  /** Songs that cannot be read: they are left out instead of failing the film. */
  unusable: string[];
}

/** What `project.blank` is asked for: the folder only when it has something to show, the songs that can be read in their order. */
export function blankRequest(choice: BlankChoice): BlankProjectRequest {
  const bad = new Set(choice.unusable);
  return {
    mediaFolder: choice.folder !== null && !choice.emptyFolder ? choice.folder : null,
    songs: choice.noMusic ? [] : choice.songs.filter((s) => !bad.has(s)),
  };
}

/** The line under «Empezar desde cero»: an empty film, or the folder's photos without automatic editing. */
export function blankHintKey(choice: Pick<BlankChoice, 'folder' | 'emptyFolder'>): 'start.blank.hintEmpty' | 'start.blank.hintFolder' {
  return choice.folder !== null && !choice.emptyFolder ? 'start.blank.hintFolder' : 'start.blank.hintEmpty';
}

/** The film has no scene yet: the editor shows how to add them instead of an empty preview. */
export function isEmptyFilm(project: Project): boolean {
  return (project.films[0]?.tracks.visual.length ?? 0) === 0;
}

/** Something to export: at least one scene in some film. */
export function canExport(project: Project): boolean {
  return project.films.some((f) => f.tracks.visual.length > 0);
}

/** A film made by hand («Empezar desde cero») takes a whole folder in the editor: its photos and videos go in by date like any added file. */
export function takesFolders(project: Project): boolean {
  return project.films[0]?.manual === true;
}

/** The files of a folder listing that go into the film, photos and videos together (the server puts them in date order). */
export function folderSources(listing: { photos: string[]; videos: string[] }): string[] {
  return [...listing.photos, ...listing.videos];
}
