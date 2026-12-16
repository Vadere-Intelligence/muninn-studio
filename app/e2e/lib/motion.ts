import { spawnSync } from 'node:child_process';
import { copyFileSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import path from 'node:path';

/** Where the clip of a motion photo is, as the project file stores it. */
export interface MotionFile {
  path: string;
  offset: number;
  length: number;
  seconds: number;
  keyTime: number;
  width: number;
  height: number;
}

function ff(args: string[]): void {
  const r = spawnSync('ffmpeg', ['-v', 'error', '-y', ...args], { encoding: 'utf8' });
  if (r.status !== 0) {
    throw new Error(`ffmpeg ${args.join(' ')} failed: ${r.stderr}`);
  }
}

/** Colour of the block that crosses the clip: pure cyan, which no photo and no part of the interface uses. */
export const BLOCK_RGB: [number, number, number] = [0, 255, 255];

/** A 3 s clip made from a photo, with a cyan block that crosses it and a tone (so the sound can be heard in the film). Photo and clip share their framing; the clip is a little darker, because
 * where the file does not say which moment is the photo Muninn looks for the frame that is most like it and ends the clip there, and which one that is depends on the photo. */
export function makeClip(photo: string, out: string): { width: number; height: number } {
  ff([
    '-loop', '1', '-framerate', '15', '-t', '3', '-i', photo,
    '-f', 'lavfi', '-i', 'color=c=0x00ffff:s=140x140:r=15',
    '-f', 'lavfi', '-t', '3', '-i', 'sine=f=440',
    '-filter_complex', "[0]scale=960:-2,eq=brightness=-0.15[bg];[bg][1]overlay=x='30+t*260':y='H*0.5-70+40*sin(t*5)':shortest=1,format=yuv420p[v]",
    '-map', '[v]', '-map', '2:a', '-c:v', 'libx264', '-g', '15', '-c:a', 'aac', '-b:a', '96k', '-t', '3', '-movflags', '+faststart', out,
  ]);
  const r = spawnSync('ffprobe', ['-v', 'error', '-select_streams', 'v:0', '-show_entries', 'stream=width,height', '-of', 'csv=p=0', out], { encoding: 'utf8' });
  const [width, height] = r.stdout.trim().split(',').map(Number);
  return { width: width!, height: height! };
}

function xmpSegment(xmp: string): Buffer {
  const payload = Buffer.concat([Buffer.from('http://ns.adobe.com/xap/1.0/\0', 'ascii'), Buffer.from(xmp, 'utf8')]);
  const header = Buffer.from([0xff, 0xe1, ((payload.length + 2) >> 8) & 0xff, (payload.length + 2) & 0xff]);
  return Buffer.concat([header, payload]);
}

const packet = (body: string): string =>
  `<?xpacket begin="" id="W5M0MpCehiHzreSzNTczkc9d"?><x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">${body}</rdf:RDF></x:xmpmeta><?xpacket end="w"?>`;

/** Samsung: the picture, the MotionPhoto_Data entry and the SEF directory with its SEFT end mark. Returns the file and where the clip is. */
export function samsungFile(jpeg: Buffer, mp4: Buffer): { file: Buffer; offset: number } {
  const name = Buffer.from('MotionPhoto_Data', 'ascii');
  const head = Buffer.alloc(8);
  head.writeUInt16LE(0, 0);
  head.writeUInt16LE(0x0a30, 2);
  head.writeUInt32LE(name.length, 4);
  const entry = Buffer.concat([head, name, mp4]);
  const sefh = Buffer.alloc(12 + 12);
  sefh.write('SEFH', 0, 'ascii');
  sefh.writeUInt32LE(107, 4);
  sefh.writeUInt32LE(1, 8);
  const sefhStart = jpeg.length + entry.length;
  sefh.writeUInt16LE(0, 12);
  sefh.writeUInt16LE(0x0a30, 14);
  sefh.writeUInt32LE(sefhStart - jpeg.length, 16);
  sefh.writeUInt32LE(entry.length, 20);
  const tail = Buffer.alloc(8);
  tail.writeUInt32LE(sefh.length, 0);
  tail.write('SEFT', 4, 'ascii');
  return { file: Buffer.concat([jpeg, entry, sefh, tail]), offset: jpeg.length + head.length + name.length };
}

/** Pixel: Motion Photo XMP container with the clip as the last item and the second of the still frame. */
export function pixelFile(jpeg: Buffer, mp4: Buffer, keySeconds: number): { file: Buffer; offset: number } {
  const xmp = packet(
    '<rdf:Description xmlns:GCamera="http://ns.google.com/photos/1.0/camera/" xmlns:Container="http://ns.google.com/photos/1.0/container/" xmlns:Item="http://ns.google.com/photos/1.0/container/item/" ' +
      `GCamera:MotionPhoto="1" GCamera:MotionPhotoVersion="1" GCamera:MotionPhotoPresentationTimestampUs="${Math.round(keySeconds * 1e6)}"><Container:Directory><rdf:Seq>` +
      '<rdf:li rdf:parseType="Resource"><Container:Item Item:Mime="image/jpeg" Item:Semantic="Primary" Item:Length="0" Item:Padding="0"/></rdf:li>' +
      `<rdf:li rdf:parseType="Resource"><Container:Item Item:Mime="video/mp4" Item:Semantic="MotionPhoto" Item:Length="${mp4.length}" Item:Padding="0"/></rdf:li>` +
      '</rdf:Seq></Container:Directory></rdf:Description>',
  );
  const head = Buffer.concat([jpeg.subarray(0, 2), xmpSegment(xmp), jpeg.subarray(2)]);
  return { file: Buffer.concat([head, mp4]), offset: head.length };
}

export interface MotionFolder {
  dir: string;
  samsung: MotionFile;
  pixel: MotionFile;
  livePhoto: string;
  liveVideo: string;
  plain: string[];
}

/** A folder of the kind a Samsung and a Pixel phone and an iPhone leave behind: two motion photos, a Live Photo (photo + MOV) and plain photos. */
export function makeMotionFolder(dir: string, sources: string[]): MotionFolder {
  mkdirSync(dir, { recursive: true });
  const jpeg = (src: string, name: string): { path: string; bytes: Buffer } => {
    const out = path.join(dir, `.${name}.still.jpg`);
    ff(['-i', src, '-vf', 'scale=1600:-2', '-q:v', '3', out]);
    return { path: out, bytes: readFileSync(out) };
  };
  const clipOf = (still: string, name: string): { file: string; width: number; height: number } => {
    const file = path.join(dir, `.${name}.clip.mp4`);
    return { file, ...makeClip(still, file) };
  };

  const a = jpeg(sources[0]!, 'samsung');
  const ca = clipOf(a.path, 'samsung');
  const s = samsungFile(a.bytes, readFileSync(ca.file));
  writeFileSync(path.join(dir, 'samsung.jpg'), s.file);

  const b = jpeg(sources[1]!, 'pixel');
  const cb = clipOf(b.path, 'pixel');
  const p = pixelFile(b.bytes, readFileSync(cb.file), 2);
  writeFileSync(path.join(dir, 'pixel.jpg'), p.file);

  const c = jpeg(sources[2]!, 'live');
  const cc = clipOf(c.path, 'live');
  const livePhoto = path.join(dir, 'IMG_0007.jpg');
  const liveVideo = path.join(dir, 'IMG_0007.MOV');
  writeFileSync(livePhoto, c.bytes);
  copyFileSync(cc.file, liveVideo);

  const plain = [3, 4].map((i) => {
    const out = path.join(dir, `plain-${i - 2}.jpg`);
    writeFileSync(out, jpeg(sources[i]!, `plain${i}`).bytes);
    return out;
  });
  return {
    dir,
    samsung: { path: path.join(dir, 'samsung.jpg'), offset: s.offset, length: readFileSync(ca.file).length, seconds: 3, keyTime: -1, width: ca.width, height: ca.height },
    pixel: { path: path.join(dir, 'pixel.jpg'), offset: p.offset, length: readFileSync(cb.file).length, seconds: 3, keyTime: 2, width: cb.width, height: cb.height },
    livePhoto,
    liveVideo,
    plain,
  };
}
