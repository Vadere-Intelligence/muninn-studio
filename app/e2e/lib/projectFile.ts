import { readFileSync } from 'node:fs';
import { inflateRawSync } from 'node:zlib';

/** One entry of a zip (a `.muninn` project file), read with Node alone: the central directory says where it is and how it is stored. */
export function zipEntry(file: string, name: string): Buffer | null {
  const zip = readFileSync(file);
  // end of central directory: signature 0x06054b50, within the last 64 KiB (the comment)
  let end = -1;
  for (let i = zip.length - 22; i >= Math.max(0, zip.length - 22 - 0xffff); i--) {
    if (zip.readUInt32LE(i) === 0x06054b50) {
      end = i;
      break;
    }
  }
  if (end < 0) {
    throw new Error(`${file} is not a zip`);
  }
  const count = zip.readUInt16LE(end + 10);
  let at = zip.readUInt32LE(end + 16);
  for (let n = 0; n < count; n++) {
    const method = zip.readUInt16LE(at + 10);
    const compressed = zip.readUInt32LE(at + 20);
    const nameLength = zip.readUInt16LE(at + 28);
    const extra = zip.readUInt16LE(at + 30);
    const comment = zip.readUInt16LE(at + 32);
    const local = zip.readUInt32LE(at + 42);
    const entry = zip.toString('utf8', at + 46, at + 46 + nameLength);
    if (entry === name) {
      const start = local + 30 + zip.readUInt16LE(local + 26) + zip.readUInt16LE(local + 28);
      const data = zip.subarray(start, start + compressed);
      return method === 0 ? Buffer.from(data) : inflateRawSync(data);
    }
    at += 46 + nameLength + extra + comment;
  }
  return null;
}

/** The project a project file holds: the JSON of an old `.muninn.json`, or `project.muninn.json` inside a `.muninn`. */
export function readProjectFile(file: string): any {
  const head = readFileSync(file).subarray(0, 2).toString('latin1');
  const text = head === 'PK' ? zipEntry(file, 'project.muninn.json')?.toString('utf8') : readFileSync(file, 'utf8');
  if (text === undefined) {
    throw new Error(`${file} has no project inside`);
  }
  return JSON.parse(text);
}

/** A project file of either kind. */
export const isProjectFileName = (name: string): boolean => name.endsWith('.muninn') || name.endsWith('.muninn.json');
