import { describe, expect, it } from 'vitest';
import { CAPTURE_EVERY_MS, FREEZE_LIMIT_MS, PreviewFreeze } from '../src/lib/previewFreeze';

describe('preview freeze (no black flash between previews)', () => {
  it('keeps the last frame while the new preview has not drawn, and lets it go on its first frame', () => {
    const f = new PreviewFreeze();
    expect(f.replace(0)).toBe(false); // nothing drawn yet: nothing to keep
    f.markCaptured(10);
    expect(f.replace(20)).toBe(true);
    expect(f.frozen).toBe(true);
    expect(f.drawn()).toBe(true);
    expect(f.frozen).toBe(false);
    expect(f.drawn()).toBe(false);
  });

  it('copies every frame when paused and only from time to time while playing', () => {
    const f = new PreviewFreeze();
    f.markCaptured(1000);
    expect(f.shouldCapture(1001, false)).toBe(true);
    expect(f.shouldCapture(1001, true)).toBe(false);
    expect(f.shouldCapture(1000 + CAPTURE_EVERY_MS, true)).toBe(true);
  });

  it('gives up on a preview that never draws, and forgets the frame after a lost context', () => {
    const f = new PreviewFreeze();
    f.markCaptured(0);
    f.replace(100);
    expect(f.expired(100 + FREEZE_LIMIT_MS - 1)).toBe(false);
    expect(f.expired(100 + FREEZE_LIMIT_MS)).toBe(true);
    f.reset();
    expect(f.frozen).toBe(false);
    expect(f.replace(200)).toBe(false);
  });

  it('lets the kept frame go at once when the new film is empty (R1-22)', () => {
    const f = new PreviewFreeze();
    f.markCaptured(0);
    expect(f.replace(10)).toBe(true);
    expect(f.planReady(3)).toBe(true);
    expect(f.planReady(0)).toBe(false);
    expect(f.frozen).toBe(false);
  });
});
