import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { Input } from '@/components/ui/input';
import { Select } from '@/components/ui/select';
import { Segmented } from '@/components/ui/segmented';
import { Switch } from '@/components/ui/switch';
import { dataLabel } from '@/lib/dataLabels';
import { f as fmt, t as tr, useT } from '@/lib/i18n';
import type { Session } from '@/lib/session';
import { SuggestBox } from '@/components/text/SuggestBox';
import { setChapterTitle, suggest } from '@/lib/suggest';
import { setAutoText, setMapSettings, TEMPLATES } from '@/lib/text';

const CAPTION_TEMPLATES = TEMPLATES.filter((t) => t.kind === 'lower-third' || t.kind === 'caption');
const CREDIT_TEMPLATES = TEMPLATES.filter((t) => t.kind === 'credits');

/** Lines of the credits, written by hand; saved a moment after typing stops. */
function CreditLines({ value, onCommit }: { value: string[]; onCommit: (lines: string[]) => void }): React.JSX.Element {
  useT();
  const [draft, setDraft] = useState(value.join('\n'));
  const timer = useRef<number | undefined>(undefined);
  const latest = useRef(draft);
  latest.current = draft;
  useEffect(() => () => window.clearTimeout(timer.current), []);
  const commit = (): void => {
    window.clearTimeout(timer.current);
    const lines = latest.current.split('\n');
    if (lines.join('\n') !== value.join('\n')) {
      onCommit(lines);
    }
  };
  return (
    <textarea
      rows={3}
      value={draft}
      aria-label={tr('text.auto.creditLines')}
      placeholder={tr('text.auto.creditLinesExample')}
      onChange={(e) => {
        setDraft(e.target.value);
        window.clearTimeout(timer.current);
        timer.current = window.setTimeout(commit, 900);
      }}
      onBlur={commit}
      className="w-full resize-y select-text rounded-lg border border-border bg-raised px-3 py-2 text-sm text-foreground placeholder:text-muted-foreground"
    />
  );
}

type FilmOf = Session['project']['films'][number];

function Pick({ label, value, options, onChange }: { label: string; value: string; options: { id: string; name: string }[]; onChange: (v: string) => void }): React.JSX.Element {
  useT();
  return (
    <div className="flex items-center justify-between gap-3">
      <span className="text-sm">{label}</span>
      <Select label={label} value={value} onChange={onChange} options={options.map((o) => ({ value: o.id, label: o.name }))} className="min-w-0 max-w-[190px] flex-1" />
    </div>
  );
}

function autoOf(film: FilmOf): NonNullable<FilmOf['autoText']> {
  return film.autoText ?? { chapterCaptions: false, captionTemplate: 'lower-third-classic', credits: { enabled: false, template: 'credits-end', closing: tr('text.auto.closingDefault'), showMusic: true, lines: [], duration: 0 } };
}

/** One line for the folded block: what is on. */
export function autoTextSummary(film: FilmOf): string {
  const auto = autoOf(film);
  const on = [auto.chapterCaptions ? tr('text.auto.summaryPlaceDate') : null, auto.credits.enabled ? tr('text.auto.summaryCredits') : null].filter((x): x is string => x !== null);
  return on.length > 0 ? fmt.list(on) : tr('common.none');
}

/** Names for the chapters, one chapter at a time. Nothing changes until a name is picked; the picked name is also the text of the chapter's caption when there is one. */
function ChapterNames({ session }: { session: Session }): React.JSX.Element {
  useT();
  const film = session.project.films[0]!;
  const [chapter, setChapter] = useState(0);
  const index = Math.min(chapter, film.chapters.length - 1);
  const firstClip = useRef<string | null>(null);
  return (
    <div className="space-y-2 rounded-xl border border-border p-3">
      <div className="flex items-center justify-between gap-3">
        <span className="text-sm font-medium">{tr('text.auto.chapterNames')}</span>
        <Select label={tr('text.panel.chapter')} value={String(index)} onChange={(v) => setChapter(Number(v))} options={film.chapters.map((c, i) => ({ value: String(i), label: `${i + 1}. ${c.title}` }))} className="min-w-0 max-w-[190px] flex-1" />
      </div>
      <SuggestBox
        key={index}
        label={tr('text.auto.suggestNames')}
        load={async (seed, exclude) => {
          const reply = await suggest(session.project, { kind: 'chapter', seed, exclude });
          const found = reply.chapters?.find((c) => c.index === index);
          firstClip.current = found?.clipIds[0] ?? null;
          return { options: found?.options ?? [], modelMissing: reply.modelMissing };
        }}
        onPick={(text) =>
          session.edit(
            (p) => {
              const named = setChapterTitle(p, index, text);
              const f = named.films[0]!;
              const clipId = firstClip.current;
              return clipId ? { ...named, films: [{ ...f, textItems: (f.textItems ?? []).map((t) => (t.auto === 'chapter-caption' && t.clipId === clipId ? { ...t, text, locked: true } : t)) }, ...named.films.slice(1)] } : named;
            },
            { kind: 'none' },
          )
        }
      />
    </div>
  );
}

