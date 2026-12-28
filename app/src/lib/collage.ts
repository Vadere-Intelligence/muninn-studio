// Edits of a collage scene.
import { collageTemplate, type CollageSpec } from 'muninn-renderer';
import { mapClip } from './edit';
import type { Project } from './types';

export function patchCollage(project: Project, clipId: string, change: Partial<CollageSpec>): Project {
  return mapClip(project, clipId, (c) => (c.collage ? { ...c, collage: { ...c.collage, ...change } } : c));
}

/** Another template keeps the same photos, cycling them when it has more spots. */
export function withTemplate(spec: CollageSpec, templateId: string): Partial<CollageSpec> {
  const cells = Array.from({ length: collageTemplate(templateId).count }, (_, i) => spec.cells[i % spec.cells.length] as CollageSpec['cells'][number]);
  return { template: templateId, cells };
}
