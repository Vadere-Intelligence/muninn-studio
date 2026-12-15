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
import { dataLabel } from '@/lib/dataLabels';
import { f as fmt, t, useT } from '@/lib/i18n';
import { SuggestBox } from '@/components/text/SuggestBox';
import { chapterOfClip, suggest } from '@/lib/suggest';
import type { Session } from '@/lib/session';
import { addText, anchorAt, itemFromTemplate, nextTextId, patchText, removeText, restyle, startingText, templateById, textItems } from '@/lib/text';
import { Select } from '@/components/ui/select';
import { cn } from '@/lib/utils';

const pct = (v: number): string => fmt.percent(v);
const secs = (v: number): string => t('common.seconds_short', { value: fmt.number(v, 1) });

export const entrances = (): [string, string][] => [
  ['none', t('text.panel.noEffect')],
  ['fade', t('text.panel.fadeIn')],
  ['slide-up', t('text.panel.slideUp')],
  ['slide-down', t('text.panel.slideDown')],
  ['slide-left', t('text.panel.fromRight')],
  ['slide-right', t('text.panel.fromLeft')],
  ['typewriter', t('text.panel.typewriter')],
  ['pop', t('text.panel.pop')],
  ['blur-in', t('text.panel.blurIn')],
  ['letters', t('text.panel.letters')],
  ['words', t('text.panel.words')],
  ['zoom', t('text.panel.zoom')],
];
export const exits = (): [string, string][] => [
  ['none', t('text.panel.noEffect')],
  ['fade', t('text.panel.fadeOut')],
  ['slide-up', t('text.panel.slideUp')],
  ['slide-down', t('text.panel.slideDown')],
  ['slide-left', t('text.panel.toLeft')],
  ['slide-right', t('text.panel.toRight')],
  ['pop', t('text.panel.shrink')],
  ['blur-out', t('text.panel.blurOut')],
];
const emphasis = (): [string, string][] => [
  ['none', t('common.none')],
  ['slow-zoom', t('text.panel.slowZoom')],
  ['float', t('text.panel.float')],
];
const easings = (): [string, string][] => [
  ['ease-out', t('text.panel.easeOut')],
  ['ease-out-cubic', t('text.panel.easeOutCubic')],
  ['ease-out-back', t('text.panel.easeOutBack')],
  ['ease-in-out', t('text.panel.easeInOut')],
  ['linear', t('text.panel.linear')],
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
  // with the keys the slider says «committed» before it says «changed»: that late change must not hold the thumb when the value changes (an undo)
  const sent = useRef<number | null>(null);
  const shown = draft ?? value;
  return (
    <div className="space-y-0.5">
      <div className="flex items-center justify-between text-sm">
        <span>{label}</span>
        <span className="tabular text-muted-foreground">{format ? format(shown) : fmt.number(shown, 2)}</span>
      </div>
      <Slider
        aria-label={label}
        min={min}
        max={max}
        step={step}
        value={[Math.min(max, Math.max(min, shown))]}
        onValueChange={([v]) => {
          if (v !== undefined && v !== sent.current) {
            sent.current = null;
            setDraft(v);
            onLive?.(v);
          }
        }}
        onValueCommit={([v]) => {
          setDraft(null);
          if (v !== undefined) {
            sent.current = v;
            onCommit(v);
          }
        }}
      />
    </div>
  );
}

function ColorRow({ label, value, onChange }: { label: string; value: string; onChange: (v: string) => void }): React.JSX.Element {
  useT();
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
        <input type="color" value={/^#[0-9a-f]{6}$/i.test(value) ? value : '#ffffff'} onChange={(e) => onChange(e.target.value)} aria-label={t('text.panel.otherColour', { label })} className="size-7 cursor-pointer rounded-md border border-border bg-transparent p-0" />
      </div>
    </div>
  );
}

