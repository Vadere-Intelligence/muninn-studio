// The credits roll: where the block is at each moment and which part of the frame it covers (the pixels are checked in creditsRoll.pixels.test.ts).
import { describe, expect, it } from 'vitest';
import { rollOffsetAt, visibleBand } from '../src/text.js';

const H = 1080;
const W = 1920;
// a block three frames tall, laid out around the middle of the frame
const block = { x: 600, y: -1080, w: 720, h: 3240 };

describe('credits roll', () => {
  it('starts with the top of the block at the bottom edge and ends with its bottom at the top edge', () => {
    expect(block.y + rollOffsetAt(0, block, H)).toBe(H);
    expect(block.y + block.h + rollOffsetAt(1, block, H)).toBe(0);
  });

  it('covers the frame with the part of the block that is in it at every moment, however tall the block is', () => {
    for (const roll of [0.05, 0.25, 0.5, 0.75, 0.95]) {
      const dy = rollOffsetAt(roll, block, H);
      const band = visibleBand(block, dy, 0, W, H);
      expect(band, String(roll)).not.toBeNull();
      if (!band) {
        continue;
      }
      expect(band.y).toBe(Math.max(0, Math.floor(block.y + dy)));
      expect(band.y + band.h).toBe(Math.min(H, Math.ceil(block.y + dy + block.h)));
      expect(band.h).toBeGreaterThan(0);
    }
  });

  it('covers nothing when the block is out of the frame', () => {
    expect(visibleBand(block, rollOffsetAt(0, block, H) + 10, 0, W, H)).toBeNull();
    expect(visibleBand(block, rollOffsetAt(1, block, H) - 10, 0, W, H)).toBeNull();
  });

  it('keeps the margin for shadows inside the frame', () => {
    expect(visibleBand({ x: 10, y: 10, w: 100, h: 50 }, 0, 30, W, H)).toEqual({ x: 0, y: 0, w: 140, h: 90 });
  });
});
