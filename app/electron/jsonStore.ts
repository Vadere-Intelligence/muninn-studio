// Small JSON files in the app data folder (the job queue, the measured export speeds). Free of Electron imports.
import { existsSync, mkdirSync, readFileSync, renameSync, writeFileSync } from 'node:fs';
import path from 'node:path';

/** The only files the UI may read and write through IPC. */
export const STORE_NAMES = ['queue', 'timings'] as const;
export type StoreName = (typeof STORE_NAMES)[number];

export function isStoreName(value: unknown): value is StoreName {
  return typeof value === 'string' && (STORE_NAMES as readonly string[]).includes(value);
}

export function storeFile(dir: string, name: StoreName): string {
  return path.join(dir, `${name}.json`);
}

/** The parsed file, or null when it is missing or damaged (a half-written file never stops the app). */
export function readStore(dir: string, name: StoreName): unknown {
  const file = storeFile(dir, name);
  if (!existsSync(file)) {
    return null;
  }
  try {
    return JSON.parse(readFileSync(file, 'utf8')) as unknown;
  } catch {
    return null;
  }
}

/** Writes through a temp file and a rename so a crash never leaves half a file. */
export function writeStore(dir: string, name: StoreName, value: unknown): void {
  mkdirSync(dir, { recursive: true });
  const file = storeFile(dir, name);
  const temp = `${file}.${process.pid}.tmp`;
  writeFileSync(temp, JSON.stringify(value));
  renameSync(temp, file);
}