/** Nine slots of the safe area; the one the text sits closest to is lit. */
function PositionGrid({ item, width, height, onPick }: { item: TextItem; width: number; height: number; onPick: (slot: number) => void }): React.JSX.Element {
  useT();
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
    <div role="group" aria-label={t('text.panel.position')} className="grid aspect-video w-full max-w-[200px] grid-cols-3 gap-1 rounded-xl bg-raised p-1.5">
      {Array.from({ length: 9 }, (_, s) => (
        <button
          key={s}
          type="button"
          aria-label={[t('text.panel.posTopLeft'), t('text.panel.posTopCentre'), t('text.panel.posTopRight'), t('text.panel.posMiddleLeft'), t('text.panel.posCentre'), t('text.panel.posMiddleRight'), t('text.panel.posBottomLeft'), t('text.panel.posBottomCentre'), t('text.panel.posBottomRight')][s]}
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
  useT();
  const film = session.project.films[0]!;
  const items = textItems(film);
  const item = id ? items.find((t) => t.id === id) : undefined;
  const [changingStyle, setChangingStyle] = useState(false);
  const [draft, setDraft] = useState(item?.text ?? '');
  const timer = useRef<number | undefined>(undefined);
  const latest = useRef(draft);
  latest.current = draft;
  const field = useRef<HTMLTextAreaElement>(null);
  /** The text this panel has just added: the keyboard goes straight into it, everything selected, so typing replaces it. */
  const created = useRef<string | null>(null);
  useEffect(() => {
    if (item && item.id === created.current) {
      created.current = null;
      field.current?.focus();
      field.current?.select();
    }
  }, [item]);
  // A new text left empty is taken out when the panel moves on: nothing invisible stays in the film.
  useEffect(() => {
    const id = item?.id;
    return () => {
      const left = id ? textItems(session.current().films[0]!).find((x) => x.id === id) : undefined;
      if (left && !left.auto && !left.text.trim() && !latest.current.trim()) {
        session.edit((p) => removeText(p, left.id), { kind: 'none' });
      }
    };
  }, [item?.id]); // eslint-disable-line react-hooks/exhaustive-deps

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
    const clip = where.clipId ? film.tracks.visual.find((c) => c.id === where.clipId) : null;
    const made = itemFromTemplate(templateId, nextTextId(items), where, startingText(templateId, clip));
    session.edit((p) => addText(p, made), { kind: 'none' });
    created.current = made.id;
    onSelect(made.id);
    window.setTimeout(() => onReveal(made.id), 400);
  };

  if (!item) {
    return (
      <Shell title={t('text.panel.addTitle')} subtitle={t('text.panel.addSubtitle')} onClose={onClose}>
        <TemplatePicker onPick={create} backdropSrc={backdropSrc} />
        {items.length > 0 ? (
          <Section title={t('text.panel.filmTexts')}>
            <ul className="space-y-1">
              {items.map((ti) => (
                <li key={ti.id}>
                  <button type="button" onClick={() => onSelect(ti.id)} className="flex w-full items-center justify-between gap-3 rounded-lg px-3 py-2 text-left text-sm hover:bg-raised">
                    <span className="truncate">{ti.text.replace(/\n/g, ' · ').replace(/^# /, '')}</span>
                    <span className="shrink-0 text-xs text-muted-foreground">{ti.auto === 'chapter-caption' ? t('text.panel.chapter') : ti.auto === 'credits' ? t('text.panel.credits') : ''}</span>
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
  const sizeFormat = (v: number): string => fmt.number(v * 100, 0);
  const font = FONT_CATALOG.find((fc) => fc.family === item.font);
  const onClip = item.anchor === 'clip';
  const template = templateById(item.template);
  const commitText = (): void => {
    window.clearTimeout(timer.current);
    if (latest.current !== item.text) {
      edit({ text: latest.current });
    }
  };

  return (
    <Shell title={item.auto === 'credits' ? t('text.panel.endCredits') : item.auto === 'chapter-caption' ? t('text.panel.chapterCaption') : t('text.panel.text')} subtitle={template ? dataLabel('textTemplate', template.id, template.name) : undefined} scrollKey={item.id} onClose={onClose}>
      <Section title={t('text.panel.whatItSays')} hint={t('text.panel.whatItSaysHint')}>
        <textarea
          ref={field}
          value={draft}
          rows={3}
          aria-label={t('text.panel.text')}
          onChange={(e) => {
            setDraft(e.target.value);
            live({ text: e.target.value });
            window.clearTimeout(timer.current);
            timer.current = window.setTimeout(commitText, 700);
          }}
          onBlur={commitText}
          className="w-full resize-y select-text rounded-lg border border-border bg-raised px-3 py-2 text-sm text-foreground placeholder:text-muted-foreground"
          placeholder={t('text.panel.placeholder')}
        />
        {item.auto ? <p className="text-xs text-muted-foreground">{t('text.panel.autoNote')}</p> : null}
      </Section>

      {item.clipId && item.auto !== 'credits' ? (
        <Section title={t('text.panel.ideas')} hint={item.auto === 'chapter-caption' ? t('text.panel.ideasChapter') : t('text.panel.ideasScene')}>
          <SuggestBox
            label={t('text.suggest.label')}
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

      <Section title={t('text.panel.style')}>
        <Button variant="secondary" className="w-full justify-between" onClick={() => setChangingStyle((v) => !v)} aria-expanded={changingStyle}>
          {changingStyle ? t('text.panel.hideStyles') : t('text.panel.changeStyle')}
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

      <Section title={t('text.panel.font')}>
        <div className="grid grid-cols-2 gap-1.5">
          {FONT_CATALOG.map((f) => (
            <button
              key={f.family}
              type="button"
              aria-pressed={item.font === f.family}
              onClick={() => edit({ font: f.family, weight: f.weights.includes(item.weight) ? item.weight : (f.weights.includes(700) ? 700 : (f.weights[f.weights.length - 1] as number)) })}
              className={cn('h-11 truncate rounded-lg px-2.5 text-left text-[17px] leading-none', choiceClass(item.font === f.family))}
              style={{ fontFamily: `"${f.family}"` }}
              title={dataLabel('font', f.family, f.label)}
            >
              {dataLabel('font', f.family, f.label)}
            </button>
          ))}
        </div>
        {slider(t('common.size'), 'size', 0.02, 0.26, 0.005, sizeFormat)}
        <ColorRow label={t('overlay.particles.colour')} value={item.color} onChange={(c) => edit({ color: c })} />
      </Section>

      {item.track?.keyframes.length ? null : (
        <Section title={t('text.panel.where')} hint={t('text.panel.whereHint')}>
          <PositionGrid item={item} width={frame.width} height={frame.height} onPick={(slot) => edit(slotPosition(slot, frame.width, frame.height))} />
        </Section>
      )}

      <TrackSection session={session} item={item} isText clipStarts={clipStarts} time={time} onPatch={(change) => edit(change as Partial<TextItem>)} />

      <Section title={t('overlay.panel.inOut')}>
        <SelectRow label={t('overlay.panel.entrance')} value={item.animation.in} options={entrances()} onChange={(v) => edit({ animation: { ...item.animation, in: v } })} />
        <SelectRow label={t('overlay.panel.exit')} value={item.animation.out} options={exits()} onChange={(v) => edit({ animation: { ...item.animation, out: v } })} />
        <SliderRow label={t('overlay.when.length')} value={item.duration} min={1} max={20} step={0.5} format={secs} onCommit={(v) => edit({ duration: v })} />
      </Section>

      <Collapsible.Root>
        <Collapsible.Trigger className="group flex h-10 w-full items-center justify-between gap-2 rounded-lg px-1 text-sm font-medium hover:text-accent-text">
          {t('overlay.collage.moreOptions')}
          <ChevronDown className="size-4 text-muted-foreground transition-transform group-data-[state=open]:rotate-180" />
        </Collapsible.Trigger>
        <Collapsible.Content className="space-y-4 pb-2 pt-2">
          <SelectRow label={t('text.panel.emphasis')} value={item.animation.emphasis} options={emphasis()} onChange={(v) => edit({ animation: { ...item.animation, emphasis: v } })} />
          <SelectRow label={t('text.panel.easing')} value={item.animation.easing} options={easings()} onChange={(v) => edit({ animation: { ...item.animation, easing: v as TextItem['animation']['easing'] } })} />
          <SliderRow label={t('overlay.panel.inLength')} value={item.animation.inSeconds} min={0.1} max={3} step={0.1} format={secs} onCommit={(v) => edit({ animation: { ...item.animation, inSeconds: v } })} />
          <SliderRow label={t('overlay.panel.outLength')} value={item.animation.outSeconds} min={0.1} max={3} step={0.1} format={secs} onCommit={(v) => edit({ animation: { ...item.animation, outSeconds: v } })} />
          {onClip ? <SliderRow label={t('overlay.when.startsAfter')} value={item.start} min={0} max={12} step={0.1} format={secs} onCommit={(v) => edit({ start: v })} /> : null}
          <Segmented
            label={t('text.panel.align')}
            className="w-full [&>button]:flex-1"
            value={item.align}
            onChange={(v) => edit({ align: v })}
            options={[
              { value: 'left', label: t('text.panel.alignLeft') },
              { value: 'center', label: t('text.panel.alignCentre') },
              { value: 'right', label: t('text.panel.alignRight') },
            ]}
          />
          <label className="flex items-center justify-between gap-4">
            <span className="text-sm">{t('text.panel.uppercase')}</span>
            <Switch checked={item.uppercase} onCheckedChange={(on) => edit({ uppercase: on })} aria-label={t('text.panel.uppercase')} />
          </label>
          <label className="flex items-center justify-between gap-4">
            <span className="text-sm">{t('text.panel.italic')}</span>
            <Switch checked={item.italic && !!font?.italic} disabled={!font?.italic} onCheckedChange={(on) => edit({ italic: on })} aria-label={t('text.panel.italic')} />
          </label>
          {font && font.weights.length > 1 ? slider(t('text.panel.weight'), 'weight', font.weights[0] as number, font.weights[font.weights.length - 1] as number, 100, (v) => fmt.number(v, 0)) : null}
          {slider(t('text.panel.outline'), 'outline', 0, 0.12, 0.005, sizeFormat)}
          {slider(t('overlay.panel.shadow'), 'shadow', 0, 1, 0.05, pct)}
          <label className="flex items-center justify-between gap-4">
            <span className="text-sm">{t('text.panel.box')}</span>
            <Switch checked={!!item.boxColor} onCheckedChange={(on) => edit({ boxColor: on ? '#000000' : null })} aria-label={t('text.panel.box')} />
          </label>
          {item.boxColor ? slider(t('text.panel.boxOpacity'), 'boxOpacity', 0.1, 1, 0.05, pct) : null}
          <label className="flex items-center justify-between gap-4">
            <span className="text-sm">{t('text.panel.bar')}</span>
            <Switch checked={!!item.barColor} onCheckedChange={(on) => edit({ barColor: on ? '#f4b24b' : null })} aria-label={t('text.panel.bar')} />
          </label>
          {slider(t('text.panel.scrim'), 'scrim', 0, 0.9, 0.05, pct)}
          {slider(t('text.panel.maxWidth'), 'maxWidth', 0.3, 1, 0.05, pct)}
          {slider(t('text.panel.lineSpacing'), 'lineHeight', 0.9, 2, 0.05, (v) => fmt.number(v, 2))}
          {slider(t('text.panel.letterSpacing'), 'tracking', -0.05, 0.5, 0.01, (v) => fmt.number(v, 2))}
          {slider(t('common.opacity'), 'opacity', 0.1, 1, 0.05, pct)}
        </Collapsible.Content>
      </Collapsible.Root>

      <div className="space-y-2 border-t border-border pt-5">
        <Button variant="secondary" className="w-full" onClick={() => onSelect(null)}>
          {t('text.panel.addAnother')}
        </Button>
        <Button
          variant="danger"
          className="w-full"
          onClick={() => {
            session.edit((p) => removeText(p, item.id), { kind: 'none' });
            onSelect(null);
          }}
        >
          <Trash2 /> {t('text.panel.removeThis')}
        </Button>
      </div>
    </Shell>
  );
}
