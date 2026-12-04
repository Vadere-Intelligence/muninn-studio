import { expect, test } from '@playwright/test';
import { readFileSync } from 'node:fs';
import path from 'node:path';
import { repoDir } from '../lib/env';
import { journey } from '../lib/app';

/** Banned family: «Variar las transiciones» never picks it. */
const j = journey({ name: '21-transition-prefs' }, (m) => m.openBaseProject().then(() => undefined));

const catalogue = JSON.parse(readFileSync(path.join(repoDir, 'src/Muninn.Core/Data/transitions.json'), 'utf8')) as unknown;
const entries = (Array.isArray(catalogue) ? catalogue : ((catalogue as { transitions?: unknown[] }).transitions ?? [])) as { name: string; family?: string }[];
const banned = new Set(entries.filter((t) => t.family === 'Cortinillas').map((t) => t.name));

test.describe('transition preferences', () => {
  test('a banned family never comes out of «Variar las transiciones»', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    expect(banned.size).toBeGreaterThan(5);
    await page.keyboard.press('Escape');
    await page.getByRole('button', { name: 'Ajustes' }).click();
    await page.getByRole('button', { name: /Transiciones al azar/ }).click();
    await page.getByRole('radiogroup', { name: 'Transiciones al azar: Cortinillas' }).getByRole('radio', { name: 'Prohibida' }).click();
    for (let i = 0; i < 4; i++) {
      await page.getByRole('button', { name: 'Variar las transiciones' }).click();
      await m.settle();
      const names = m.visualTrack().slice(0, -1).map((c) => c.transition.name as string);
      expect(names.filter((n) => banned.has(n))).toEqual([]);
    }
    await m.shot('transition-prefs-settings', info);
    await page.getByRole('button', { name: 'Restablecer' }).click();
    await page.keyboard.press('Escape');
  });
});
