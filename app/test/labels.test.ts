import { readFileSync, readdirSync } from 'node:fs';
import path from 'node:path';
import { describe, expect, it } from 'vitest';

const src = path.resolve(__dirname, '..', 'src');
const CONTROL = /<(Button|button|Switch|Slider|Input|input|Select|select|Textarea|textarea)\b/g;

describe('labels', () => {
  it('hold one control at most: the browser gives the label to the first one, so pressing the words would work another control', () => {
    const wrong: string[] = [];
    for (const file of readdirSync(src, { recursive: true, encoding: 'utf8' }).filter((f) => f.endsWith('.tsx'))) {
      const text = readFileSync(path.join(src, file), 'utf8');
      for (const label of text.matchAll(/<label\b[\s\S]*?<\/label>/g)) {
        const controls = [...label[0].matchAll(CONTROL)].map((m) => m[1]);
        if (controls.length > 1) {
          wrong.push(`${file}:${text.slice(0, label.index).split('\n').length} ${controls.join(', ')}`);
        }
      }
    }
    expect(wrong).toEqual([]);
  });
});
