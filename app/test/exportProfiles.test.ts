import { describe, expect, it } from 'vitest';
import { DEFAULT_CUSTOM, FORMATS, KEEPS_VIDEO, PROFILES, dimensions, extensionOf, isVertical, settingsFor, suffixFor } from '../src/lib/exportProfiles';

describe('export profiles', () => {
  it('has the five profiles of the dialog, in order', () => {
    expect(PROFILES.map((p) => p.id)).toEqual(['hq', 'small', 'mobile', 'youtube', 'custom']);
  });

  it('maps each profile to its settings', () => {
    expect(settingsFor('hq', DEFAULT_CUSTOM)).toMatchObject({ resolution: '1080p', codec: 'h264', loudness: 'file' });
    expect(settingsFor('small', DEFAULT_CUSTOM).codec).toBe('hevc');
    expect(settingsFor('mobile', DEFAULT_CUSTOM).resolution).toBe('1080x1920');
    expect(settingsFor('youtube', DEFAULT_CUSTOM)).toMatchObject({ resolution: '2160p', loudness: 'online' });
  });

  it('builds the custom profile from the choices', () => {
    expect(settingsFor('custom', { size: '720p', fps: '30', quality: 'max', codec: 'hevc', format: 'mkv' })).toEqual({ resolution: '720p', codec: 'hevc', crf: 14, fps: 30, loudness: 'file', format: 'mkv' });
    expect(settingsFor('custom', DEFAULT_CUSTOM).fps).toBeNull();
  });

  it('knows the shape of a size', () => {
    expect(dimensions('1080x1920')).toEqual({ width: 1080, height: 1920 });
    expect(dimensions('2160p')).toEqual({ width: 3840, height: 2160 });
    expect(isVertical('1080x1920')).toBe(true);
    expect(isVertical('1080p')).toBe(false);
  });

  it('suggests a file name suffix', () => {
    expect(suffixFor('mobile')).toBe(' (vertical)');
    expect(suffixFor('hq')).toBe('');
    expect(suffixFor('small')).toBe(' (pequeño)');
  });

  it('lists the containers with their extensions', () => {
    expect(FORMATS.map((f) => f.id)).toEqual(['mp4', 'mkv', 'mov', 'prores', 'webm', 'webm-av1', 'mpeg2', 'avi', 'avi-mjpeg', 'wmv']);
    expect(extensionOf('prores')).toBe('mov');
    expect(extensionOf('mpeg2')).toBe('mpg');
    expect(KEEPS_VIDEO).toEqual(['mp4', 'mkv', 'mov']);
    expect(PROFILES.every((p) => p.settings.format === 'mp4')).toBe(true);
  });
});

describe('smooth frame rate (RIFE)', () => {
  it('only asks for it in the custom profile with another frame rate', () => {
    expect(settingsFor('custom', { ...DEFAULT_CUSTOM, fps: '60', smooth: true }).smoothFps).toBe(true);
    expect(settingsFor('custom', { ...DEFAULT_CUSTOM, fps: 'same', smooth: true }).smoothFps).toBeUndefined();
    expect(settingsFor('custom', { ...DEFAULT_CUSTOM, fps: '60' }).smoothFps).toBeUndefined();
    expect(settingsFor('hq', { ...DEFAULT_CUSTOM, fps: '60', smooth: true }).smoothFps).toBeUndefined();
  });
});
