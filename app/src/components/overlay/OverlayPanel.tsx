import { ArrowDownToLine, ArrowUpToLine, Check, ChevronDown, Circle, Clapperboard, Cloud, Heart, Stamp, Square, SquareDashed, Star, Trash2 } from 'lucide-react';
import { Collapsible } from 'radix-ui';
import * as React from 'react';
import { STICKER_CATALOG, STICKER_GROUPS, type OverlayItem } from 'muninn-renderer';
import { choiceClass, Section, Shell } from '@/components/inspector/parts';
import { Button } from '@/components/ui/button';
import { Segmented } from '@/components/ui/segmented';
import { Switch } from '@/components/ui/switch';
import { SelectRow } from '@/components/text/TextPanel';
import { TrackSection } from '@/components/track/TrackSection';
import { ParticlePanel } from '@/components/overlay/ParticlePanel';
import { BlurPanel } from '@/components/overlay/BlurPanel';
import { OverlaySound } from '@/components/overlay/OverlaySound';
import { SliderRow } from '@/components/text/TextPanel';
import { dataLabel } from '@/lib/dataLabels';
import { f, t, useT } from '@/lib/i18n';
import { overlayDescription, overlayLabel, overlays, patchMotion, patchOverlay, removeOverlay, reorderOverlay, splitSlots, splitPlacement, splitSlotOf } from '@/lib/overlay';
import type { Session } from '@/lib/session';
import { cn } from '@/lib/utils';

export interface OverlayPanelProps {
  session: Session;
  /** Overlay being edited; null shows the picker of what to add. */
  id: string | null;
  /** Seconds from the start of each scene, to place a new overlay on the one under the playhead. */
  clipStarts: Map<string, number>;
  /** Length of the whole film, for "all the film". */
  filmSeconds: number;
  /** Playhead, in film seconds. */
  time: number;
  editingEnd: boolean;
  onEditingEnd: (end: boolean) => void;
  onSelect: (id: string | null) => void;
  onClose: () => void;
  /** Changes an overlay in the preview right away, without saving (sliders while moving). */
  onLive: (id: string, change: Partial<OverlayItem>) => void;
  /** Moves the playhead to where the overlay can be seen. */
  onReveal: (id: string, at?: 'start' | 'end') => void;
  /** Adds a sticker at the playhead. */
  onAddSticker: (stickerId: string) => void;
}

const shapes = (): { value: string; label: string; icon: React.ReactNode }[] => [
  { value: 'none', label: t('overlay.panel.shapeNone'), icon: <Square /> },
  { value: 'rounded', label: t('overlay.panel.shapeRounded'), icon: <SquareDashed /> },
  { value: 'circle', label: t('overlay.panel.shapeCircle'), icon: <Circle /> },
  { value: 'heart', label: t('overlay.panel.shapeHeart'), icon: <Heart /> },
  { value: 'star', label: t('overlay.panel.shapeStar'), icon: <Star /> },
  { value: 'soft', label: t('overlay.panel.shapeSoft'), icon: <Cloud /> },
];

const entrances = (): [string, string][] => [
  ['none', t('overlay.panel.noEffect')],
  ['fade', t('overlay.panel.fadeIn')],
  ['pop', t('overlay.panel.pop')],
  ['zoom', t('overlay.panel.zoom')],
  ['spin', t('overlay.panel.spinIn')],
  ['slide-right', t('overlay.panel.fromLeft')],
  ['slide-left', t('overlay.panel.fromRight')],
  ['slide-up', t('overlay.panel.fromBottom')],
  ['slide-down', t('overlay.panel.fromTop')],
];
const exits = (): [string, string][] => [
  ['none', t('overlay.panel.noEffect')],
  ['fade', t('overlay.panel.fadeOut')],
  ['pop', t('overlay.panel.shrink')],
  ['zoom', t('overlay.panel.zoom')],
  ['slide-right', t('overlay.panel.toRight')],
  ['slide-left', t('overlay.panel.toLeft')],
  ['slide-up', t('overlay.panel.toTop')],
  ['slide-down', t('overlay.panel.toBottom')],
];
const idle = (): { value: string; label: string }[] => [
  { value: 'none', label: t('overlay.panel.idleNone') },
  { value: 'bounce', label: t('overlay.panel.idleBounce') },
  { value: 'float', label: t('overlay.panel.idleFloat') },
  { value: 'spin', label: t('overlay.panel.idleSpin') },
  { value: 'pulse', label: t('overlay.panel.idlePulse') },
  { value: 'sway', label: t('overlay.panel.idleSway') },
];
const blends = (): [string, string][] => [
  ['normal', t('overlay.panel.blendNormal')],
  ['multiply', t('overlay.panel.blendMultiply')],
  ['screen', t('overlay.panel.blendScreen')],
  ['overlay', t('overlay.panel.blendOverlay')],
];
const keys = (): [string, string][] => [
  ['none', t('common.none')],
  ['green', t('overlay.panel.keyGreen')],
  ['blue', t('overlay.panel.keyBlue')],
  ['dark', t('overlay.panel.keyDark')],
  ['light', t('overlay.panel.keyLight')],
];

