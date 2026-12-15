/**
 * The big photo editor: which scenes it opens on and how a double click on the scene strips finds its scene.
 *
 * The editor itself is a mode of the editor screen (the preview and the scene's inspector take the whole window), so that the same
 * player and the same panels are used; this module keeps the decisions that can be tested without a browser.
 */
export interface EditableClip {
  id: string;
  kind: string;
}

/** Only photos open in it (videos, maps and collages have nothing to retouch there). */
export function canEditPhoto(clip: EditableClip | null | undefined): clip is EditableClip {
  return !!clip && clip.kind === 'photo';
}

/**
 * The scene under a double click on the scene strip («Escenas», `data-stop="card:<id>"`) or on the timeline (`data-scene="<id>"`).
 * Clicks on a handle at the edge of a scene (trimming) or on a transition chip do not count.
 */
export function sceneIdFromTarget(target: EventTarget | null): string | null {
  if (!target || typeof (target as Element).closest !== 'function') {
    return null;
  }
  const el = target as Element;
  if (el.closest('[data-scene-edge]')) {
    return null;
  }
  const scene = el.closest('[data-scene]');
  if (scene) {
    return scene.getAttribute('data-scene') || null;
  }
  const card = el.closest('[data-stop^="card:"]');
  const stop = card?.getAttribute('data-stop');
  return stop ? stop.slice('card:'.length) || null : null;
}

/** The next (`dir` 1) or previous (-1) photo of the film from `id`, skipping videos and other scenes; null at the ends. */
export function neighbourPhoto(clips: readonly EditableClip[], id: string, dir: 1 | -1): string | null {
  const at = clips.findIndex((c) => c.id === id);
  if (at < 0) {
    return null;
  }
  for (let i = at + dir; i >= 0 && i < clips.length; i += dir) {
    const c = clips[i];
    if (canEditPhoto(c)) {
      return c.id;
    }
  }
  return null;
}

/** Largest frame the big photo editor asks for (the server's `MaxDetailWidth`). */
export const DETAIL_MAX_WIDTH = 5120;
/** The film's own preview width: below it there is no point in a picture of its own. */
export const PREVIEW_WIDTH = 960;
const DETAIL_STEP = 512;

/**
 * Width of the frame the big photo editor draws its photo at (`preview.detail`): sharp on this screen at this zoom, never more than the photo
 * itself has to give (`natural`: the frame width at which the photo shows one pixel per pixel), at least the screen when the photo is smaller.
 * Rounded up to steps of 512 so a little zoom does not ask for a new picture (R1-3).
 */
export function detailWidth(fitWidth: number, dpr: number, scale: number, natural: number): number {
  const screen = Math.max(1, fitWidth) * Math.max(1, dpr);
  const need = screen * Math.max(1, scale);
  const target = Math.min(need, Math.max(natural > 0 ? natural : screen, screen));
  return Math.min(DETAIL_MAX_WIDTH, Math.max(PREVIEW_WIDTH, Math.ceil(target / DETAIL_STEP) * DETAIL_STEP));
}
