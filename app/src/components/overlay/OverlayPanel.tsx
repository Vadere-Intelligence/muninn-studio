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
import { seconds1 } from '@/lib/edit';
import { overlayDescription, overlayLabel, overlays, patchMotion, patchOverlay, removeOverlay, reorderOverlay, SPLIT_SLOTS, splitPlacement, splitSlotOf } from '@/lib/overlay';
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

const SHAPES: { value: string; label: string; icon: React.ReactNode }[] = [
  { value: 'none', label: 'Recta', icon: <Square /> },
  { value: 'rounded', label: 'Redondeada', icon: <SquareDashed /> },
  { value: 'circle', label: 'Círculo', icon: <Circle /> },
  { value: 'heart', label: 'Corazón', icon: <Heart /> },
  { value: 'star', label: 'Estrella', icon: <Star /> },
  { value: 'soft', label: 'Borde suave', icon: <Cloud /> },
];

const ENTRANCES: [string, string][] = [
  ['none', 'Sin efecto'],
  ['fade', 'Aparecer'],
  ['pop', 'Rebote'],
  ['zoom', 'Zoom suave'],
  ['spin', 'Girando'],
  ['slide-right', 'Desde la izquierda'],
  ['slide-left', 'Desde la derecha'],
  ['slide-up', 'Desde abajo'],
  ['slide-down', 'Desde arriba'],
];
const EXITS: [string, string][] = [
  ['none', 'Sin efecto'],
  ['fade', 'Desvanecer'],
  ['pop', 'Encoger'],
  ['zoom', 'Zoom suave'],
  ['slide-right', 'Hacia la derecha'],
  ['slide-left', 'Hacia la izquierda'],
  ['slide-up', 'Hacia arriba'],
  ['slide-down', 'Hacia abajo'],
];
const IDLE: { value: string; label: string }[] = [
  { value: 'none', label: 'Quieta' },
  { value: 'bounce', label: 'Botar' },
  { value: 'float', label: 'Flotar' },
  { value: 'spin', label: 'Girar' },
  { value: 'pulse', label: 'Latir' },
  { value: 'sway', label: 'Balancear' },
];
const BLENDS: [string, string][] = [
  ['normal', 'Normal'],
  ['multiply', 'Multiplicar (oscurece)'],
  ['screen', 'Pantalla (aclara)'],
  ['overlay', 'Superponer (más contraste)'],
];
const KEYS: [string, string][] = [
  ['none', 'Ninguno'],
  ['green', 'Pantalla verde'],
  ['blue', 'Pantalla azul'],
  ['dark', 'Quitar lo oscuro'],
  ['light', 'Quitar lo claro'],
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

const pct = (v: number): string => `${Math.round(v * 100)} %`;

/** Split screen: the picture or video fills one half of the frame (or all of it). */
function Layout({ item, frame, onChange }: { item: OverlayItem; frame: { width: number; height: number }; onChange: (change: Partial<OverlayItem>) => void }): React.JSX.Element {
  const current = splitSlotOf(item, frame);
  return (
    <Section title="Pantalla dividida" hint="Que ocupe una mitad de la imagen, con la escena en la otra.">
      <div role="group" aria-label="Pantalla dividida" className="grid grid-cols-5 gap-1.5">
        {SPLIT_SLOTS.map((s) => (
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
  const entry = STICKER_CATALOG.find((s) => s.id === id);
  const src = entry ? `data:image/svg+xml;charset=utf-8,${encodeURIComponent(entry.svg)}` : '';
  return (
    <button type="button" onClick={onPick} aria-label={`Pegatina ${name}`} title={name} className="group grid aspect-square place-items-center rounded-xl bg-[#e4e8f0] p-2 ring-1 ring-border transition-[transform,box-shadow] duration-150 hover:scale-[1.04] hover:ring-accent focus-visible:scale-[1.04] focus-visible:ring-accent">
      <img src={src} alt="" draggable={false} className="size-full object-contain transition-transform duration-200 group-hover:-rotate-3" />
    </button>
  );
}

export function StickerPicker({ onPick }: { onPick: (id: string) => void }): React.JSX.Element {
  return (
    <>
      {STICKER_GROUPS.map((group) => (
        <Section key={group} title={group}>
          <div className="grid grid-cols-4 gap-2">
            {STICKER_CATALOG.filter((s) => s.group === group).map((s) => (
              <StickerTile key={s.id} id={s.id} name={s.name} onPick={() => onPick(s.id)} />
            ))}
          </div>
        </Section>
      ))}
    </>
  );
}

export function OverlayPanel({ session, id, clipStarts, filmSeconds, time, editingEnd, onEditingEnd, onSelect, onClose, onLive, onReveal, onAddSticker }: OverlayPanelProps): React.JSX.Element {
  const film = session.project.films[0]!;
  const list = overlays(film);
  const item = id ? list.find((o) => o.id === id) : undefined;

  if (!item) {
    return (
      <Shell title="Poner una pegatina" subtitle="Elige una y colócala en la imagen" onClose={onClose}>
        <StickerPicker onPick={onAddSticker} />
        {list.length > 0 ? (
          <Section title="Lo que hay encima de la película">
            <ul className="space-y-1">
              {list.map((o) => (
                <li key={o.id}>
                  <button type="button" onClick={() => onSelect(o.id)} className="flex w-full items-center justify-between gap-3 rounded-lg px-3 py-2 text-left text-sm hover:bg-raised">
                    <span className="truncate">{overlayLabel(o)}</span>
                    <span className="shrink-0 truncate text-xs text-muted-foreground">{o.kind === 'sticker' ? (STICKER_CATALOG.find((st) => `sticker:${st.id}` === o.source)?.name ?? '') : overlayDescription(o, film)}</span>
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
  const subtitle = isSticker ? (STICKER_CATALOG.find((s) => `sticker:${s.id}` === item.source)?.name ?? '') : overlayDescription(item, film);

  return (
    <Shell title={overlayLabel(item)} subtitle={subtitle || undefined} scrollKey={item.id} onClose={onClose}>
      <p className="text-xs text-muted-foreground">Arrástrala en la imagen. La esquina cambia el tamaño y el círculo de arriba la gira.</p>

      <Section title="Cuándo se ve">
        {onClip ? <SliderRow label="Empieza tras" value={item.start} min={0} max={20} step={0.1} format={(v) => `${seconds1(v)} s`} onCommit={(v) => edit({ start: v })} /> : <SliderRow label="Empieza en" value={item.start} min={0} max={600} step={0.5} format={(v) => `${seconds1(v)} s`} onCommit={(v) => edit({ start: v })} />}
        <SliderRow label="Cuánto dura" value={item.duration} min={0.5} max={Math.max(30, Math.ceil(item.duration))} step={0.5} format={(v) => `${seconds1(v)} s`} onLive={(v) => live({ duration: v })} onCommit={(v) => edit({ duration: v })} />
        <Button variant="secondary" className="w-full" onClick={() => edit({ anchor: 'time', clipId: null, start: 0, duration: Math.max(0.5, Math.round(filmSeconds * 10) / 10) })}>
          <Clapperboard /> Que se vea en toda la película
        </Button>
      </Section>

      {item.kind === 'video' ? <OverlaySound item={item} hasEffects={film.tracks.audio.some((t) => t.kind === 'effects')} onChange={edit} /> : null}

      <Section title="Tamaño y posición">
        {slider('Tamaño', 'width', 0.03, 1, 0.01, (v) => pct(v))}
        {slider('Giro', 'rotation', -180, 180, 1, (v) => `${Math.round(v)}°`)}
        {slider('Opacidad', 'opacity', 0.1, 1, 0.05, (v) => pct(v))}
      </Section>

      {isSticker ? null : <Layout item={item} frame={session.project.output} onChange={edit} />}

      <TrackSection session={session} item={item} isText={false} clipStarts={clipStarts} time={time} onPatch={(change) => edit(change as Partial<OverlayItem>)} />

      {isSticker ? (
        <Section title="Cómo se mueve">
          <div role="group" aria-label="Movimiento" className="grid grid-cols-3 gap-1.5">
            {IDLE.map((m) => (
              <button key={m.value} type="button" aria-pressed={item.animation.emphasis === m.value} onClick={() => edit({ animation: { ...item.animation, emphasis: m.value } })} className={cn('h-10 rounded-lg border text-sm transition-colors', item.animation.emphasis === m.value ? 'border-accent bg-accent/10 text-accent-text' : 'border-border hover:bg-raised')}>
                {m.label}
              </button>
            ))}
          </div>
        </Section>
      ) : (
        <Section title="Forma" hint="Recorta la foto o el vídeo con una forma.">
          <div role="group" aria-label="Forma" className="grid grid-cols-3 gap-1.5">
            {SHAPES.map((s) => (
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
            <span className="text-sm">Borde blanco</span>
            <Switch checked={item.border > 0} onCheckedChange={(on) => edit({ border: on ? 0.005 : 0 })} aria-label="Borde blanco" />
          </label>
          <label className="flex items-center justify-between gap-4">
            <span className="text-sm">Sombra</span>
            <Switch checked={item.shadow > 0} onCheckedChange={(on) => edit({ shadow: on ? 0.6 : 0 })} aria-label="Sombra" />
          </label>
          {item.mask.shape === 'none' ? slider('Esquinas redondeadas', 'radius', 0, 0.5, 0.01, (v) => pct(v * 2)) : null}
        </Section>
      )}

      <Section title="Cómo entra y sale">
        <SelectRow label="Entrada" value={item.animation.in} options={ENTRANCES} onChange={(v) => edit({ animation: { ...item.animation, in: v } })} />
        <SelectRow label="Salida" value={item.animation.out} options={EXITS} onChange={(v) => edit({ animation: { ...item.animation, out: v } })} />
      </Section>

      <Section title="Recorrido" hint="Que se vaya moviendo por la imagen mientras se ve.">
        <label className="flex items-center justify-between gap-4">
          <span className="text-sm">Ir a otro sitio</span>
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
            aria-label="Ir a otro sitio"
          />
        </label>
        {hasMotion ? (
          <>
            <Segmented
              label="Qué punto del recorrido editas"
              className="w-full [&>button]:flex-1"
              value={editingEnd ? 'end' : 'start'}
              onChange={(v) => {
                onEditingEnd(v === 'end');
                onReveal(item.id, v === 'end' ? 'end' : 'start');
              }}
              options={[
                { value: 'start', label: 'Dónde empieza' },
                { value: 'end', label: 'Dónde acaba' },
              ]}
            />
            <p className="text-xs text-muted-foreground">Arrastra en la imagen: ahora editas {editingEnd ? 'dónde acaba' : 'dónde empieza'}.</p>
          </>
        ) : null}
      </Section>

      <Collapsible.Root>
        <Collapsible.Trigger className="group flex h-10 w-full items-center justify-between gap-2 rounded-lg px-1 text-sm font-medium hover:text-accent-text">
          Más opciones
          <ChevronDown className="size-4 text-muted-foreground transition-transform group-data-[state=open]:rotate-180" />
        </Collapsible.Trigger>
        <Collapsible.Content className="space-y-4 pb-2 pt-2">
          {isSticker ? null : (
            <Button
              variant="secondary"
              className="w-full"
              onClick={() => edit({ role: 'logo', anchor: 'time', clipId: null, start: 0, duration: Math.max(0.5, Math.round(filmSeconds * 10) / 10), width: 0.11, x: 0.9, y: 0.11, rotation: 0, opacity: 0.85, fit: 'contain', radius: 0, border: 0, shadow: 0, mask: { ...item.mask, shape: 'none' }, aspect: 0, motion: null, animation: { ...item.animation, in: 'fade', out: 'fade', emphasis: 'none' } })}
            >
              <Stamp /> Ponerla como logotipo en la esquina
            </Button>
          )}
          <SelectRow label="Mezcla con la imagen" value={item.blend} options={BLENDS} onChange={(v) => edit({ blend: v as OverlayItem['blend'] })} />
          {isSticker ? null : (
            <>
              <SelectRow label="Quitar un color" value={choice} options={KEYS} onChange={(v) => edit({ key: keyFor(v, item), ...(v !== 'none' ? { border: 0, shadow: 0, radius: 0 } : {}) })} />
              {item.key.mode !== 'none' ? (
                <>
                  <SliderRow label={item.key.mode === 'luma' ? 'Nivel' : 'Cuánto color quita'} value={item.key.tolerance} min={0} max={1} step={0.01} format={pct} onLive={(v) => live({ key: { ...item.key, tolerance: v } })} onCommit={(v) => edit({ key: { ...item.key, tolerance: v } })} />
                  <SliderRow label="Borde suave" value={item.key.softness} min={0} max={1} step={0.01} format={pct} onLive={(v) => live({ key: { ...item.key, softness: v } })} onCommit={(v) => edit({ key: { ...item.key, softness: v } })} />
                  {item.key.mode === 'chroma' ? <SliderRow label="Quitar el reflejo verde del borde" value={item.key.spill} min={0} max={1} step={0.01} format={pct} onLive={(v) => live({ key: { ...item.key, spill: v } })} onCommit={(v) => edit({ key: { ...item.key, spill: v } })} /> : null}
                </>
              ) : null}
              <Segmented
                label="Cómo cabe la imagen"
                className="w-full [&>button]:flex-1"
                value={item.fit}
                onChange={(v) => edit({ fit: v })}
                options={[
                  { value: 'cover', label: 'Rellenar' },
                  { value: 'contain', label: 'Entera' },
                ]}
              />
              {slider('Zoom dentro del marco', 'zoom', 1, 3, 0.05, (v) => pct(v))}
              <SliderRow label="Suavizar el borde" value={item.mask.feather} min={0} max={1} step={0.05} format={pct} onLive={(v) => live({ mask: { ...item.mask, feather: v } })} onCommit={(v) => edit({ mask: { ...item.mask, feather: v } })} />
              <label className="flex items-center justify-between gap-4">
                <span className="text-sm">Desvanecer por un lado</span>
                <Switch checked={!!gradient} onCheckedChange={(on) => edit({ mask: { ...item.mask, gradient: on ? { angle: 0, from: 0.4, to: 1 } : null } })} aria-label="Desvanecer por un lado" />
              </label>
              {gradient ? (
                <>
                  <SliderRow label="Hacia dónde" value={gradient.angle} min={0} max={360} step={5} format={(v) => `${Math.round(v)}°`} onLive={(v) => live({ mask: { ...item.mask, gradient: { ...gradient, angle: v } } })} onCommit={(v) => edit({ mask: { ...item.mask, gradient: { ...gradient, angle: v } } })} />
                  <SliderRow label="Desde dónde" value={gradient.from} min={0} max={0.95} step={0.05} format={pct} onLive={(v) => live({ mask: { ...item.mask, gradient: { ...gradient, from: v, to: Math.max(gradient.to, v + 0.05) } } })} onCommit={(v) => edit({ mask: { ...item.mask, gradient: { ...gradient, from: v, to: Math.max(gradient.to, v + 0.05) } } })} />
                </>
              ) : null}
            </>
          )}
          {slider('Sombra', 'shadow', 0, 1, 0.05, pct)}
          <SliderRow label="Duración de la entrada" value={item.animation.inSeconds} min={0.1} max={3} step={0.1} format={(v) => `${seconds1(v)} s`} onCommit={(v) => edit({ animation: { ...item.animation, inSeconds: v } })} />
          <SliderRow label="Duración de la salida" value={item.animation.outSeconds} min={0.1} max={3} step={0.1} format={(v) => `${seconds1(v)} s`} onCommit={(v) => edit({ animation: { ...item.animation, outSeconds: v } })} />
          <Segmented
            label="A qué va pegada"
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
              { value: 'clip', label: 'A la escena' },
              { value: 'time', label: 'Al tiempo' },
            ]}
          />
          <div className="grid grid-cols-2 gap-2">
            <Button variant="secondary" onClick={() => session.edit((p) => reorderOverlay(p, item.id, 1), { kind: 'none' })}>
              <ArrowUpToLine /> Delante
            </Button>
            <Button variant="secondary" onClick={() => session.edit((p) => reorderOverlay(p, item.id, -1), { kind: 'none' })}>
              <ArrowDownToLine /> Detrás
            </Button>
          </div>
        </Collapsible.Content>
      </Collapsible.Root>

      <div className="space-y-2 border-t border-border pt-5">
        <Button variant="secondary" className="w-full" onClick={() => (isSticker ? onSelect(null) : onClose())}>
          <Check /> {isSticker ? 'Poner otra pegatina' : 'Listo'}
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
          <Trash2 /> Quitar
        </Button>
      </div>
    </Shell>
  );
}
