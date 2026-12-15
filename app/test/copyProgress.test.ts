import { createElement } from 'react';
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { Progress } from '../src/components/ui/progress';
import { copyFraction } from '../src/lib/projectFile';

const shown = (value: number): string => /aria-valuenow="(\d+)"/.exec(renderToStaticMarkup(createElement(Progress, { value, label: 'Guardando' })))?.[1] ?? '';

describe('the bar of «Guardar una copia» (R2-5)', () => {
  it('1 % copied shows 1 %, not a full bar', () => {
    // 80 MB of 8 GB
    expect(shown(copyFraction(80e6, 8e9))).toBe('1');
    expect(shown(copyFraction(4e9, 8e9))).toBe('50');
    expect(shown(copyFraction(8e9, 8e9))).toBe('100');
  });

  it('nothing to copy yet, or more than announced, stays inside the bar', () => {
    expect(copyFraction(0, 0)).toBe(0);
    expect(copyFraction(9, 8)).toBe(1);
    expect(copyFraction(-1, 8)).toBe(0);
  });
});
