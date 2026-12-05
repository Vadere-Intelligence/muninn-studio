import { ChevronDown, Trash2 } from 'lucide-react';
import { Collapsible } from 'radix-ui';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { FONT_CATALOG, slotPosition, type TextItem } from 'muninn-renderer';
import { choiceClass, Section, Shell } from '@/components/inspector/parts';
import { TemplatePicker } from '@/components/text/TemplatePicker';
import { TrackSection } from '@/components/track/TrackSection';
import { Button } from '@/components/ui/button';
import { Segmented } from '@/components/ui/segmented';
import { Slider } from '@/components/ui/slider';
import { Switch } from '@/components/ui/switch';
import { seconds1 } from '@/lib/edit';
import { SuggestBox } from '@/components/text/SuggestBox';
import { chapterOfClip, suggest } from '@/lib/suggest';
import type { Session } from '@/lib/session';
import { addText, anchorAt, itemFromTemplate, nextTextId, patchText, removeText, restyle, templateById, textItems } from '@/lib/text';
import { Select } from '@/components/ui/select';
import { cn } from '@/lib/utils';

export const ENTRANCES: [string, string][] = [
  ['none', 'Sin efecto'],
  ['fade', 'Aparecer'],
  ['slide-up', 'Subir'],
  ['slide-down', 'Bajar'],
  ['slide-left', 'Desde la derecha'],
  ['slide-right', 'Desde la izquierda'],
  ['typewriter', 'Máquina de escribir'],
  ['pop', 'Rebote'],
  ['blur-in', 'Desenfoque'],
  ['letters', 'Letra a letra'],
  ['words', 'Palabra a palabra'],
  ['zoom', 'Zoom suave'],
];
export const EXITS: [string, string][] = [
  ['none', 'Sin efecto'],
  ['fade', 'Desvanecer'],
  ['slide-up', 'Subir'],
  ['slide-down', 'Bajar'],
  ['slide-left', 'Hacia la izquierda'],
  ['slide-right', 'Hacia la derecha'],
  ['pop', 'Encoger'],
  ['blur-out', 'Desenfocar'],
];
const EMPHASIS: [string, string][] = [
  ['none', 'Ninguno'],
  ['slow-zoom', 'Zoom lento'],
  ['float', 'Flotar'],
];
const EASINGS: [string, string][] = [
  ['ease-out', 'Suave al final'],
  ['ease-out-cubic', 'Rápida y suave'],
  ['ease-out-back', 'Con rebote'],
  ['ease-in-out', 'Suave'],
  ['linear', 'Constante'],
];
const SWATCHES = ['#ffffff', '#f4b24b', '#ffd166', '#ff5d8f', '#7bd3ea', '#a5e887', '#1a1a1a'];

export function SelectRow({ label, value, options, onChange }: { label: string; value: string; options: [string, string][]; onChange: (v: string) => void }): React.JSX.Element {
  // The drop-down does not accept an empty value: it travels as a word of its own.
  const EMPTY = '__empty__';
  return (
    <div className="flex items-center justify-between gap-3">
      <span className="text-sm">{label}</span>
      <Select label={label} value={value === '' ? EMPTY : value} onChange={(v) => onChange(v === EMPTY ? '' : v)} options={options.map(([v, l]) => ({ value: v === '' ? EMPTY : v, label: l }))} className="min-w-0 max-w-[190px] flex-1" />
    </div>
  );
}

/** A slider that shows its change in the preview while it moves and saves it when let go. */
export function SliderRow({ label, value, min, max, step, format, onLive, onCommit }: { label: string; value: number; min: number; max: number; step: number; format?: (v: number) => string; onLive?: (v: number) => void; onCommit: (v: number) => void }): React.JSX.Element {
  const [draft, setDraft] = useState<number | null>(null);
  const shown = draft ?? value;
  return (
    <div className="space-y-0.5">
      <div className="flex items-center justify-between text-sm">
        <span>{label}</span>
        <span className="tabular text-muted-foreground">{format ? format(shown) : shown.toFixed(2)}</span>
      </div>
      <Slider
        aria-label={label}
        min={min}
        max={max}
        step={step}
        value={[Math.min(max, Math.max(min, shown))]}
        onValueChange={([v]) => {
          if (v !== undefined) {
            setDraft(v);
            onLive?.(v);
          }
        }}
        onValueCommit={([v]) => {
          setDraft(null);
          if (v !== undefined) {
            onCommit(v);
          }
        }}
      />
    </div>
  );
}

