import { ImagePlus, Plus, Search, X } from 'lucide-react';
import { Dialog as D } from 'radix-ui';
import * as React from 'react';
import { useEffect, useMemo, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { Segmented } from '@/components/ui/segmented';
import { Skeleton } from '@/components/ui/skeleton';
import { Spinner } from '@/components/ui/spinner';
import { baseName } from '@/lib/format';
import { thumbnail, thumbnailNow } from '@/lib/media';
import { cityOf, formatPlace } from '@/lib/places';
import { friendlyError } from '@/lib/errors';
import { getLocale, useT } from '@/lib/i18n';
import { fileUrl, rpc } from '@/lib/rpc';
import { useSlow } from '@/lib/slow';
import type { ExcludedItem, Project } from '@/lib/types';
import { runWorking } from '@/lib/working';
import type { TKey } from '@/locales';
import { ModelOffer } from '@/components/ModelOffer';

const GROUPS: { id: string; key: TKey; test: (codes: string[]) => boolean }[] = [
  { id: 'removed', key: 'editor.drawer.groupRemoved', test: (c) => c.includes('removed') },
  { id: 'stitched', key: 'editor.drawer.groupStitched', test: (c) => c.includes('stitched') },
  { id: 'dup', key: 'editor.drawer.groupDup', test: (c) => c.includes('duplicate') || c.includes('burst') },
  { id: 'damaged', key: 'editor.drawer.groupDamaged', test: (c) => c.includes('damaged') },
  { id: 'blur', key: 'editor.drawer.groupBlur', test: (c) => c.includes('blurry') },
  { id: 'shot', key: 'editor.drawer.groupShot', test: (c) => c.includes('screenshot') || c.includes('document') || c.includes('meme') },
  { id: 'light', key: 'editor.drawer.groupLight', test: (c) => c.includes('dark') || c.includes('bright') || c.includes('exposure') || c.includes('blank') },
  { id: 'other', key: 'editor.drawer.groupOther', test: () => true },
];

/** True once the element has come near the viewport (and stays true): thumbnails of a list of thousands load only for the rows that were seen. */
function useSeen(ref: React.RefObject<HTMLElement | null>): boolean {
  const [seen, setSeen] = useState(false);
  useEffect(() => {
    const el = ref.current;
    if (!el || seen) {
      return;
    }
    const observer = new IntersectionObserver(
      (entries) => {
        if (entries.some((e) => e.isIntersecting)) {
          setSeen(true);
          observer.disconnect();
        }
      },
      { rootMargin: '240px' },
    );
    observer.observe(el);
    return () => observer.disconnect();
  }, [ref, seen]);
  return seen;
}

interface SearchHit {
  source: string;
  clipId: string | null;
  excluded: boolean;
  score: number;
  takenAt: string | null;
  place: string | null;
  people: number[];
}

interface SearchReply {
  hits: SearchHit[];
  people: { number: number; photos: number; sample: string }[];
  english: string | null;
  contentSearch: boolean;
  textModel: boolean;
  filters: string[];
  searched: number;
}

type Scope = 'all' | 'film' | 'excluded';

/** Search ideas are queries for the engine's Spanish parser, so the month names stay in Spanish. */
const MONTHS = ['enero', 'febrero', 'marzo', 'abril', 'mayo', 'junio', 'julio', 'agosto', 'septiembre', 'octubre', 'noviembre', 'diciembre'];

function dateText(iso: string | null | undefined): string | null {
  if (!iso) {
    return null;
  }
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? null : d.toLocaleDateString(getLocale() === 'en' ? 'en-GB' : 'es-ES', { day: 'numeric', month: 'short', year: 'numeric' }).replace(/\./g, '');
}

/** «13 ago 2026 · Madrid», or the file name when the photo has neither date nor place. */
function titleOf(source: string, takenAt: string | null | undefined, place: string | null | undefined): string {
  return [dateText(takenAt), formatPlace(place)].filter(Boolean).join(' · ') || baseName(source);
}

/** Search ideas taken from the photos themselves: the places and the months that come up most. */
function suggestionsFrom(hits: SearchHit[]): string[] {
  const places = new Map<string, number>();
  const months = new Map<string, number>();
  for (const h of hits) {
    const city = cityOf(h.place);
    if (city) {
      places.set(city, (places.get(city) ?? 0) + 1);
    }
    const d = h.takenAt ? new Date(h.takenAt) : null;
    if (d && !Number.isNaN(d.getTime())) {
      const key = `${MONTHS[d.getMonth()]} ${d.getFullYear()}`;
      months.set(key, (months.get(key) ?? 0) + 1);
    }
  }
  const top = (m: Map<string, number>, n: number): string[] =>
    [...m.entries()]
      .sort((a, b) => b[1] - a[1])
      .slice(0, n)
      .map(([k]) => k);
  return [...top(places, 3), ...top(months, 2)];
}

/** The list while it is on its way: rows with the size of the real ones. Nothing at all until it takes long. */
function GreyRows({ label }: { label: string }): React.JSX.Element | null {
  const slow = useSlow(true);
  if (!slow) {
    return null;
  }
  return (
    <div role="status" aria-busy="true">
      <span className="sr-only">{label}</span>
      {Array.from({ length: 8 }, (_, i) => (
        <div key={i} className="flex items-center gap-3 p-1.5">
          <Skeleton className="h-[54px] w-24 shrink-0 rounded-md" />
          <div className="flex-1 space-y-2">
            <Skeleton className="h-3.5 w-2/3" />
            <Skeleton className="h-3 w-1/3" />
          </div>
        </div>
      ))}
    </div>
  );
}

function Row({ source, title, detail, children }: { source: string; title: string; detail: string; children: React.ReactNode }): React.JSX.Element {
  const [src, setSrc] = useState<string | null>(() => thumbnailNow(source, 160));
  const [failed, setFailed] = useState(false);
  const rowRef = React.useRef<HTMLLIElement>(null);
  const seen = useSeen(rowRef);
  useEffect(() => {
    if (!seen) {
      return;
    }
    let alive = true;
    void thumbnail(source, 160)
      .then((p) => alive && setSrc(p))
      .catch(() => alive && setFailed(true));
    return () => {
      alive = false;
    };
  }, [source, seen]);
  return (
    <li ref={rowRef} style={{ contentVisibility: 'auto', containIntrinsicSize: 'auto 66px' }} className="flex items-center gap-3 rounded-lg p-1.5 hover:bg-raised/60">
      <div className="h-[54px] w-24 shrink-0 overflow-hidden rounded-md bg-raised">{src ? <img src={fileUrl(src)} alt="" decoding="async" className="size-full object-cover" draggable={false} /> : failed ? null : <Skeleton className="size-full rounded-none" />}</div>
      <div className="min-w-0 flex-1">
        <p className="truncate text-sm font-medium" title={source}>
          {title}
        </p>
        <p className="truncate text-xs text-muted-foreground">{detail}</p>
        <p className="truncate text-[11px] text-muted-foreground/70">{baseName(source)}</p>
      </div>
      {children}
    </li>
  );
}

function PersonChip({ person, onPick }: { person: { number: number; photos: number; sample: string }; onPick: () => void }): React.JSX.Element {
  const { t } = useT();
  const [src, setSrc] = useState<string | null>(null);
  useEffect(() => {
    let alive = true;
    void thumbnail(person.sample, 96)
      .then((p) => alive && setSrc(p))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [person.sample]);
  return (
    <button type="button" onClick={onPick} className="flex h-8 shrink-0 items-center gap-1.5 rounded-full bg-raised pl-1 pr-3 text-xs hover:bg-border" aria-label={t('editor.drawer.personAria', { n: person.number, count: person.photos })} data-testid={`person-${person.number}`}>
      <span className="size-6 overflow-hidden rounded-full bg-border">{src ? <img src={fileUrl(src)} alt="" className="size-full object-cover" draggable={false} /> : null}</span>
      {t('editor.drawer.person', { n: person.number })}
      <span className="text-muted-foreground">{person.photos}</span>
    </button>
  );
}

function HitList({ hits, busy, onAdd, onShow }: { hits: SearchHit[]; busy: boolean; onAdd: (source: string) => void; onShow: (clipId: string) => void }): React.JSX.Element {
  const { t } = useT();
  return (
    <ul>
      {hits.map((h) => (
        <Row key={h.source} source={h.source} title={titleOf(h.source, h.takenAt, h.place)} detail={h.excluded ? t('editor.drawer.notInFilm') : t('editor.drawer.inFilm')}>
          {h.excluded ? (
            <Button variant="secondary" className="h-8 px-3" disabled={busy} onClick={() => onAdd(h.source)} aria-label={t('editor.drawer.addNamed', { name: baseName(h.source) })}>
              <Plus /> {t('common.add')}
            </Button>
          ) : (
            <Button variant="ghost" className="h-8 px-3" onClick={() => h.clipId && onShow(h.clipId)} aria-label={t('editor.drawer.showNamed', { name: baseName(h.source) })}>
              {t('editor.drawer.show')}
            </Button>
          )}
        </Row>
      ))}
    </ul>
  );
}

function SearchResults({ found, searching, busy, error, onAdd, onShow }: { found: SearchReply | null; searching: boolean; busy: boolean; error: string | null; onAdd: (source: string) => void; onShow: (clipId: string) => void }): React.JSX.Element {
  const { t } = useT();
  if (error) {
    return <p className="text-sm text-destructive select-text">{error}</p>;
  }
  if (!found) {
    return <GreyRows label={t('editor.drawer.searching')} />;
  }
  const noTextModel = found.contentSearch && !found.textModel && found.english;
  const note = !noTextModel && found.filters.length > 0 ? t('editor.drawer.withFilters', { filters: found.filters.join(', ') }) : null;
  return (
    <div className={searching ? 'opacity-60 transition-opacity' : 'transition-opacity'}>
      <p className="mb-2 text-xs text-muted-foreground" aria-live="polite">
        {searching ? <Spinner className="mr-1.5 inline size-3" /> : null}
        {found.hits.length === 0 ? t('editor.drawer.noMatch') : t('common.photos', { count: found.hits.length })} {note ? `· ${note}` : ''}
      </p>
      {noTextModel ? <ModelOffer pack="search" note={t('editor.drawer.noTextModel')} className="mb-3 space-y-2 rounded-lg bg-raised p-2.5" /> : null}
      {found.hits.length === 0 ? <p className="py-6 text-center text-sm text-muted-foreground">{t('editor.drawer.tryAnother')}</p> : null}
      <HitList hits={found.hits} busy={busy} onAdd={onAdd} onShow={onShow} />
    </div>
  );
}

/** All the photos: search by what is in them, the place, the date or the person, and bring back the ones Muninn left out. */
export function ExcludedDrawer({ open, onOpenChange, project, onAdded, onAddFiles, onShowClip }: { open: boolean; onOpenChange: (open: boolean) => void; project: Project; onAdded: (project: Project, count: number, base: Project) => void; onAddFiles: () => void; onShowClip?: (clipId: string) => void }): React.JSX.Element {
  const { t } = useT();
  const [items, setItems] = useState<ExcludedItem[] | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [query, setQuery] = useState('');
  const [scope, setScope] = useState<Scope>('all');
  const [found, setFound] = useState<SearchReply | null>(null);
  const [library, setLibrary] = useState<SearchHit[] | null>(null);
  const [searching, setSearching] = useState(false);
  const [people, setPeople] = useState<{ number: number; photos: number; sample: string }[]>([]);
  /** Photos looked at so far, while the engine works out what is in the ones added by hand; null when there is nothing to wait for. */
  const [looking, setLooking] = useState<{ done: number; total: number } | null>(null);
  const [contentReady, setContentReady] = useState(0);
  const excludedCount = project.films[0]?.excluded.length ?? 0;

  // Free-text search (what a photo shows, a date, a place, a person), a moment after the last key.
  const text = query.trim();
  // closing the drawer clears the search: it opens on all the photos again
  useEffect(() => {
    if (!open) {
      setQuery('');
      setScope('all');
    }
  }, [open]);

  useEffect(() => {
    if (!open || text === '') {
      setFound(null);
      setSearching(false);
      return;
    }
    let alive = true;
    setSearching(true);
    const timer = window.setTimeout(() => {
      rpc<SearchReply>('media.search', { project, query: text, scope })
        .promise.then((r) => {
          if (alive) {
            setFound(r);
            setSearching(false);
          }
        })
        .catch((e) => {
          if (alive) {
            setError(friendlyError(e));
            setSearching(false);
          }
        });
    }, 350);
    return () => {
      alive = false;
      window.clearTimeout(timer);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, text, scope, contentReady]);

  // Adding photos by hand only works out their framing: what is in them is looked at here, the first time somebody may search, and never in the way.
  // Closing the drawer stops it; it goes on from there the next time.
  useEffect(() => {
    if (!open) {
      return;
    }
    const call = rpc<{ prepared: number; pending: number }>('media.prepareSearch', { project }, (p) => setLooking(p.done < p.total ? { done: p.done, total: p.total } : null));
    call.promise
      .then((r) => {
        if (r.prepared > 0) {
          setContentReady((n) => n + 1);
        }
      })
      // cancelled, or no analysis models: the search works with the date, the place and the people
      .catch(() => undefined)
      .finally(() => setLooking(null));
    return () => call.cancel();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, project.films[0]?.tracks.visual.length]);

  // The whole library (an empty search): the list of "Todas" and "En la película", and the source of the search ideas.
  useEffect(() => {
    if (!open) {
      return;
    }
    let alive = true;
    void rpc<SearchReply>('media.search', { project, query: '', scope: 'all' })
      .promise.then((r) => alive && setLibrary(r.hits))
      .catch(() => alive && setLibrary([]));
    return () => {
      alive = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, project.films[0]?.excluded, project.films[0]?.tracks.visual.length]);

  useEffect(() => {
    if (!open) {
      return;
    }
    let alive = true;
    void rpc<{ people: { number: number; photos: number; sample: string }[] }>('media.people', { project })
      .promise.then((r) => alive && setPeople(r.people))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open]);

  useEffect(() => {
    if (!open) {
      return;
    }
    let alive = true;
    setItems(null);
    rpc<{ items: ExcludedItem[] }>('project.excluded', { project })
      .promise.then((r) => alive && setItems(r.items))
      .catch((e) => alive && setError(friendlyError(e)));
    return () => {
      alive = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, project.films[0]?.excluded]);

  const groups = useMemo(() => {
    const taken = new Set<string>();
    return GROUPS.map((g) => {
      const list = (items ?? []).filter((i) => !taken.has(i.source) && g.test(i.reasonCodes));
      list.forEach((i) => taken.add(i.source));
      return { ...g, list };
    }).filter((g) => g.list.length > 0);
  }, [items]);

  const ideas = useMemo(() => suggestionsFrom(library ?? []), [library]);
  const listed = useMemo(() => (library ?? []).filter((h) => (scope === 'film' ? !h.excluded : true)), [library, scope]);

  const add = async (sources: string[]): Promise<void> => {
    setBusy(true);
    try {
      const base = project;
      const reply = await runWorking({ title: t('editor.toast.adding') }, () => rpc<{ project: Project }>('project.addMedia', { project: base, sources }).promise);
      onAdded(reply.project, sources.length, base);
      setItems((prev) => (prev ?? []).filter((i) => !sources.includes(i.source)));
    } catch (e) {
      setError(friendlyError(e));
    } finally {
      setBusy(false);
    }
  };
  const show = (id: string): void => {
    onShowClip?.(id);
    onOpenChange(false);
  };

  return (
    <D.Root open={open} onOpenChange={onOpenChange}>
      <D.Portal>
        <D.Overlay className="fixed inset-0 z-40 bg-black/50 data-[state=open]:animate-in data-[state=open]:fade-in-0" />
        <D.Content className="fixed inset-y-0 right-0 z-50 flex w-[min(460px,100vw)] flex-col border-l border-border bg-surface shadow-2xl outline-none data-[state=open]:animate-in data-[state=open]:slide-in-from-right-8 data-[state=open]:fade-in-0 motion-reduce:animate-none">
          <header className="flex shrink-0 items-start justify-between gap-3 px-6 pb-3 pt-6">
            <div>
              <D.Title className="font-display text-2xl font-semibold tracking-tight">{t('editor.drawer.title')}</D.Title>
              <D.Description className="mt-1 text-sm text-muted-foreground">{t('editor.drawer.description')}</D.Description>
            </div>
            <D.Close className="grid size-9 shrink-0 place-items-center rounded-lg text-muted-foreground hover:bg-raised hover:text-foreground" aria-label={t('common.close')}>
              <X className="size-4" />
            </D.Close>
          </header>
          <div className="shrink-0 space-y-2.5 px-6 pb-4">
            <div className="relative">
              <Search aria-hidden className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-muted-foreground" />
              <Input
                type="search"
                value={query}
                onChange={(e) => setQuery(e.target.value)}
                placeholder={t('editor.drawer.searchPlaceholder')}
                aria-label={t('editor.drawer.searchLabel')}
                data-testid="media-search"
                className="h-10 w-full pl-9 pr-9"
              />
              {query ? (
                <button type="button" aria-label={t('editor.drawer.clearSearch')} onClick={() => setQuery('')} className="absolute right-2 top-1/2 grid size-6 -translate-y-1/2 place-items-center rounded-md text-muted-foreground hover:text-foreground">
                  <X className="size-4" />
                </button>
              ) : null}
            </div>
            <Segmented<Scope>
              label={t('editor.drawer.scopeLabel')}
              value={scope}
              onChange={setScope}
              className="w-full [&>button]:flex-1 [&>button]:px-2"
              options={[
                { value: 'all', label: t('editor.drawer.scopeAll') },
                { value: 'film', label: t('editor.drawer.inFilm') },
                { value: 'excluded', label: excludedCount > 0 ? t('editor.drawer.scopeOutCount', { count: excludedCount }) : t('editor.drawer.scopeOut') },
              ]}
            />
            {/* ideas to search are no use on an empty «Fuera» list */}
            {text === '' && ideas.length > 0 && !(scope === 'excluded' && items?.length === 0) ? (
              <div className="flex flex-wrap items-center gap-1.5">
                <span className="text-xs text-muted-foreground">{t('editor.drawer.try')}</span>
                {ideas.map((e) => (
                  <button key={e} type="button" onClick={() => setQuery(e)} className="h-8 rounded-full bg-raised px-3 text-xs text-foreground hover:bg-border">
                    {e}
                  </button>
                ))}
              </div>
            ) : null}
            {people.length > 0 ? (
              <div className="flex items-center gap-2 overflow-x-auto pb-0.5" aria-label={t('editor.drawer.people')}>
                {people.slice(0, 8).map((p) => (
                  <PersonChip key={p.number} person={p} onPick={() => setQuery((q) => (q.includes(`persona ${p.number}`) ? q : `${q.trim()} persona ${p.number}`.trim()))} />
                ))}
              </div>
            ) : null}
          </div>
          <div className="min-h-0 flex-1 space-y-6 overflow-y-auto px-6 pb-6" data-testid={text === '' && scope === 'excluded' ? 'excluded-list' : 'search-results'}>
            {looking && text !== '' ? (
              <p className="text-xs text-muted-foreground tabular" data-testid="search-preparing">
                {t('editor.drawer.looking', { done: looking.done, total: looking.total })}
              </p>
            ) : null}
            {text !== '' ? <SearchResults found={found} searching={searching} busy={busy} error={error} onAdd={(s) => void add([s])} onShow={show} /> : null}
            {text === '' && scope !== 'excluded' ? (
              library === null ? (
                <GreyRows label={t('editor.drawer.moment')} />
              ) : listed.length === 0 ? (
                <p className="py-8 text-center text-sm text-muted-foreground">{t('editor.drawer.noPhotos')}</p>
              ) : (
                <div>
                  <p className="mb-2 text-xs text-muted-foreground">{t('common.photos', { count: listed.length })}</p>
                  <HitList hits={listed} busy={busy} onAdd={(s) => void add([s])} onShow={show} />
                </div>
              )
            ) : null}
            {text === '' && scope === 'excluded' && items === null && !error ? <GreyRows label={t('editor.drawer.moment')} /> : null}
            {text === '' && scope === 'excluded' && error ? <p className="text-sm text-destructive select-text">{error}</p> : null}
            {text === '' && scope === 'excluded' && items?.length === 0 ? <p className="py-8 text-center text-sm text-muted-foreground">{t('editor.drawer.usedAll')}</p> : null}
            {(text === '' && scope === 'excluded' ? groups : []).map((g) => (
              <section key={g.id} className="space-y-1.5">
                <h3 className="text-sm font-medium">
                  {t(g.key)} <span className="font-normal text-muted-foreground">· {g.list.length}</span>
                </h3>
                <ul>
                  {g.list.map((item) => (
                    <Row key={item.source} source={item.source} title={titleOf(item.source, item.capturedAt, null)} detail={item.reasons[0] ?? t('editor.drawer.leftOut')}>
                      <Button variant="secondary" className="h-8 px-3" disabled={busy} onClick={() => void add([item.source])} aria-label={t('editor.drawer.addNamed', { name: baseName(item.source) })}>
                        <Plus /> {t('common.add')}
                      </Button>
                    </Row>
                  ))}
                </ul>
              </section>
            ))}
          </div>
          <footer className="shrink-0 border-t border-border px-6 py-4">
            <Button variant="secondary" className="w-full" onClick={onAddFiles}>
              <ImagePlus /> {t('editor.drawer.addFromFolder')}
            </Button>
          </footer>
        </D.Content>
      </D.Portal>
    </D.Root>
  );
}