/** Settings for the text Muninn writes by itself: place and date of each chapter, credits at the end. */
export function AutoTextSettings({ session }: { session: Session }): React.JSX.Element {
  useT();
  const { project, edit } = session;
  const film = project.films[0]!;
  const auto = autoOf(film);
  const placed = film.tracks.visual.filter((c) => c.place?.name).length;
  const apply = (change: Parameters<typeof setAutoText>[1]): void => edit((p) => setAutoText(p, change), { kind: 'update' });

  return (
    <div className="space-y-4">
      <p className="text-xs text-muted-foreground">{tr('text.auto.intro')}</p>
      <label className="flex min-h-10 items-center justify-between gap-4">
        <span className="text-sm font-medium">{tr('text.auto.placeDate')}</span>
        <Switch checked={auto.chapterCaptions} onCheckedChange={(on) => apply({ chapterCaptions: on })} aria-label={tr('text.auto.placeDate')} />
      </label>
      {auto.chapterCaptions ? (
        <>
          <Pick label={tr('text.auto.captionStyle')} value={auto.captionTemplate} options={CAPTION_TEMPLATES.map((t) => ({ id: t.id, name: dataLabel('textTemplate', t.id, t.name) }))} onChange={(v) => apply({ captionTemplate: v })} />
          {!film.textItems?.some((t) => t.auto === 'chapter-caption') ? <p className="text-xs text-muted-foreground">{tr('text.auto.noPlaceNoDate')}</p> : placed === 0 ? <p className="text-xs text-muted-foreground">{tr('text.auto.noPlace')}</p> : null}
        </>
      ) : null}
      {film.chapters.length > 1 ? <ChapterNames session={session} /> : null}
      <label className="flex min-h-10 items-center justify-between gap-4">
        <span className="text-sm font-medium">{tr('text.auto.creditsAtEnd')}</span>
        <Switch checked={auto.credits.enabled} onCheckedChange={(on) => apply({ credits: { ...auto.credits, enabled: on } })} aria-label={tr('text.auto.creditsAtEnd')} />
      </label>
      {auto.credits.enabled ? (
        <div className="space-y-3">
          <Pick label={tr('text.panel.style')} value={auto.credits.template} options={CREDIT_TEMPLATES.map((t) => ({ id: t.id, name: dataLabel('textTemplate', t.id, t.name) }))} onChange={(v) => apply({ credits: { ...auto.credits, template: v } })} />
          <Input className="w-full" defaultValue={auto.credits.closing} placeholder={tr('text.auto.closingDefault')} aria-label={tr('text.auto.closingWord')} onBlur={(e) => e.target.value !== auto.credits.closing && apply({ credits: { ...auto.credits, closing: e.target.value } })} />
          <label className="flex min-h-10 items-center justify-between gap-4">
            <span className="text-sm">{tr('text.auto.showMusic')}</span>
            <Switch checked={auto.credits.showMusic} onCheckedChange={(on) => apply({ credits: { ...auto.credits, showMusic: on } })} aria-label={tr('text.auto.showMusicShort')} />
          </label>
          <CreditLines value={auto.credits.lines} onCommit={(lines) => apply({ credits: { ...auto.credits, lines } })} />
        </div>
      ) : null}
    </div>
  );
}

/** The travel map in the film settings: only whether it is made and where. Places, vehicle, look and route are in the map scene's own panel. */
export function MapStartSettings({ session }: { session: Session }): React.JSX.Element {
  useT();
  const { project, edit } = session;
  const film = project.films[0]!;
  const map = film.map ?? { mode: 'off', style: 'classic', transport: 'car', onlineTiles: false };
  const hasMap = film.tracks.visual.some((c) => c.kind === 'map');
  const applyMap = (change: Parameters<typeof setMapSettings>[1]): void => edit((p) => setMapSettings(p, change), { kind: 'update' });
  return (
    <div className="space-y-3">
      <p className="text-xs text-muted-foreground">{tr('text.auto.mapIntro')}</p>
      <Segmented
        label={tr('overlay.add.map.title')}
        className="w-full [&>button]:flex-1"
        value={map.mode}
        onChange={(v) => applyMap({ mode: v })}
        options={[
          { value: 'off', label: tr('text.auto.mapOff') },
          { value: 'auto', label: tr('text.auto.mapAtStart') },
        ]}
      />
      {map.mode === 'auto' && !hasMap ? <p className="text-xs text-muted-foreground">{tr('text.auto.mapNotNeeded')}</p> : null}
    </div>
  );
}

export function mapSummary(film: FilmOf): string {
  return film.map?.mode === 'auto' ? tr('text.auto.mapAtStart') : tr('text.auto.mapOff');
}
