import * as React from 'react';
import { useEffect, useRef } from 'react';
import { drawMapFrame, ensureTextFonts, loadGeo, PALETTES, type MapSpec } from 'muninn-renderer';

/** The travel map drawn by the film's own renderer, at the end of the route (all stops visible). */
export function MapThumb({ spec, progress = 1, width = 216, height = 122, className }: { spec: MapSpec; progress?: number; width?: number; height?: number; className?: string }): React.JSX.Element {
  const ref = useRef<HTMLCanvasElement>(null);
  const key = JSON.stringify(spec);
  useEffect(() => {
    let alive = true;
    const style = PALETTES[spec.style] ?? PALETTES.classic;
    void Promise.all([loadGeo(), ensureTextFonts([style.fontLabel, style.fontTitle])]).then(([geo]) => {
      const canvas = ref.current;
      const ctx = canvas?.getContext('2d');
      if (alive && canvas && ctx) {
        drawMapFrame(ctx, width, height, spec, progress, geo, { attribution: '' });
      }
    });
    return () => {
      alive = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key, width, height, progress]);
  return <canvas ref={ref} width={width} height={height} aria-hidden="true" className={className ?? 'size-full object-cover'} />;
}
