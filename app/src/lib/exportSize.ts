import { useEffect, useState } from 'react';
import { rpc } from '@/lib/rpc';
import type { Project } from '@/lib/types';
import type { ExportSettings } from '@/lib/exportProfiles';
import { f, t } from '@/lib/i18n';

export interface SizeRange {
  bytes: number;
  low: number;
  high: number;
  /** Length of the film in seconds (what the time estimate multiplies). */
  seconds?: number;
}

function unitOf(bytes: number): 'GB' | 'MB' {
  return bytes >= 1e9 ? 'GB' : 'MB';
}

function amount(bytes: number, unit: 'GB' | 'MB'): string {
  if (unit === 'GB') {
    return f.number(bytes / 1e9, 1);
  }
  const mb = bytes / 1e6;
  // Round to tens above 100 MB: a heuristic does not know the units digit.
  const rounded = mb >= 100 ? Math.round(mb / 10) * 10 : Math.max(1, Math.round(mb));
  return f.number(rounded, 0);
}

/** «Ocupará unos 1,2–1,6 GB»: the range of a file export, in the unit of the bigger end (or both units when it crosses 1 GB). */
export function sizeRangeText(range: { low: number; high: number }): string {
  const lowUnit = unitOf(range.low);
  const highUnit = unitOf(range.high);
  const from = amount(range.low, lowUnit);
  const to = amount(range.high, highUnit);
  if (from === to && lowUnit === highUnit) {
    return t('inspector.size.same', { to, unit: highUnit });
  }
  return lowUnit === highUnit ? t('inspector.size.range', { from, to, unit: highUnit }) : t('inspector.size.rangeMixed', { from, fromUnit: lowUnit, to, toUnit: highUnit });
}

/** What the size estimates are doing: the ones that arrived and the ones still being worked out (a failed one is in neither). */
export interface SizeRanges {
  ranges: Record<string, SizeRange>;
  pending: ReadonlySet<string>;
}

/**
 * Estimated size of the file for each set of settings (`render.estimate`), debounced: it follows the choices as they change.
 * The keys are the caller's (profile ids); a failed call leaves that key out and the screen shows nothing for it.
 */
export function useSizeRanges(project: Project, settings: Record<string, ExportSettings>): SizeRanges {
  const [ranges, setRanges] = useState<Record<string, SizeRange>>({});
  const [pending, setPending] = useState<ReadonlySet<string>>(() => new Set(Object.keys(settings)));
  const signature = JSON.stringify(settings);
  useEffect(() => {
    let alive = true;
    setPending(new Set(Object.keys(settings)));
    const timer = window.setTimeout(() => {
      for (const [key, s] of Object.entries(settings)) {
        rpc<SizeRange>('render.estimate', { project, resolution: s.resolution, codec: s.codec, crf: s.crf, fps: s.fps, format: s.format })
          .promise.then((r) => alive && setRanges((old) => ({ ...old, [key]: r })))
          .catch(() => alive && setRanges((old) => Object.fromEntries(Object.entries(old).filter(([k]) => k !== key))))
          .finally(() => alive && setPending((old) => new Set([...old].filter((k) => k !== key))));
      }
    }, 300);
    return () => {
      alive = false;
      window.clearTimeout(timer);
    };
    // The calls depend on the project and on what was chosen (the signature), not on the identity of the object.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [project, signature]);
  return { ranges, pending };
}
