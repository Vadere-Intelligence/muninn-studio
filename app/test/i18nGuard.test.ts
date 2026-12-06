import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { scanAll, scanFile, type AllowList } from './i18nGuardLib';

const appRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const allow = JSON.parse(readFileSync(path.join(appRoot, 'test', 'i18nAllowList.json'), 'utf8')) as AllowList;

describe('no visible text outside the catalogue', () => {
  it('finds nothing in app/src, app/electron and app/shared', () => {
    const found = scanAll(appRoot, allow);
    const report = found.map((v) => `${v.file}:${v.line}  [${v.why}]  ${v.text}`).join('\n');
    expect(report).toBe('');
  });

  it('does catch the usual ways to bypass it', async () => {
    const { writeFileSync, mkdtempSync, rmSync } = await import('node:fs');
    const { tmpdir } = await import('node:os');
    const dir = mkdtempSync(path.join(tmpdir(), 'i18n-guard-'));
    const file = path.join(dir, 'Bad.tsx');
    writeFileSync(
      file,
      `import { t } from '../x';
export function A() {
  const x = { label: 'Cerrar', id: 'close' };
  const y = 'Se ha guardado';
  const aria = <i aria-label={\`Quitar \${y}\`} />;
  const ok = t('common.close');
  toast('Guardado');
  toast.error('Saved');
  return <div title="Hola"><b>Guardar</b>{x.label}{y}{ok}<input placeholder={'Nombre'} /></div>;
}`,
    );
    try {
      const found = scanFile(file, dir, { texts: [], files: {} }).map((v) => v.text);
      expect(found).toEqual(expect.arrayContaining(['Cerrar', 'Se ha guardado', 'Hola', 'Guardar', 'Nombre', 'Quitar', 'Guardado', 'Saved']));
      expect(found).not.toContain('common.close');
      expect(found).not.toContain('close');
    } finally {
      rmSync(dir, { recursive: true, force: true });
    }
  });
});
