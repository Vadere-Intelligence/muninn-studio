// Size of the picture the «Foto en 3D» pass draws: as sharp as the flat photo would be, up to what the GPU allows.
import { describe, expect, it } from 'vitest';
import { depth3dTargetSize } from '../src/depth3d.js';

describe('depth3dTargetSize', () => {
  it('is 1.6 times the output at 4K, not a fixed 2048 pixels', () => {
    expect(depth3dTargetSize(3840, 2160, 6144, 4096, 16384)).toEqual({ width: 6144, height: 4096 });
  });

  it('is never bigger than the photo', () => {
    expect(depth3dTargetSize(3840, 2160, 4000, 3000, 16384)).toEqual({ width: 4000, height: 3000 });
    expect(depth3dTargetSize(1920, 1080, 3072, 2304, 16384)).toEqual({ width: 3072, height: 2304 });
  });

  it('keeps to the GPU limit, with the proportions of the photo', () => {
    expect(depth3dTargetSize(3840, 2160, 6144, 4096, 4096)).toEqual({ width: 4096, height: 2731 });
    expect(depth3dTargetSize(2160, 3840, 4096, 6144, 4096)).toEqual({ width: 2731, height: 4096 });
  });

  it('keeps a floor of 1024 pixels for small outputs', () => {
    expect(depth3dTargetSize(320, 180, 4000, 3000, 16384)).toEqual({ width: 1024, height: 768 });
  });
});
