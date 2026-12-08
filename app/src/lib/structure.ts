import { rpc } from '@/lib/rpc';
import type { Film, Project } from '@/lib/types';

/** «Seguir la estructura de la canción»: whether the film's cuts follow the sections of its music. Absent = off (every older project). */
export const structureOn = (film: Film | undefined): boolean => film?.followSongStructure === true;

/** The setting only changes the automatic pace: a fixed photo time or a film fitted to its music keeps its own lengths. */
export const structureApplies = (film: Film | undefined): boolean => !!film && film.timing.photoSeconds === 'auto' && !film.timing.fitToMusic;

type StructureReply = { project: Project };

/** Sets the film's setting and re-fits the film to its music. Returns the new project (the caller adopts it). */
export async function applyStructure(project: Project, enabled: boolean): Promise<Project> {
  return (await rpc<StructureReply>('structure.apply', { project, enabled }).promise).project;
}