function keyChoice(item: OverlayItem): string {
  const k = item.key;
  if (k.mode === 'chroma') {
    return k.color.toLowerCase() === '#0040ff' ? 'blue' : 'green';
  }
  if (k.mode === 'luma') {
    return k.invert ? 'light' : 'dark';
  }
  return 'none';
}

function keyFor(choice: string, item: OverlayItem): OverlayItem['key'] {
  const base = { ...item.key, tolerance: item.key.mode === 'none' ? (choice === 'dark' || choice === 'light' ? 0.3 : 0.35) : item.key.tolerance };
  switch (choice) {
    case 'green':
      return { ...base, mode: 'chroma', color: '#00ff00', invert: false };
    case 'blue':
      return { ...base, mode: 'chroma', color: '#0040ff', invert: false };
    case 'dark':
      return { ...base, mode: 'luma', invert: false };
    case 'light':
      return { ...base, mode: 'luma', invert: true };
    default:
      return { ...item.key, mode: 'none' };
  }
}

const pct = (v: number): string => f.percent(v);
const secs = (v: number): string => t('common.seconds_short', { value: f.number(v, 1) });

/** Split screen: the picture or video fills one half of the frame (or all of it). */
function Layout({ item, frame, onChange }: { item: OverlayItem; frame: { width: number; height: number }; onChange: (change: Partial<OverlayItem>) => void }): React.JSX.Element {
  useT();
  const current = splitSlotOf(item, frame);
  return (
    <Section title={t('overlay.panel.splitTitle')} hint={t('overlay.panel.splitHint')}>
      <div role="group" aria-label={t('overlay.panel.splitTitle')} className="grid grid-cols-5 gap-1.5">
        {splitSlots().map((s) => (
          <button
            key={s.value}
            type="button"
            title={s.label}
            aria-label={s.label}
            aria-pressed={current === s.value}
            onClick={() => onChange(splitPlacement(s.value, frame))}
            className={cn('grid h-12 place-items-center rounded-lg border transition-colors', current === s.value ? 'border-accent bg-accent/10' : 'border-border hover:bg-raised')}
          >
            <span className="relative block h-6 w-9 overflow-hidden rounded-[3px] border border-current text-muted-foreground">
              <span className={cn('absolute bg-accent', s.value === 'left' && 'inset-y-0 left-0 w-1/2', s.value === 'right' && 'inset-y-0 right-0 w-1/2', s.value === 'top' && 'inset-x-0 top-0 h-1/2', s.value === 'bottom' && 'inset-x-0 bottom-0 h-1/2', s.value === 'full' && 'inset-0')} />
            </span>
          </button>
        ))}
      </div>
    </Section>
  );
}

/** One sticker as a tile: the same SVG the renderer draws. */
function StickerTile({ id, name, onPick }: { id: string; name: string; onPick: () => void }): React.JSX.Element {
  useT();
  const entry = STICKER_CATALOG.find((s) => s.id === id);
  const src = entry ? `data:image/svg+xml;charset=utf-8,${encodeURIComponent(entry.svg)}` : '';
  return (
    <button type="button" onClick={onPick} aria-label={t('overlay.panel.stickerNamed', { name })} title={name} className="group grid aspect-square place-items-center rounded-xl bg-[#e4e8f0] p-2 ring-1 ring-border transition-[transform,box-shadow] duration-150 hover:scale-[1.04] hover:ring-accent focus-visible:scale-[1.04] focus-visible:ring-accent">
      <img src={src} alt="" draggable={false} className="size-full object-contain transition-transform duration-200 group-hover:-rotate-3" />
    </button>
  );
}

