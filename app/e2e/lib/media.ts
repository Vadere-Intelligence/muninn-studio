import { spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, readdirSync, symlinkSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { appDir, libraryDir, mediaDir } from './env';

export interface Media {
  /** 7 photos and a 6 s video with sound: the folder most journeys use. */
  short: string;
  /** Two songs (35 s and 25 s). */
  songs: string[];
  /** 16 photos with GPS and dates (Gijon to Barcelona). */
  trip: string;
  /** Grey, sepia and colour photos, to test the colourising suggestion. */
  bw: string;
  /** Overlay videos: green screen and a shaky clip. */
  greenscreen: string;
  shaky: string;
  /** Photos to add by hand and a still used by picture-in-picture. */
  extraPhotos: string[];
  /** A GPX track through the same towns as `trip`, with times. */
  gpx: string;
  /** Absolute path of the library video used inside `short`. */
  video: string;
}

function ff(args: string[]): void {
  const r = spawnSync('ffmpeg', ['-v', 'error', '-y', ...args], { encoding: 'utf8' });
  if (r.status !== 0) {
    throw new Error(`ffmpeg ${args.join(' ')} failed: ${r.stderr}`);
  }
}

/** Builds (once) every media file the batteries need under out/e2e/_media. It is deterministic so the analysis cache keeps hitting. */
export function ensureMedia(): Media {
  mkdirSync(mediaDir, { recursive: true });
  const photos = readdirSync(path.join(libraryDir, 'photos')).filter((f) => /\.(jpe?g)$/i.test(f)).sort();
  const songsSrc = readdirSync(path.join(libraryDir, 'music')).filter((f) => f.endsWith('.mp3')).sort();
  const m: Media = {
    short: path.join(mediaDir, 'short'),
    songs: [path.join(mediaDir, 'songs', 'song-a.mp3'), path.join(mediaDir, 'songs', 'song-b.mp3')],
    trip: path.join(mediaDir, 'trip'),
    bw: path.join(mediaDir, 'bw'),
    greenscreen: path.join(mediaDir, 'special', 'greenscreen.mp4'),
    shaky: path.join(mediaDir, 'special', 'shaky.mp4'),
    gpx: path.join(mediaDir, 'special', 'trip.gpx'),
    extraPhotos: [],
    video: path.join(mediaDir, 'short', 'clip-sintel-6s.mp4'),
  };
  mkdirSync(path.join(mediaDir, 'songs'), { recursive: true });
  mkdirSync(path.join(mediaDir, 'special'), { recursive: true });
  mkdirSync(m.short, { recursive: true });
  mkdirSync(m.bw, { recursive: true });

  // Short folder: copies, not links, so a hash stays stable whatever happens to the library.
  if (!existsSync(path.join(m.short, '.done'))) {
    for (const f of photos.slice(0, 7)) {
      const dest = path.join(m.short, f);
      if (!existsSync(dest)) {
        symlinkSync(path.join(libraryDir, 'photos', f), dest);
      }
    }
    ff(['-ss', '3', '-i', path.join(libraryDir, 'videos', 'sintel-trailer-speech-30s.mp4'), '-t', '6', '-c:v', 'libx264', '-preset', 'veryfast', '-crf', '24', '-vf', 'scale=1280:-2', '-c:a', 'aac', '-b:a', '128k', m.video]);
    writeFileSync(path.join(m.short, '.done'), '');
  }
  for (const [i, dur] of [35, 25].entries()) {
    if (!existsSync(m.songs[i])) {
      ff(['-i', path.join(libraryDir, 'music', songsSrc[i] ?? songsSrc[0]), '-t', String(dur), '-af', `afade=t=out:st=${dur - 2}:d=2`, '-c:a', 'libmp3lame', '-q:a', '4', m.songs[i]]);
    }
  }
  if (!existsSync(m.greenscreen)) {
    ff(['-f', 'lavfi', '-i', 'color=c=0x00ff00:s=640x360:d=4:r=25', '-f', 'lavfi', '-i', 'color=c=0xff2020:s=140x140:d=4:r=25', '-filter_complex', "[0][1]overlay=x='60+110*t':y='110'", '-pix_fmt', 'yuv420p', '-c:v', 'libx264', '-preset', 'veryfast', m.greenscreen]);
  }
  if (!existsSync(m.shaky)) {
    ff(['-f', 'lavfi', '-i', 'testsrc2=s=800x450:d=5:r=25', '-f', 'lavfi', '-i', 'sine=frequency=440:d=5', '-vf', "crop=w=720:h=400:x='40+30*sin(t*17)':y='25+20*cos(t*23)',scale=640:360", '-shortest', '-pix_fmt', 'yuv420p', '-c:v', 'libx264', '-preset', 'veryfast', '-c:a', 'aac', m.shaky]);
  }
  if (!existsSync(m.gpx)) {
    const pts: [number, number, string][] = [[43.5322, -5.6611, '2026-08-10T09:00:00Z'], [43.4, -5.8, '2026-08-10T15:00:00Z'], [43.3603, -5.8448, '2026-08-11T10:00:00Z'], [42.5987, -5.5671, '2026-08-12T10:00:00Z'], [41.5, -4.7, '2026-08-13T08:00:00Z'], [40.4168, -3.7038, '2026-08-13T14:00:00Z'], [39.8, -1.5, '2026-08-15T08:00:00Z'], [39.4699, -0.3763, '2026-08-15T14:00:00Z'], [40.5, 0.6, '2026-08-17T08:00:00Z'], [41.3874, 2.1686, '2026-08-17T14:00:00Z']];
    const body = pts.map(([la, lo, t]) => `<trkpt lat="${la}" lon="${lo}"><time>${t}</time></trkpt>`).join('');
    writeFileSync(m.gpx, `<?xml version="1.0"?><gpx version="1.1" creator="e2e" xmlns="http://www.topografix.com/GPX/1/1"><trk><name>Viaje</name><trkseg>${body}</trkseg></trk></gpx>`);
  }
  // Black and white / sepia / colour trio.
  if (!existsSync(path.join(m.bw, '.done'))) {
    const pick = photos.slice(10, 14);
    ff(['-i', path.join(libraryDir, 'photos', pick[0]), '-vf', 'scale=1600:-2,format=gray', '-q:v', '3', path.join(m.bw, 'grey-1.jpg')]);
    ff(['-i', path.join(libraryDir, 'photos', pick[1]), '-vf', 'scale=1600:-2,format=gray', '-q:v', '3', path.join(m.bw, 'grey-2.jpg')]);
    ff(['-i', path.join(libraryDir, 'photos', pick[2]), '-vf', 'scale=1600:-2,colorchannelmixer=.393:.769:.189:0:.349:.686:.168:0:.272:.534:.131', '-q:v', '3', path.join(m.bw, 'sepia-1.jpg')]);
    ff(['-i', path.join(libraryDir, 'photos', pick[3]), '-vf', 'scale=1600:-2', '-q:v', '3', path.join(m.bw, 'colour-1.jpg')]);
    writeFileSync(path.join(m.bw, '.done'), '');
  }
  if (!existsSync(path.join(m.trip, 'trip_15.jpg'))) {
    const r = spawnSync('bash', [path.join(appDir, 'scripts', 'make-trip-media.sh'), m.trip], { encoding: 'utf8' });
    if (r.status !== 0) {
      throw new Error(`make-trip-media.sh failed: ${r.stderr}`);
    }
  }
  m.extraPhotos = photos.slice(20, 23).map((f) => path.join(libraryDir, 'photos', f));
  return m;
}
