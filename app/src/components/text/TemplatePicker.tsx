import * as React from 'react';
import { useEffect, useMemo, useRef, useState } from 'react';
import { drawTexts, ensureFontsFor, type PlanText, type TextItem } from 'muninn-renderer';
import { dataLabel } from '@/lib/dataLabels';
import { useT } from '@/lib/i18n';
import { fileUrl } from '@/lib/rpc';
import { itemFromTemplate, TEMPLATE_GROUPS, TEMPLATES, type TextTemplate } from '@/lib/text';
import { cn } from '@/lib/utils';

const W = 320;
const H = 180;

/** Backdrop of the thumbnails: the scene's own picture when there is one, else a quiet gradient. */
function useBackdrop(src: string | null): HTMLImageElement | null {
  const [img, setImg] = useState<HTMLImageElement | null>(null);
  useEffect(() => {
    if (!src) {
      setImg(null);
      return;
    }
    const el = new Image();
    el.crossOrigin = 'anonymous';
    el.onload = () => setImg(el);
    el.src = fileUrl(src);
  }, [src]);
  return img;
}

/** One template, drawn with the same renderer as the film. Hover (or focus) plays its entrance. */
export function TemplateThumb({ template, backdrop, selected, onPick }: { template: TextTemplate; backdrop: HTMLImageElement | null; selected?: boolean; onPick: () => void }): React.JSX.Element {
  const { t, locale } = useT();
  const ref = useRef<HTMLCanvasElement>(null);
  // A thumbnail is a small frame: the text is drawn bigger than in the film so the style can be read.
  const item = useMemo<TextItem>(() => {
    const base = itemFromTemplate(template.id, 'thumb', { anchor: 'time', clipId: null, start: 0 });
    return { ...base, size: Math.min(0.2, base.size * 1.75), maxWidth: 1, scrim: base.scrim * 0.6 };
    // The sample text follows the language: a switch draws the thumbnail again.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [template, locale]);
  const [ready, setReady] = useState(0);
  const raf = useRef(0);

  useEffect(() => {
    let alive = true;
    void ensureFontsFor([item]).then(() => alive && setReady((n) => n + 1));
    return () => {
      alive = false;
    };
  }, [item]);

  const paint = React.useCallback(
    (t: number) => {
      const canvas = ref.current;
      const ctx = canvas?.getContext('2d');
      if (!canvas || !ctx) {
        return;
      }
      ctx.setTransform(1, 0, 0, 1, 0, 0);
      if (backdrop) {
        const s = Math.max(W / backdrop.width, H / backdrop.height);
        ctx.drawImage(backdrop, (W - backdrop.width * s) / 2, (H - backdrop.height * s) / 2, backdrop.width * s, backdrop.height * s);
        ctx.fillStyle = "rgba(0,0,0,0.28)";
        ctx.fillRect(0, 0, W, H);
      } else {
        const g = ctx.createLinearGradient(0, 0, W, H);
        g.addColorStop(0, '#26314a');
        g.addColorStop(1, '#5a4c44');
        ctx.fillStyle = g;
        ctx.fillRect(0, 0, W, H);
      }
      const planText: PlanText = { id: 'thumb', startFrame: 0, frames: 1, item };
      drawTexts(ctx, W, H, [{ text: planText, t, duration: item.duration }]);
    },
    [backdrop, item],
  );

  // At rest it shows the item once its entrance has finished (a representative moment, never an empty frame).
  const rest = Math.min(item.duration * 0.55, item.animation.inSeconds + 0.6);
  useEffect(() => {
    paint(rest);
  }, [paint, rest, ready]);

  const play = (): void => {
    cancelAnimationFrame(raf.current);
    const reduced = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    if (reduced) {
      return;
    }
    const start = performance.now();
    const tick = (): void => {
      const t = (performance.now() - start) / 1000;
      if (t > item.animation.inSeconds + 0.9) {
        paint(rest);
        return;
      }
      paint(t);
      raf.current = requestAnimationFrame(tick);
    };
    raf.current = requestAnimationFrame(tick);
  };
  const stop = (): void => {
    cancelAnimationFrame(raf.current);
    paint(rest);
  };
  useEffect(() => () => cancelAnimationFrame(raf.current), []);

  return (
    <button
      type="button"
      onClick={onPick}
      onPointerEnter={play}
      onPointerLeave={stop}
      onFocus={play}
      onBlur={stop}
      aria-label={t('text.picker.style', { name: dataLabel('textTemplate', template.id, template.name) })}
      aria-pressed={selected}
      className={cn(
        'group block w-full overflow-hidden rounded-xl bg-raised text-left ring-1 ring-border transition-[box-shadow,transform] duration-150 hover:-translate-y-px hover:ring-accent',
        selected && 'ring-2 ring-accent',
      )}
    >
      <canvas ref={ref} width={W} height={H} className="block aspect-video w-full" />
      <span className="block truncate px-2.5 py-1.5 text-xs font-medium">{dataLabel('textTemplate', template.id, template.name)}</span>
    </button>
  );
}

/** All the styles, by group. */
export function TemplatePicker({ onPick, selected, backdropSrc, groups = TEMPLATE_GROUPS }: { onPick: (id: string) => void; selected?: string | null; backdropSrc: string | null; groups?: string[] }): React.JSX.Element {
  useT();
  const backdrop = useBackdrop(backdropSrc);
  return (
    <div className="space-y-5">
      {groups.map((g) => (
        <section key={g} className="space-y-2">
          <h4 className="text-xs font-medium text-muted-foreground">{dataLabel('textTemplateGroup', g, g)}</h4>
          <div className="grid grid-cols-2 gap-2.5">
            {TEMPLATES.filter((t) => t.group === g).map((t) => (
              <TemplateThumb key={t.id} template={t} backdrop={backdrop} selected={selected === t.id} onPick={() => onPick(t.id)} />
            ))}
          </div>
        </section>
      ))}
    </div>
  );
}
