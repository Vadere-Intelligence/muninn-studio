// The preview without a black flash. Every edit builds a new preview (a new canvas and a new player, `Editor.tsx`), and the new canvas is
// transparent over the black frame until the new player has decoded its photos and drawn its first frame: that was the «se va a negro» of a
// filter. The last good frame is kept in a 2D canvas over the preview and taken away when the new player draws; meanwhile a discreet «updating»
// shows. This is the bookkeeping of it, apart from the DOM so it can be tested.

/** While playing, the copy of the frame is taken at most this often (a copy of the whole frame on every frame costs). */
export const CAPTURE_EVERY_MS = 250;
/** A new preview that never draws (a broken photo, a lost graphics context) does not keep the old frame forever. */
export const FREEZE_LIMIT_MS = 8000;

export class PreviewFreeze {
  private lastCapture = -Infinity;
  private captured = false;
  private frozenAt: number | null = null;

  /** Whether the frame just drawn should be copied: always when paused (that is where edits happen), from time to time while playing. */
  shouldCapture(now: number, playing: boolean): boolean {
    return !playing || now - this.lastCapture >= CAPTURE_EVERY_MS;
  }

  /** The frame was copied. */
  markCaptured(now: number): void {
    this.lastCapture = now;
    this.captured = true;
  }

  /** The preview is about to be replaced: true when there is a frame to keep on screen meanwhile. */
  replace(now: number): boolean {
    if (!this.captured) {
      return false;
    }
    this.frozenAt = now;
    return true;
  }

  /** A player drew a frame: true when it is the first of a new preview, so the kept frame goes away. */
  drawn(): boolean {
    if (this.frozenAt === null) {
      return false;
    }
    this.frozenAt = null;
    return true;
  }

  /** True when the kept frame has been on screen too long and should go away anyway. */
  expired(now: number): boolean {
    return this.frozenAt !== null && now - this.frozenAt >= FREEZE_LIMIT_MS;
  }

  get frozen(): boolean {
    return this.frozenAt !== null;
  }

  /**
   * A new player is ready with `clips` scenes. An empty film never draws a frame, so the picture kept of the scene just removed would stay under
   * «Tu película está vacía» until it expired: it goes now (R1-22). True when a kept frame is still shown.
   */
  planReady(clips: number): boolean {
    if (clips === 0) {
      this.reset();
    }
    return this.frozen;
  }

  /** Nothing to keep any more (the graphics context was lost: what was drawn may be stale). */
  reset(): void {
    this.captured = false;
    this.frozenAt = null;
    this.lastCapture = -Infinity;
  }
}