function ColorRow({ label, value, onChange }: { label: string; value: string; onChange: (v: string) => void }): React.JSX.Element {
  return (
    <div className="flex items-center justify-between gap-3">
      <span className="text-sm">{label}</span>
      <div className="flex items-center gap-1.5">
        {SWATCHES.map((c) => (
          <button
            key={c}
            type="button"
            aria-label={`${label} ${c}`}
            aria-pressed={value.toLowerCase() === c}
            onClick={() => onChange(c)}
            className={cn('size-6 rounded-full ring-1 ring-border transition-transform hover:scale-110', value.toLowerCase() === c && 'ring-2 ring-accent')}
            style={{ background: c }}
          />
        ))}
        <input type="color" value={/^#[0-9a-f]{6}$/i.test(value) ? value : '#ffffff'} onChange={(e) => onChange(e.target.value)} aria-label={`${label}: otro color`} className="size-7 cursor-pointer rounded-md border border-border bg-transparent p-0" />
      </div>
    </div>
  );
}

/** Nine slots of the safe area; the one the text sits closest to is lit. */
function PositionGrid({ item, width, height, onPick }: { item: TextItem; width: number; height: number; onPick: (slot: number) => void }): React.JSX.Element {
  let nearest = 4;
  let best = Infinity;
  for (let s = 0; s < 9; s++) {
    const p = slotPosition(s, width, height);
    const d = Math.hypot(p.x - item.x, p.y - item.y) + (p.align === item.align ? 0 : 0.2);
    if (d < best) {
      best = d;
      nearest = s;
    }
  }
  return (
    <div role="group" aria-label="Posición" className="grid aspect-video w-full max-w-[200px] grid-cols-3 gap-1 rounded-xl bg-raised p-1.5">
      {Array.from({ length: 9 }, (_, s) => (
        <button
          key={s}
          type="button"
          aria-label={['Arriba a la izquierda', 'Arriba en el centro', 'Arriba a la derecha', 'En el centro a la izquierda', 'En el centro', 'En el centro a la derecha', 'Abajo a la izquierda', 'Abajo en el centro', 'Abajo a la derecha'][s]}
          aria-pressed={nearest === s}
          onClick={() => onPick(s)}
          className="grid place-items-center rounded-md transition-colors hover:bg-border"
        >
          <span className={cn('block size-2 rounded-full transition-all', nearest === s ? 'size-3 bg-accent' : 'bg-muted-foreground/50')} />
        </button>
      ))}
    </div>
  );
}

export interface TextPanelProps {
  session: Session;
  /** Item being edited; null shows the style picker for a new text. */
  id: string | null;
  /** Scene a new text is hung on (otherwise the one under the playhead). */
  newOnClip?: string | null;
  frame: { width: number; height: number };
  clipStarts: Map<string, number>;
  time: number;
  backdropSrc: string | null;
  onSelect: (id: string | null) => void;
  onClose: () => void;
  /** Changes an item in the preview right away, without saving (sliders while moving). */
  onLive: (id: string, change: Partial<TextItem>) => void;
  /** Moves the playhead to where the item can be seen. */
  onReveal: (id: string) => void;
}

export function TextPanel({ session, id, newOnClip, frame, clipStarts, time, backdropSrc, onSelect, onClose, onLive, onReveal }: TextPanelProps): React.JSX.Element {
  const film = session.project.films[0]!;
  const items = textItems(film);
  const item = id ? items.find((t) => t.id === id) : undefined;
  const [changingStyle, setChangingStyle] = useState(false);
  const [draft, setDraft] = useState(item?.text ?? '');
  const timer = useRef<number | undefined>(undefined);
  const latest = useRef(draft);
  latest.current = draft;

  useEffect(() => {
    setDraft(item?.text ?? '');
    setChangingStyle(false);
  }, [item?.id]); // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => {
    if (item && item.text !== latest.current) {
      setDraft(item.text);
    }
  }, [item?.text]); // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => () => window.clearTimeout(timer.current), []);

  const edit = (change: Partial<TextItem>): void => {
    if (item) {
      session.edit((p) => patchText(p, item.id, change), { kind: 'none' });
    }
  };

  const create = (templateId: string): void => {
    const where = newOnClip
      ? { anchor: 'clip' as const, clipId: newOnClip, start: 0.5 }
      : anchorAt(film, clipStarts, time);
    const made = itemFromTemplate(templateId, nextTextId(items), where);
    session.edit((p) => addText(p, made), { kind: 'none' });
    onSelect(made.id);
    window.setTimeout(() => onReveal(made.id), 400);
  };

  if (!item) {
    return (
      <Shell title="Añadir texto" subtitle="Elige uno y escríbelo en la imagen" onClose={onClose}>
        <TemplatePicker onPick={create} backdropSrc={backdropSrc} />
        {items.length > 0 ? (
          <Section title="Textos de la película">
            <ul className="space-y-1">
              {items.map((t) => (
                <li key={t.id}>
                  <button type="button" onClick={() => onSelect(t.id)} className="flex w-full items-center justify-between gap-3 rounded-lg px-3 py-2 text-left text-sm hover:bg-raised">
                    <span className="truncate">{t.text.replace(/\n/g, ' · ').replace(/^# /, '')}</span>
                    <span className="shrink-0 text-xs text-muted-foreground">{t.auto === 'chapter-caption' ? 'Capítulo' : t.auto === 'credits' ? 'Créditos' : ''}</span>
                  </button>
                </li>
              ))}
            </ul>
          </Section>
        ) : null}
      </Shell>
    );
  }

  const live = (change: Partial<TextItem>): void => onLive(item.id, change);
  const slider = (label: string, key: keyof TextItem, min: number, max: number, step: number, format?: (v: number) => string): React.JSX.Element => (
    <SliderRow label={label} value={item[key] as number} min={min} max={max} step={step} format={format} onLive={(v) => live({ [key]: v })} onCommit={(v) => edit({ [key]: v })} />
  );
  const sizeFormat = (v: number): string => `${Math.round(v * 100)}`;
  const font = FONT_CATALOG.find((f) => f.family === item.font);
  const onClip = item.anchor === 'clip';
  const template = templateById(item.template);
  const commitText = (): void => {
    window.clearTimeout(timer.current);
    if (latest.current !== item.text) {
      edit({ text: latest.current });
    }
  };

  return (
    <Shell title={item.auto === 'credits' ? 'Créditos finales' : item.auto === 'chapter-caption' ? 'Rótulo del capítulo' : 'Texto'} subtitle={template ? template.name : undefined} scrollKey={item.id} onClose={onClose}>
      <Section title="Qué dice" hint="También puedes hacer clic en el texto de la imagen y escribir ahí.">
        <textarea
          value={draft}
          rows={3}
          aria-label="Texto"
          onChange={(e) => {
            setDraft(e.target.value);
            live({ text: e.target.value });
            window.clearTimeout(timer.current);
            timer.current = window.setTimeout(commitText, 700);
          }}
          onBlur={commitText}
          className="w-full resize-y select-text rounded-lg border border-border bg-raised px-3 py-2 text-sm text-foreground placeholder:text-muted-foreground"
          placeholder="Escribe aquí"
        />
        {item.auto ? <p className="text-xs text-muted-foreground">Lo ha puesto Muninn. Si lo cambias, ya no lo toca al actualizar.</p> : null}
      </Section>

      {item.clipId && item.auto !== 'credits' ? (
        <Section title="Ideas" hint={item.auto === 'chapter-caption' ? 'Nombres para este capítulo.' : 'Pies de foto para esta escena.'}>
          <SuggestBox
            label="Sugerir"
            load={async (seed, exclude) => {
              const clipId = item.clipId as string;
              if (item.auto === 'chapter-caption') {
                const reply = await suggest(session.project, { kind: 'chapter', seed, exclude });
                return { options: chapterOfClip(reply, clipId)?.options ?? [], modelMissing: reply.modelMissing };
              }
              const reply = await suggest(session.project, { kind: 'photo', clipIds: [clipId], seed, exclude });
              return { options: reply.photos?.[0]?.options ?? [], modelMissing: reply.modelMissing };
            }}
            onPick={(text) => {
              window.clearTimeout(timer.current);
              setDraft(text);
              latest.current = text;
              edit({ text });
            }}
          />
        </Section>
      ) : null}

      <Section title="Estilo">
        <Button variant="secondary" className="w-full justify-between" onClick={() => setChangingStyle((v) => !v)} aria-expanded={changingStyle}>
          {changingStyle ? 'Ocultar los estilos' : 'Cambiar el estilo'}
          <ChevronDown className={cn('transition-transform', changingStyle && 'rotate-180')} />
        </Button>
        {changingStyle ? (
          <TemplatePicker
            backdropSrc={backdropSrc}
            selected={item.template}
            onPick={(tid) => {
              session.edit((p) => ({ ...p, films: [{ ...p.films[0]!, textItems: textItems(p.films[0]!).map((t) => (t.id === item.id ? { ...restyle(t, tid), locked: t.auto ? true : t.locked } : t)) }, ...p.films.slice(1)] }), { kind: 'none' });
              setChangingStyle(false);
            }}
          />
        ) : null}
      </Section>

      <Section title="Letra">
        <div className="grid grid-cols-2 gap-1.5">
          {FONT_CATALOG.map((f) => (
            <button
              key={f.family}
              type="button"
              aria-pressed={item.font === f.family}
              onClick={() => edit({ font: f.family, weight: f.weights.includes(item.weight) ? item.weight : (f.weights.includes(700) ? 700 : (f.weights[f.weights.length - 1] as number)) })}
              className={cn('h-11 truncate rounded-lg px-2.5 text-left text-[17px] leading-none', choiceClass(item.font === f.family))}
              style={{ fontFamily: `"${f.family}"` }}
              title={f.label}
            >
              {f.label}
            </button>
          ))}
        </div>
        {slider('Tamaño', 'size', 0.02, 0.26, 0.005, sizeFormat)}
        <ColorRow label="Color" value={item.color} onChange={(c) => edit({ color: c })} />
      </Section>

      {item.track?.keyframes.length ? null : (
        <Section title="Dónde" hint="Arrastra el texto en la imagen, o elige un sitio.">
          <PositionGrid item={item} width={frame.width} height={frame.height} onPick={(slot) => edit(slotPosition(slot, frame.width, frame.height))} />
        </Section>
      )}

      <TrackSection session={session} item={item} isText clipStarts={clipStarts} time={time} onPatch={(change) => edit(change as Partial<TextItem>)} />

      <Section title="Cómo entra y sale">
        <SelectRow label="Entrada" value={item.animation.in} options={ENTRANCES} onChange={(v) => edit({ animation: { ...item.animation, in: v } })} />
        <SelectRow label="Salida" value={item.animation.out} options={EXITS} onChange={(v) => edit({ animation: { ...item.animation, out: v } })} />
        <SliderRow label="Cuánto dura" value={item.duration} min={1} max={20} step={0.5} format={(v) => `${seconds1(v)} s`} onCommit={(v) => edit({ duration: v })} />
      </Section>

      <Collapsible.Root>
        <Collapsible.Trigger className="group flex h-10 w-full items-center justify-between gap-2 rounded-lg px-1 text-sm font-medium hover:text-accent-text">
          Más opciones
          <ChevronDown className="size-4 text-muted-foreground transition-transform group-data-[state=open]:rotate-180" />
        </Collapsible.Trigger>
        <Collapsible.Content className="space-y-4 pb-2 pt-2">
          <SelectRow label="Movimiento continuo" value={item.animation.emphasis} options={EMPHASIS} onChange={(v) => edit({ animation: { ...item.animation, emphasis: v } })} />
          <SelectRow label="Curva" value={item.animation.easing} options={EASINGS} onChange={(v) => edit({ animation: { ...item.animation, easing: v as TextItem['animation']['easing'] } })} />
          <SliderRow label="Duración de la entrada" value={item.animation.inSeconds} min={0.1} max={3} step={0.1} format={(v) => `${seconds1(v)} s`} onCommit={(v) => edit({ animation: { ...item.animation, inSeconds: v } })} />
          <SliderRow label="Duración de la salida" value={item.animation.outSeconds} min={0.1} max={3} step={0.1} format={(v) => `${seconds1(v)} s`} onCommit={(v) => edit({ animation: { ...item.animation, outSeconds: v } })} />
          {onClip ? <SliderRow label="Empieza tras" value={item.start} min={0} max={12} step={0.1} format={(v) => `${seconds1(v)} s`} onCommit={(v) => edit({ start: v })} /> : null}
          <Segmented
            label="Alineación"
            className="w-full [&>button]:flex-1"
            value={item.align}
            onChange={(v) => edit({ align: v })}
            options={[
              { value: 'left', label: 'Izquierda' },
              { value: 'center', label: 'Centro' },
              { value: 'right', label: 'Derecha' },
            ]}
          />
          <label className="flex items-center justify-between gap-4">
            <span className="text-sm">Todo en mayúsculas</span>
            <Switch checked={item.uppercase} onCheckedChange={(on) => edit({ uppercase: on })} aria-label="Todo en mayúsculas" />
          </label>
          <label className="flex items-center justify-between gap-4">
            <span className="text-sm">Cursiva</span>
            <Switch checked={item.italic && !!font?.italic} disabled={!font?.italic} onCheckedChange={(on) => edit({ italic: on })} aria-label="Cursiva" />
          </label>
          {font && font.weights.length > 1 ? slider('Grosor', 'weight', font.weights[0] as number, font.weights[font.weights.length - 1] as number, 100, (v) => String(Math.round(v))) : null}
          {slider('Contorno', 'outline', 0, 0.12, 0.005, (v) => `${Math.round(v * 100)}`)}
          {slider('Sombra', 'shadow', 0, 1, 0.05, (v) => `${Math.round(v * 100)} %`)}
          <label className="flex items-center justify-between gap-4">
            <span className="text-sm">Fondo detrás del texto</span>
            <Switch checked={!!item.boxColor} onCheckedChange={(on) => edit({ boxColor: on ? '#000000' : null })} aria-label="Fondo detrás del texto" />
          </label>
          {item.boxColor ? slider('Opacidad del fondo', 'boxOpacity', 0.1, 1, 0.05, (v) => `${Math.round(v * 100)} %`) : null}
          <label className="flex items-center justify-between gap-4">
            <span className="text-sm">Barra de color a un lado</span>
            <Switch checked={!!item.barColor} onCheckedChange={(on) => edit({ barColor: on ? '#f4b24b' : null })} aria-label="Barra de color a un lado" />
          </label>
          {slider('Oscurecer la imagen', 'scrim', 0, 0.9, 0.05, (v) => `${Math.round(v * 100)} %`)}
          {slider('Ancho máximo', 'maxWidth', 0.3, 1, 0.05, (v) => `${Math.round(v * 100)} %`)}
          {slider('Espacio entre líneas', 'lineHeight', 0.9, 2, 0.05)}
          {slider('Espacio entre letras', 'tracking', -0.05, 0.5, 0.01)}
          {slider('Opacidad', 'opacity', 0.1, 1, 0.05, (v) => `${Math.round(v * 100)} %`)}
        </Collapsible.Content>
      </Collapsible.Root>

      <div className="space-y-2 border-t border-border pt-5">
        <Button variant="secondary" className="w-full" onClick={() => onSelect(null)}>
          Añadir otro texto
        </Button>
        <Button
          variant="danger"
          className="w-full"
          onClick={() => {
            session.edit((p) => removeText(p, item.id), { kind: 'none' });
            onSelect(null);
          }}
        >
          <Trash2 /> Quitar este texto
        </Button>
      </div>
    </Shell>
  );
}
