// The big photo editor draws its photo alone at the size it is looked at (`preview.detail`, R1-3). Two rules keep that picture in step with the
// film's preview, apart from the DOM so they can be tested:
// - every plan drawn gets a canvas of its own: `Player.dispose()` lets go of the canvas's WebGL context, and a context let go of never comes back,
//   so a new player on the same canvas could not draw (R2-1);
// - the detail is used only with the preview it was made from: after an edit the film's preview (with the change) shows until the new detail
//   arrives, never the photo as it was before the change (R2-2).

/** A number for each plan object (the same plan keeps it). */
export class PlanKeys {
  private readonly keys = new WeakMap<object, number>();
  private next = 0;

  of(plan: object): number {
    let key = this.keys.get(plan);
    if (key === undefined) {
      key = ++this.next;
      this.keys.set(plan, key);
    }
    return key;
  }
}

/**
 * React key of the preview's canvas: a new one with every new preview (`version`), after a lost graphics context (`glEpoch`) and whenever the plan
 * drawn changes without a new version (the big editor's detail arrives, the zoom asks for a sharper one, the editor closes).
 */
export function previewCanvasKey(version: number, glEpoch: number, keys: PlanKeys, plan: object, shown: object): string {
  return `${version}-${glEpoch}-${keys.of(plan)}-${keys.of(shown)}`;
}

/** A picture of one photo made for the big editor, with the version of the film's preview it was asked for. */
export interface DetailPicture<P> {
  clipId: string;
  width: number;
  version: number;
  plan: P;
}

/**
 * The plan the big editor draws: its detail when it is of the photo open now and was made from the preview shown now; else null (the film's own
 * preview is drawn, softer but up to date).
 */
export function currentDetail<P>(detail: DetailPicture<P> | null, photoEdit: string | null, version: number): P | null {
  return detail && photoEdit && detail.clipId === photoEdit && detail.version === version ? detail.plan : null;
}

/**
 * What a new detail is asked for: the photo, the width, and the version of the preview. The version grows once per edit, after the server has
 * fitted it (not with each local change, nor again when the fitted project comes back), and when the photos processed by the server (objects
 * removed, restoration, colour) are ready: then the detail shows them too.
 */
export function detailRequestKey(photoEdit: string | null, hasPhoto: boolean, width: number, version: number): string | null {
  return photoEdit && hasPhoto && width > 0 ? `${photoEdit}@${width}#${version}` : null;
}

/** The players of the preview, as far as moving them goes. */
export interface Seekable {
  pause(): void;
  seek(t: number): void;
}

/**
 * Moves the film's playhead to `at` (a photo picked in the timeline, «Foto siguiente / anterior» in the big editor). The time is the editor's own,
 * not the player's: in the big editor the player on screen is the detail's, which draws one photo alone and does not report where the film is,
 * so a playhead that waited for its ticks would stay on the photo before. The next preview of the film then starts on the photo of before (it
 * shows for a moment after each retouch) and the camera points of the new photo are not drawn, as they are only shown on their scene (R3-1).
 */
export function seekFilm(at: number, film: { set(t: number): void }, player: Seekable | null): void {
  film.set(at);
  player?.pause();
  player?.seek(at);
}
