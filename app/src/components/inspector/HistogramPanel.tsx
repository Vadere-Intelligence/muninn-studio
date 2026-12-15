import { AlertTriangle } from 'lucide-react';
import type { Look, PlanLut } from 'muninn-renderer';
import * as React from 'react';
import { useEffect, useMemo, useRef, useState } from 'react';
import { Segmented } from '@/components/ui/segmented';
import { Skeleton } from '@/components/ui/skeleton';
import { Switch } from '@/components/ui/switch';
import { maskPictureLook } from '@/lib/develop';
import { clippingView, computeHistogram, histogramSize, plotHeights, type Histogram } from '@/lib/histogram';
import { useT } from '@/lib/i18n';
import { useLookPreviewer } from '@/lib/lookPreview';

const W = 312;
type Channel = 'rgb' | 'luma';

/**
 * The histogram of the photo as it is drawn with the current look (the real renderer, a small copy), in RGB or luminance, with the share of clipped
 * highlights and shadows; the switch shows them on the picture (highlights red, shadows blue).
 */
export function HistogramPanel({ thumb, luts, look, filmLook = null, aspect = 16 / 9 }: { thumb: string; luts: Record<string, PlanLut> | null | undefined; look: Look | null; filmLook?: Look | null; aspect?: number }): React.JSX.Element {
  const { t, f } = useT();
  // The whole picture in its own shape (no crop, turn or perspective), with the film-wide look under the photo's own, as the film shows it.
  const H = histogramSize(aspect, W).height;
  const whole = useMemo(() => maskPictureLook(look), [look]);
  const previewer = useLookPreviewer(thumb, luts, W, H);
  const source = useRef<HTMLCanvasElement>(null);
  const picture = useRef<HTMLCanvasElement>(null);
  const plot = useRef<HTMLCanvasElement>(null);
  const [channel, setChannel] = useState<Channel>('rgb');
  const [warn, setWarn] = useState(false);
  const [hist, setHist] = useState<Histogram | null>(null);
  const pixels = useRef<Uint8ClampedArray | null>(null);

  useEffect(() => {
    let alive = true;
    const timer = setTimeout(() => {
      const ctx = source.current?.getContext('2d', { willReadFrequently: true });
      if (!ctx || !previewer) {
        return;
      }
      void previewer.draw(whole, ctx, undefined, filmLook).then((drawn) => {
        if (!alive || !drawn) {
          return;
        }
        const data = ctx.getImageData(0, 0, W, H).data;
        pixels.current = data;
        setHist(computeHistogram(data));
      });
    }, 120);
    return () => {
      alive = false;
      clearTimeout(timer);
    };
  }, [previewer, whole, filmLook, H]);

  useEffect(() => {
    const ctx = picture.current?.getContext('2d');
    if (!ctx || !pixels.current) {
      return;
    }
    ctx.putImageData(new ImageData(warn ? clippingView(pixels.current) : Uint8ClampedArray.from(pixels.current), W, H), 0, 0);
  }, [hist, warn]);

  useEffect(() => {
    const ctx = plot.current?.getContext('2d');
    if (!ctx || !hist) {
      return;
    }
    const style = getComputedStyle(plot.current as HTMLCanvasElement);
    ctx.clearRect(0, 0, W, 80);
    const draw = (bins: Uint32Array, color: string, fill: boolean): void => {
      const heights = plotHeights(bins);
      ctx.beginPath();
      ctx.moveTo(0, 80);
      heights.forEach((v, i) => ctx.lineTo((i / 255) * W, 79 - v * 76));
      ctx.lineTo(W, 80);
      ctx.closePath();
      if (fill) {
        ctx.fillStyle = color;
        ctx.fill();
      } else {
        ctx.strokeStyle = color;
        ctx.lineWidth = 1.2;
        ctx.stroke();
      }
    };
    if (channel === 'luma') {
      draw(hist.luma, style.color || '#888', true);
    } else {
      ctx.globalCompositeOperation = 'lighter';
      draw(hist.red, 'rgba(255,60,60,0.55)', true);
      draw(hist.green, 'rgba(60,220,90,0.55)', true);
      draw(hist.blue, 'rgba(70,130,255,0.55)', true);
      ctx.globalCompositeOperation = 'source-over';
    }
  }, [hist, channel]);

  const pct = (v: number): string => f.percent(Math.round(v * 1000) / 1000, 1);
  return (
    <div className="space-y-2.5" data-testid="histogram-panel">
      <canvas ref={source} width={W} height={H} className="hidden" />
      <div className="relative overflow-hidden rounded-lg bg-raised p-2" aria-busy={!hist}>
        {hist ? null : <Skeleton className="absolute inset-0" />}
        <canvas ref={plot} width={W} height={80} className="block h-20 w-full text-muted-foreground" role="img" aria-label={t('tools.histogram.plotLabel')} data-testid="histogram-plot" />
      </div>
      <Segmented<Channel>
        label={t('tools.histogram.channel')}
        value={channel}
        onChange={setChannel}
        fill
        options={[
          { value: 'rgb', label: t('tools.histogram.rgb') },
          { value: 'luma', label: t('tools.histogram.luma') },
        ]}
      />
      {hist ? (
        <dl className="grid grid-cols-2 gap-2 text-xs" data-testid="histogram-clip">
          <div className="rounded-lg bg-raised px-2.5 py-1.5">
            <dt className="text-muted-foreground">{t('tools.histogram.highlights')}</dt>
            <dd className="flex items-center gap-1 tabular text-sm">
              {hist.highlights > 0.005 ? <AlertTriangle className="size-3.5 text-destructive" /> : null}
              {pct(hist.highlights)}
            </dd>
          </div>
          <div className="rounded-lg bg-raised px-2.5 py-1.5">
            <dt className="text-muted-foreground">{t('tools.histogram.shadows')}</dt>
            <dd className="flex items-center gap-1 tabular text-sm">
              {hist.shadows > 0.005 ? <AlertTriangle className="size-3.5 text-accent-text" /> : null}
              {pct(hist.shadows)}
            </dd>
          </div>
        </dl>
      ) : (
        <div className="grid grid-cols-2 gap-2">
          <Skeleton className="h-12" />
          <Skeleton className="h-12" />
        </div>
      )}
      <label className="flex items-center justify-between gap-3 text-sm">
        <span>{t('tools.histogram.showClipping')}</span>
        <Switch checked={warn} onCheckedChange={setWarn} aria-label={t('tools.histogram.showClipping')} data-testid="histogram-warn" />
      </label>
      <div className="relative overflow-hidden rounded-lg ring-1 ring-border">
        <canvas ref={picture} width={W} height={H} style={{ aspectRatio: `${W} / ${H}` }} className="block w-full" role="img" aria-label={t('tools.histogram.pictureLabel')} data-testid="histogram-picture" />
        {hist ? null : <Skeleton className="absolute inset-0" />}
      </div>
      {warn ? <p className="text-xs text-muted-foreground">{t('tools.histogram.legend')}</p> : null}
    </div>
  );
}
