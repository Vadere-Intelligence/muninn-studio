/**
 * The frame shown at a time in seconds. `f / fps * fps` lands just under `f` for many frames in floating point, so a plain floor picked the
 * frame before (frame stepping repainted the same frame, a seek to a scene start showed the previous scene): a tiny margin absorbs that.
 */
export function frameAtTime(seconds: number, fps: number, totalFrames: number): number {
  return Math.min(Math.max(0, totalFrames - 1), Math.max(0, Math.floor(seconds * fps + 1e-6)));
}

/** The time of the frame `steps` frames away from the one shown at `seconds` (arrow keys step whole frames). */
export function stepFrameTime(seconds: number, fps: number, totalFrames: number, steps: number): number {
  return Math.max(0, frameAtTime(seconds, fps, totalFrames) + steps) / fps;
}