export function StickerPicker({ onPick }: { onPick: (id: string) => void }): React.JSX.Element {
  useT();
  return (
    <>
      {STICKER_GROUPS.map((group) => (
        <Section key={group} title={dataLabel('stickerGroup', group, group)}>
          <div className="grid grid-cols-4 gap-2">
            {STICKER_CATALOG.filter((s) => s.group === group).map((s) => (
              <StickerTile key={s.id} id={s.id} name={dataLabel('sticker', s.id, s.name)} onPick={() => onPick(s.id)} />
            ))}
          </div>
        </Section>
      ))}
    </>
  );
}

function stickerName(source: string): string {
  const entry = STICKER_CATALOG.find((s) => `sticker:${s.id}` === source);
  return entry ? dataLabel('sticker', entry.id, entry.name) : '';
}

export function OverlayPanel({ session, id, clipStarts, filmSeconds, time, editingEnd, onEditingEnd, onSelect, onClose, onLive, onReveal, onAddSticker }: OverlayPanelProps): React.JSX.Element {
  useT();
  const film = session.project.films[0]!;
  const list = overlays(film);
  const item = id ? list.find((o) => o.id === id) : undefined;

  if (!item) {
    return (
      <Shell title={t('overlay.panel.stickerTitle')} subtitle={t('overlay.panel.stickerSubtitle')} onClose={onClose}>
        <StickerPicker onPick={onAddSticker} />
        {list.length > 0 ? (
          <Section title={t('overlay.panel.onTop')}>
            <ul className="space-y-1">
              {list.map((o) => (
                <li key={o.id}>
                  <button type="button" onClick={() => onSelect(o.id)} className="flex w-full items-center justify-between gap-3 rounded-lg px-3 py-2 text-left text-sm hover:bg-raised">
                    <span className="truncate">{overlayLabel(o)}</span>
                    <span className="shrink-0 truncate text-xs text-muted-foreground">{o.kind === 'sticker' ? stickerName(o.source) : overlayDescription(o, film)}</span>
                  </button>
                </li>
              ))}
            </ul>
          </Section>
        ) : null}
      </Shell>
    );
  }

  if (item.kind === 'particles') {
    return <ParticlePanel session={session} item={item} filmSeconds={filmSeconds} onClose={onClose} onLive={onLive} />;
  }

  if (item.kind === 'blur') {
    return <BlurPanel session={session} item={item} clipStarts={clipStarts} filmSeconds={filmSeconds} time={time} onSelect={onSelect} onClose={onClose} onLive={onLive} />;
  }

  const edit = (change: Partial<OverlayItem>): void => session.edit((p) => patchOverlay(p, item.id, change), { kind: 'none' });
  const live = (change: Partial<OverlayItem>): void => onLive(item.id, change);
  const slider = (label: string, key: 'width' | 'rotation' | 'opacity' | 'radius' | 'shadow' | 'zoom', min: number, max: number, step: number, format: (v: number) => string): React.JSX.Element => (
    <SliderRow label={label} value={item[key]} min={min} max={max} step={step} format={format} onLive={(v) => live({ [key]: v })} onCommit={(v) => edit({ [key]: v })} />
  );
  const isSticker = item.kind === 'sticker';
  const hasMotion = !!item.motion;
  const onClip = item.anchor === 'clip';
  const gradient = item.mask.gradient;
  const choice = keyChoice(item);
  const subtitle = isSticker ? stickerName(item.source) : overlayDescription(item, film);

  return (
    <Shell title={overlayLabel(item)} subtitle={subtitle || undefined} scrollKey={item.id} onClose={onClose}>
      <p className="text-xs text-muted-foreground">{t('overlay.panel.dragHint')}</p>

      <Section title={t('overlay.when.title')}>
        {onClip ? <SliderRow label={t('overlay.when.startsAfter')} value={item.start} min={0} max={20} step={0.1} format={secs} onCommit={(v) => edit({ start: v })} /> : <SliderRow label={t('overlay.when.startsAt')} value={item.start} min={0} max={600} step={0.5} format={secs} onCommit={(v) => edit({ start: v })} />}
        <SliderRow label={t('overlay.when.length')} value={item.duration} min={0.5} max={Math.max(30, Math.ceil(item.duration))} step={0.5} format={secs} onLive={(v) => live({ duration: v })} onCommit={(v) => edit({ duration: v })} />
        <Button variant="secondary" className="w-full" onClick={() => edit({ anchor: 'time', clipId: null, start: 0, duration: Math.max(0.5, Math.round(filmSeconds * 10) / 10) })}>
          <Clapperboard /> {t('overlay.when.wholeFilm')}
        </Button>
      </Section>

      {item.kind === 'video' ? <OverlaySound item={item} hasEffects={film.tracks.audio.some((t) => t.kind === 'effects')} onChange={edit} /> : null}

      <Section title={t('overlay.panel.sizePosition')}>
        {slider(t('common.size'), 'width', 0.03, 1, 0.01, (v) => pct(v))}
        {slider(t('overlay.panel.rotation'), 'rotation', -180, 180, 1, (v) => `${f.number(v, 0)}°`)}
        {slider(t('common.opacity'), 'opacity', 0.1, 1, 0.05, (v) => pct(v))}
      </Section>

      {isSticker ? null : <Layout item={item} frame={session.project.output} onChange={edit} />}

      <TrackSection session={session} item={item} isText={false} clipStarts={clipStarts} time={time} onPatch={(change) => edit(change as Partial<OverlayItem>)} />

      {isSticker ? (
        <Section title={t('overlay.panel.idleTitle')}>
          <div role="group" aria-label={t('overlay.panel.idleLabel')} className="grid grid-cols-3 gap-1.5">
            {idle().map((m) => (
              <button key={m.value} type="button" aria-pressed={item.animation.emphasis === m.value} onClick={() => edit({ animation: { ...item.animation, emphasis: m.value } })} className={cn('h-10 rounded-lg border text-sm transition-colors', item.animation.emphasis === m.value ? 'border-accent bg-accent/10 text-accent-text' : 'border-border hover:bg-raised')}>
                {m.label}
              </button>
            ))}
          </div>
        </Section>
      ) : (
        <Section title={t('overlay.blur.shape')} hint={t('overlay.panel.shapeHint')}>
          <div role="group" aria-label={t('overlay.blur.shape')} className="grid grid-cols-3 gap-1.5">
            {shapes().map((s) => (
              <button
                key={s.value}
                type="button"
                aria-pressed={item.mask.shape === s.value}
                onClick={() => edit({ mask: { ...item.mask, shape: s.value }, ...(['circle', 'heart', 'star', 'soft'].includes(s.value) && item.aspect === 0 ? { aspect: 1 } : {}), ...(s.value === 'none' && item.aspect === 1 && item.kind !== 'sticker' ? { aspect: 0 } : {}) })}
                className={cn('flex h-14 flex-col items-center justify-center gap-1 rounded-lg text-[11px] [&_svg]:size-4', choiceClass(item.mask.shape === s.value))}
              >
                {s.icon}
                {s.label}
              </button>
            ))}
          </div>
          <label className="flex items-center justify-between gap-4 pt-1">
            <span className="text-sm">{t('overlay.panel.whiteBorder')}</span>
            <Switch checked={item.border > 0} onCheckedChange={(on) => edit({ border: on ? 0.005 : 0 })} aria-label={t('overlay.panel.whiteBorder')} />
          </label>
          <label className="flex items-center justify-between gap-4">
            <span className="text-sm">{t('overlay.panel.shadow')}</span>
            <Switch checked={item.shadow > 0} onCheckedChange={(on) => edit({ shadow: on ? 0.6 : 0 })} aria-label={t('overlay.panel.shadow')} />
          </label>
          {item.mask.shape === 'none' ? slider(t('overlay.collage.corners'), 'radius', 0, 0.5, 0.01, (v) => pct(v * 2)) : null}
        </Section>
      )}

      <Section title={t('overlay.panel.inOut')}>
        <SelectRow label={t('overlay.panel.entrance')} value={item.animation.in} options={entrances()} onChange={(v) => edit({ animation: { ...item.animation, in: v } })} />
        <SelectRow label={t('overlay.panel.exit')} value={item.animation.out} options={exits()} onChange={(v) => edit({ animation: { ...item.animation, out: v } })} />
      </Section>

      <Section title={t('overlay.panel.pathTitle')} hint={t('overlay.panel.pathHint')}>
        <label className="flex items-center justify-between gap-4">
          <span className="text-sm">{t('overlay.panel.goElsewhere')}</span>
          <Switch
            checked={hasMotion}
            onCheckedChange={(on) => {
              if (on) {
                const dx = item.x > 0.5 ? -0.22 : 0.22;
                edit({ motion: patchMotion(item, { x: Math.min(0.9, Math.max(0.1, item.x + dx)), y: item.y, width: item.width, rotation: item.rotation }) });
                onEditingEnd(true);
                onReveal(item.id, 'end');
              } else {
                onEditingEnd(false);
                edit({ motion: null });
              }
            }}
            aria-label={t('overlay.panel.goElsewhere')}
          />
        </label>
        {hasMotion ? (
          <>
            <Segmented
              label={t('overlay.panel.whichPoint')}
              className="w-full [&>button]:flex-1"
              value={editingEnd ? 'end' : 'start'}
              onChange={(v) => {
                onEditingEnd(v === 'end');
                onReveal(item.id, v === 'end' ? 'end' : 'start');
              }}
              options={[
                { value: 'start', label: t('overlay.panel.whereStarts') },
                { value: 'end', label: t('overlay.panel.whereEnds') },
              ]}
            />
            <p className="text-xs text-muted-foreground">{editingEnd ? t('overlay.panel.editingEnd') : t('overlay.panel.editingStart')}</p>
          </>
        ) : null}
      </Section>

      <Collapsible.Root>
        <Collapsible.Trigger className="group flex h-10 w-full items-center justify-between gap-2 rounded-lg px-1 text-sm font-medium hover:text-accent-text">
          {t('overlay.collage.moreOptions')}
          <ChevronDown className="size-4 text-muted-foreground transition-transform group-data-[state=open]:rotate-180" />
        </Collapsible.Trigger>
        <Collapsible.Content className="space-y-4 pb-2 pt-2">
          {isSticker ? null : (
            <Button
              variant="secondary"
              className="w-full"
              onClick={() => edit({ role: 'logo', anchor: 'time', clipId: null, start: 0, duration: Math.max(0.5, Math.round(filmSeconds * 10) / 10), width: 0.11, x: 0.9, y: 0.11, rotation: 0, opacity: 0.85, fit: 'contain', radius: 0, border: 0, shadow: 0, mask: { ...item.mask, shape: 'none' }, aspect: 0, motion: null, animation: { ...item.animation, in: 'fade', out: 'fade', emphasis: 'none' } })}
            >
              <Stamp /> {t('overlay.panel.makeLogo')}
            </Button>
          )}
          <SelectRow label={t('overlay.panel.blend')} value={item.blend} options={blends()} onChange={(v) => edit({ blend: v as OverlayItem['blend'] })} />
          {isSticker ? null : (
            <>
              <SelectRow label={t('overlay.panel.removeColour')} value={choice} options={keys()} onChange={(v) => edit({ key: keyFor(v, item), ...(v !== 'none' ? { border: 0, shadow: 0, radius: 0 } : {}) })} />
              {item.key.mode !== 'none' ? (
                <>
                  <SliderRow label={item.key.mode === 'luma' ? t('overlay.panel.level') : t('overlay.panel.howMuchColour')} value={item.key.tolerance} min={0} max={1} step={0.01} format={pct} onLive={(v) => live({ key: { ...item.key, tolerance: v } })} onCommit={(v) => edit({ key: { ...item.key, tolerance: v } })} />
                  <SliderRow label={t('overlay.blur.feather')} value={item.key.softness} min={0} max={1} step={0.01} format={pct} onLive={(v) => live({ key: { ...item.key, softness: v } })} onCommit={(v) => edit({ key: { ...item.key, softness: v } })} />
                  {item.key.mode === 'chroma' ? <SliderRow label={t('overlay.panel.despill')} value={item.key.spill} min={0} max={1} step={0.01} format={pct} onLive={(v) => live({ key: { ...item.key, spill: v } })} onCommit={(v) => edit({ key: { ...item.key, spill: v } })} /> : null}
                </>
              ) : null}
              <Segmented
                label={t('overlay.panel.fit')}
                className="w-full [&>button]:flex-1"
                value={item.fit}
                onChange={(v) => edit({ fit: v })}
                options={[
                  { value: 'cover', label: t('overlay.panel.fitCover') },
                  { value: 'contain', label: t('overlay.panel.fitContain') },
                ]}
              />
              {slider(t('overlay.panel.zoomInside'), 'zoom', 1, 3, 0.05, (v) => pct(v))}
              <SliderRow label={t('overlay.panel.softenEdge')} value={item.mask.feather} min={0} max={1} step={0.05} format={pct} onLive={(v) => live({ mask: { ...item.mask, feather: v } })} onCommit={(v) => edit({ mask: { ...item.mask, feather: v } })} />
              <label className="flex items-center justify-between gap-4">
                <span className="text-sm">{t('overlay.panel.fadeSide')}</span>
                <Switch checked={!!gradient} onCheckedChange={(on) => edit({ mask: { ...item.mask, gradient: on ? { angle: 0, from: 0.4, to: 1 } : null } })} aria-label={t('overlay.panel.fadeSide')} />
              </label>
              {gradient ? (
                <>
                  <SliderRow label={t('overlay.panel.fadeTowards')} value={gradient.angle} min={0} max={360} step={5} format={(v) => `${f.number(v, 0)}°`} onLive={(v) => live({ mask: { ...item.mask, gradient: { ...gradient, angle: v } } })} onCommit={(v) => edit({ mask: { ...item.mask, gradient: { ...gradient, angle: v } } })} />
                  <SliderRow label={t('overlay.panel.fadeFrom')} value={gradient.from} min={0} max={0.95} step={0.05} format={pct} onLive={(v) => live({ mask: { ...item.mask, gradient: { ...gradient, from: v, to: Math.max(gradient.to, v + 0.05) } } })} onCommit={(v) => edit({ mask: { ...item.mask, gradient: { ...gradient, from: v, to: Math.max(gradient.to, v + 0.05) } } })} />
                </>
              ) : null}
            </>
          )}
          {slider(t('overlay.panel.shadow'), 'shadow', 0, 1, 0.05, pct)}
          <SliderRow label={t('overlay.panel.inLength')} value={item.animation.inSeconds} min={0.1} max={3} step={0.1} format={secs} onCommit={(v) => edit({ animation: { ...item.animation, inSeconds: v } })} />
          <SliderRow label={t('overlay.panel.outLength')} value={item.animation.outSeconds} min={0.1} max={3} step={0.1} format={secs} onCommit={(v) => edit({ animation: { ...item.animation, outSeconds: v } })} />
          <Segmented
            label={t('overlay.panel.stuckTo')}
            className="w-full [&>button]:flex-1"
            value={item.anchor === 'clip' ? 'clip' : 'time'}
            onChange={(v) => {
              if (v === 'time' && item.anchor === 'clip') {
                const base = item.clipId ? clipStarts.get(item.clipId) : undefined;
                edit({ anchor: 'time', clipId: null, start: Math.max(0, (base ?? 0) + item.start) });
              } else if (v === 'clip' && item.anchor !== 'clip') {
                let best: string | null = null;
                for (const [cid, s] of clipStarts) {
                  if (s <= item.start + 0.001 && (best === null || s >= (clipStarts.get(best) ?? 0))) {
                    best = cid;
                  }
                }
                edit(best ? { anchor: 'clip', clipId: best, start: Math.max(0, item.start - (clipStarts.get(best) ?? 0)) } : {});
              }
            }}
            options={[
              { value: 'clip', label: t('overlay.panel.toScene') },
              { value: 'time', label: t('overlay.panel.toTime') },
            ]}
          />
          <div className="grid grid-cols-2 gap-2">
            <Button variant="secondary" onClick={() => session.edit((p) => reorderOverlay(p, item.id, 1), { kind: 'none' })}>
              <ArrowUpToLine /> {t('overlay.panel.front')}
            </Button>
            <Button variant="secondary" onClick={() => session.edit((p) => reorderOverlay(p, item.id, -1), { kind: 'none' })}>
              <ArrowDownToLine /> {t('overlay.panel.back')}
            </Button>
          </div>
        </Collapsible.Content>
      </Collapsible.Root>

      <div className="space-y-2 border-t border-border pt-5">
        <Button variant="secondary" className="w-full" onClick={() => (isSticker ? onSelect(null) : onClose())}>
          <Check /> {isSticker ? t('overlay.panel.anotherSticker') : t('overlay.panel.done')}
        </Button>
        <Button
          variant="danger"
          className="w-full"
          onClick={() => {
            onEditingEnd(false);
            session.edit((p) => removeOverlay(p, item.id), { kind: 'none' });
            onSelect(null);
          }}
        >
          <Trash2 /> {t('common.remove')}
        </Button>
      </div>
    </Shell>
  );
}
