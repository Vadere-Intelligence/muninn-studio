import { spawnSync } from 'node:child_process';
import { mkdtempSync, readdirSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { afterAll, describe, expect, it } from 'vitest';
import { applied, RuleError, RULES, type Rule } from '../src/agent/rules';
import { musicSongs, setSongs } from '../src/lib/edit';
import { NEW_MUSIC } from '../src/lib/musicEdit';
import type { Project, Song } from '../src/lib/types';
import { clip, project } from './agentFilm';

const root = path.resolve(__dirname, '..');

function film(...songs: string[]): Project {
  const project = { name: 'Summer', films: [{ id: 'f1', name: 'Summer', timing: { photoSeconds: 'auto', transitionSeconds: 'auto', snapToBeat: true }, tracks: { visual: [], audio: [{ id: 'music', kind: 'music', songs: [] }] } }] } as unknown as Project;
  return setSongs(project, songs.map((file) => ({ file, duration: 10 }) as Song));
}

const files = (p: Project): string[] => musicSongs(p.films[0]!).map((s) => s.file);

describe('music.reorder', () => {
  const reorder = RULES['music.reorder']!;

  it('puts the songs in the order asked for and has the engine fit the film', () => {
    const { project, step } = reorder(film('a', 'b', 'c'), { order: [3, 1, 2] });
    expect(files(project)).toEqual(['c', 'a', 'b']);
    expect(step.kind).toBe('update');
  });

  it('gives back the same project when nothing changes', () => {
    const before = film('a', 'b');
    expect(reorder(before, { order: [1, 2] }).project).toBe(before);
  });

  it('puts the film together on the new music, as the editor does, and what Muninn repeats is not a song', () => {
    const before = film('a', 'b');
    const track = before.films[0]!.tracks.audio[0]!;
    track.songs = [...track.songs, { ...track.songs[0]!, repeat: true } as Song];
    const { project, step } = reorder(before, { order: [2, 1] });
    expect(files(project)).toEqual(['b', 'a']);
    expect(step).toEqual(NEW_MUSIC);
  });

  it.each([[[1]], [[1, 1]], [[0, 1]], [[1, 2, 3]], [[1.5, 2]], ['2,1'], [undefined]])('refuses %j', (order) => {
    expect(() => reorder(film('a', 'b'), { order })).toThrow(RuleError);
  });
});

describe('what an edit is', () => {
  const p = film('a', 'b');
  const edited = (rule: Rule): boolean => applied(p, rule, {}).changed;

  it('is a change of the film, whatever the rule gives back', () => {
    expect(edited(() => ({ project: { ...p }, step: { kind: 'none' } }))).toBe(false);
    expect(edited(() => ({ project: { ...p, look: null } as unknown as Project, step: { kind: 'update' } }))).toBe(false);
    expect(edited(() => ({ project: { ...p, name: 'Winter' }, step: { kind: 'none' } }))).toBe(true);
  });

  it('is left to the engine when the rule asks it for something', () => {
    expect(edited(() => ({ project: p, step: { kind: 'update', options: { fitNow: true } } as unknown as ReturnType<Rule>['step'] }))).toBe(true);
  });

  const places = project([clip('a', { look: { exposure: 0.2 } }), clip('v', { kind: 'video' })]);
  const changes = (rule: string, args: Record<string, unknown>): boolean => applied(places, RULES[rule]!, args).changed;

  it('is a change of the film in every area', () => {
    expect(changes('look.set', { scenes: ['a'], exposure: 0.2 })).toBe(false);
    expect(changes('look.set', { scenes: ['a'] })).toBe(false);
    expect(changes('look.set', { scenes: ['a'], turn: 'half', reset: [] })).toBe(true);
    expect(changes('look.set', { wholeFilm: true })).toBe(false);
    expect(changes('look.retouch_change', { scene: 'a', items: [], change: 'off' })).toBe(false);
    expect(changes('video.set', { scenes: ['v'], reverse: false, lengths: [] })).toBe(false);
  });
});

describe('the process of the rules', () => {
  const folder = mkdtempSync(path.join(tmpdir(), 'muninn-rules-'));
  const bundle = path.join(folder, 'agent-rules.cjs');
  afterAll(() => rmSync(folder, { recursive: true, force: true }));

  it('starts in plain Node, without a window, and answers one line per request', () => {
    const built = spawnSync(process.execPath, [path.join(root, 'scripts/build-agent-rules.mjs'), bundle], { encoding: 'utf8' });
    expect(built.stderr).toBe('');
    const title = 'a\u2028b';
    const document = { ...film('a', 'b'), name: title };
    const requests = [
      { id: 1, method: 'hello', params: { locale: 'en' } },
      { id: 2, method: 'edit', params: { document, section: 'f1', rule: 'music.reorder', args: { order: [2, 1] } } },
      { id: 3, method: 'edit', params: { document, section: 'f1', rule: 'toString', args: {} } },
      { id: 4, method: 'edit', params: { document, section: 'other', rule: 'music.reorder', args: {} } },
      { id: 5, method: 'read', params: { name: 'toString' } },
    ];
    const ran = spawnSync(process.execPath, [bundle], { encoding: 'utf8', input: requests.map((r) => `${JSON.stringify(r)}\n`).join('') });
    const answers = ran.stdout.trimEnd().split('\n').map((line) => JSON.parse(line) as { id: number; result?: Record<string, unknown>; error?: { code: string } });
    expect(answers.map((a) => a.id)).toEqual([1, 2, 3, 4, 5]);
    expect(answers[0]!.result!.rules).toEqual(Object.keys(RULES));
    expect((answers[1]!.result!.view as Project).name).toBe(title);
    expect(files(answers[1]!.result!.view as Project)).toEqual(['b', 'a']);
    expect(answers[2]!.error!.code).toBe('unknown-rule');
    expect(answers[3]!.error!.code).toBe('no-section');
    expect(answers[4]!.error!.code).toBe('unknown-rule');
  }, 30_000);

  it('reads a very long request in the time its length takes, not its square', () => {
    // the undo steps of a film with thousands of scenes; it comes in thousands of pieces
    const steps = Array.from({ length: 64 }, (_, i) => ({ films: [], name: `${i}`.padEnd(1024 * 1024, 'x') }));
    const request = `${JSON.stringify({ id: 1, method: 'packHistory', params: { past: steps, present: steps[0], future: [] } })}\n${JSON.stringify({ id: 2, method: 'hello', params: {} })}\n`;
    const ran = spawnSync(process.execPath, [bundle], { encoding: 'utf8', input: request, timeout: 15_000, maxBuffer: 64 * 1024 * 1024 });
    expect(ran.error).toBeUndefined();
    const answers = ran.stdout.trimEnd().split('\n').map((line) => JSON.parse(line) as { id: number; result: { history?: { past: unknown[] } } });
    expect(answers.map((a) => a.id)).toEqual([1, 2]);
    expect(answers[0]!.result.history!.past).toHaveLength(15);
  }, 60_000);
});

it('every refusal of a rule has its sentence in the engine, in both languages', () => {
  const codes = readdirSync(path.join(root, 'src/agent')).flatMap((f) => [...readFileSync(path.join(root, 'src/agent', f), 'utf8').matchAll(/RuleError\('([\w-]+)'/g)].map((m) => m[1]!));
  expect(codes.length).toBeGreaterThan(0);
  for (const locale of ['en', 'es']) {
    const texts = JSON.parse(readFileSync(path.join(root, `../src/Muninn.Core/Localization/${locale}/mcp.json`), 'utf8')) as Record<string, string>;
    expect(codes.filter((c) => !texts[`mcp.error.${c}`])).toEqual([]);
  }
});
