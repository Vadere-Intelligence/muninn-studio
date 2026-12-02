import { ImagePlus, Plus, Search, X } from 'lucide-react';
import { Dialog as D } from 'radix-ui';
import * as React from 'react';
import { useEffect, useMemo, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { Segmented } from '@/components/ui/segmented';
import { baseName } from '@/lib/format';
import { thumbnail } from '@/lib/media';
import { cityOf, formatPlace } from '@/lib/places';
import { friendlyError } from '@/lib/errors';
import { fileUrl, rpc } from '@/lib/rpc';
import type { ExcludedItem, Project } from '@/lib/types';

const GROUPS: { id: string; title: string; test: (codes: string[]) => boolean }[] = [
  { id: 'removed', title: 'Las que quitaste tú', test: (c) => c.includes('removed') },
  { id: 'stitched', title: 'Unidas en una panorámica', test: (c) => c.includes('stitched') },
  { id: 'dup', title: 'Muy parecidas a otra', test: (c) => c.includes('duplicate') || c.includes('burst') },
  { id: 'damaged', title: 'Dañadas o incompletas', test: (c) => c.includes('damaged') },
  { id: 'blur', title: 'Movidas o desenfocadas', test: (c) => c.includes('blurry') },
  { id: 'shot', title: 'Capturas y documentos', test: (c) => c.includes('screenshot') || c.includes('document') || c.includes('meme') },
  { id: 'light', title: 'Muy oscuras, muy claras o vacías', test: (c) => c.includes('dark') || c.includes('bright') || c.includes('exposure') || c.includes('blank') },
  { id: 'other', title: 'Otras', test: () => true },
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

const MONTHS = ['enero', 'febrero', 'marzo', 'abril', 'mayo', 'junio', 'julio', 'agosto', 'septiembre', 'octubre', 'noviembre', 'diciembre'];

function dateText(iso: string | null | undefined): string | null {
  if (!iso) {
    return null;
  }
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? null : d.toLocaleDateString('es-ES', { day: 'numeric', month: 'short', year: 'numeric' }).replace(/\./g, '');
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

function Row({ source, title, detail, children }: { source: string; title: string; detail: string; children: React.ReactNode }): React.JSX.Element {
  const [src, setSrc] = useState<string | null>(null);
  const rowRef = React.useRef<HTMLLIElement>(null);
  const seen = useSeen(rowRef);
  useEffect(() => {
    if (!seen) {
      return;
    }
    let alive = true;
    void thumbnail(source, 160)
      .then((p) => alive && setSrc(p))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [source, seen]);
  return (
    <li ref={rowRef} style={{ contentVisibility: 'auto', containIntrinsicSize: 'auto 66px' }} className="flex items-center gap-3 rounded-lg p-1.5 hover:bg-raised/60">
      <div className="h-[54px] w-24 shrink-0 overflow-hidden rounded-md bg-raised">{src ? <img src={fileUrl(src)} alt="" className="size-full object-cover" draggable={false} /> : null}</div>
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
    <button type="button" onClick={onPick} className="flex h-8 shrink-0 items-center gap-1.5 rounded-full bg-raised pl-1 pr-3 text-xs hover:bg-border" aria-label={`Persona ${person.number}, en ${person.photos} fotos`} data-testid={`person-${person.number}`}>
      <span className="size-6 overflow-hidden rounded-full bg-border">{src ? <img src={fileUrl(src)} alt="" className="size-full object-cover" draggable={false} /> : null}</span>
      Persona {person.number}
      <span className="text-muted-foreground">{person.photos}</span>
    </button>
  );
}

function HitList({ hits, busy, onAdd, onShow }: { hits: SearchHit[]; busy: boolean; onAdd: (source: string) => void; onShow: (clipId: string) => void }): React.JSX.Element {
  return (
    <ul>
      {hits.map((h) => (
        <Row key={h.source} source={h.source} title={titleOf(h.source, h.takenAt, h.place)} detail={h.excluded ? 'No está en la película' : 'En la película'}>
          {h.excluded ? (
            <Button variant="secondary" className="h-8 px-3" disabled={busy} onClick={() => onAdd(h.source)} aria-label={`Añadir ${baseName(h.source)}`}>
              <Plus /> Añadir
            </Button>
          ) : (
            <Button variant="ghost" className="h-8 px-3" onClick={() => h.clipId && onShow(h.clipId)} aria-label={`Ver ${baseName(h.source)} en la película`}>
              Ver
            </Button>
          )}
        </Row>
      ))}
    </ul>
  );
}

function SearchResults({ found, searching, busy, error, onAdd, onShow }: { found: SearchReply | null; searching: boolean; busy: boolean; error: string | null; onAdd: (source: string) => void; onShow: (clipId: string) => void }): React.JSX.Element {
  if (error) {
    return <p className="text-sm text-destructive select-text">{error}</p>;
  }
  if (!found) {
    return <p className="py-8 text-center text-sm text-muted-foreground">Buscando…</p>;
  }
  const note =
    found.contentSearch && !found.textModel && found.english
      ? 'Solo se entienden palabras sueltas muy comunes: falta el modelo de lenguaje de las fotos.'
      : found.filters.length > 0
        ? `Con: ${found.filters.join(', ')}`
        : null;
  return (
    <div className={searching ? 'opacity-60 transition-opacity' : 'transition-opacity'}>
      <p className="mb-2 text-xs text-muted-foreground" aria-live="polite">
        {found.hits.length === 0 ? 'No hay ninguna foto así.' : found.hits.length === 1 ? '1 foto' : `${found.hits.length} fotos`} {note ? `· ${note}` : ''}
      </p>
      {found.hits.length === 0 ? <p className="py-6 text-center text-sm text-muted-foreground">Prueba con otra palabra, un sitio o un mes.</p> : null}
      <HitList hits={found.hits} busy={busy} onAdd={onAdd} onShow={onShow} />
    </div>
  );
}

/** All the photos: search by what is in them, the place, the date or the person, and bring back the ones Muninn left out. */
export function ExcludedDrawer({ open, onOpenChange, project, onAdded, onAddFiles, onShowClip }: { open: boolean; onOpenChange: (open: boolean) => void; project: Project; onAdded: (project: Project, count: number, base: Project) => void; onAddFiles: () => void; onShowClip?: (clipId: string) => void }): React.JSX.Element {
  const [items, setItems] = useState<ExcludedItem[] | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [query, setQuery] = useState('');
  const [scope, setScope] = useState<Scope>('all');
  const [found, setFound] = useState<SearchReply | null>(null);
  const [library, setLibrary] = useState<SearchHit[] | null>(null);
  const [searching, setSearching] = useState(false);
  const [people, setPeople] = useState<{ number: number; photos: number; sample: string }[]>([]);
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
  }, [open, text, scope]);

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
      const reply = await rpc<{ project: Project }>('project.addMedia', { project: base, sources }).promise;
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
              <D.Title className="font-display text-2xl font-semibold tracking-tight">Tus fotos</D.Title>
              <D.Description className="mt-1 text-sm text-muted-foreground">Busca por lo que se ve, el sitio o la fecha. Las que añadas se colocan según su fecha.</D.Description>
            </div>
            <D.Close className="grid size-9 shrink-0 place-items-center rounded-lg text-muted-foreground hover:bg-raised hover:text-foreground" aria-label="Cerrar">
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
                placeholder="Busca por lo que se ve, el sitio o la fecha…"
                aria-label="Buscar fotos"
                data-testid="media-search"
                className="h-10 w-full pl-9 pr-9"
              />
              {query ? (
                <button type="button" aria-label="Borrar búsqueda" onClick={() => setQuery('')} className="absolute right-2 top-1/2 grid size-6 -translate-y-1/2 place-items-center rounded-md text-muted-foreground hover:text-foreground">
                  <X className="size-4" />
                </button>
              ) : null}
            </div>
            <Segmented<Scope>
              label="Qué fotos ver"
              value={scope}
              onChange={setScope}
              className="w-full [&>button]:flex-1 [&>button]:px-2"
              options={[
                { value: 'all', label: 'Todas' },
                { value: 'film', label: 'En la película' },
                { value: 'excluded', label: excludedCount > 0 ? `Fuera (${excludedCount})` : 'Fuera' },
              ]}
            />
            {text === '' && ideas.length > 0 ? (
              <div className="flex flex-wrap items-center gap-1.5">
                <span className="text-xs text-muted-foreground">Prueba:</span>
                {ideas.map((e) => (
                  <button key={e} type="button" onClick={() => setQuery(e)} className="h-8 rounded-full bg-raised px-3 text-xs text-foreground hover:bg-border">
                    {e}
                  </button>
                ))}
              </div>
            ) : null}
            {people.length > 0 ? (
              <div className="flex items-center gap-2 overflow-x-auto pb-0.5" aria-label="Personas">
                {people.slice(0, 8).map((p) => (
                  <PersonChip key={p.number} person={p} onPick={() => setQuery((q) => (q.includes(`persona ${p.number}`) ? q : `${q.trim()} persona ${p.number}`.trim()))} />
                ))}
              </div>
            ) : null}
          </div>
          <div className="min-h-0 flex-1 space-y-6 overflow-y-auto px-6 pb-6" data-testid={text === '' && scope === 'excluded' ? 'excluded-list' : 'search-results'}>
            {text !== '' ? <SearchResults found={found} searching={searching} busy={busy} error={error} onAdd={(s) => void add([s])} onShow={show} /> : null}
            {text === '' && scope !== 'excluded' ? (
              library === null ? (
                <p className="py-8 text-center text-sm text-muted-foreground">Un momento…</p>
              ) : listed.length === 0 ? (
                <p className="py-8 text-center text-sm text-muted-foreground">Aún no hay fotos.</p>
              ) : (
                <div>
                  <p className="mb-2 text-xs text-muted-foreground">{listed.length === 1 ? '1 foto' : `${listed.length} fotos`}</p>
                  <HitList hits={listed} busy={busy} onAdd={(s) => void add([s])} onShow={show} />
                </div>
              )
            ) : null}
            {text === '' && scope === 'excluded' && items === null && !error ? <p className="py-8 text-center text-sm text-muted-foreground">Un momento…</p> : null}
            {text === '' && scope === 'excluded' && error ? <p className="text-sm text-destructive select-text">{error}</p> : null}
            {text === '' && scope === 'excluded' && items?.length === 0 ? <p className="py-8 text-center text-sm text-muted-foreground">Muninn ha usado todas tus fotos.</p> : null}
            {(text === '' && scope === 'excluded' ? groups : []).map((g) => (
              <section key={g.id} className="space-y-1.5">
                <h3 className="text-sm font-medium">
                  {g.title} <span className="font-normal text-muted-foreground">· {g.list.length}</span>
                </h3>
                <ul>
                  {g.list.map((item) => (
                    <Row key={item.source} source={item.source} title={titleOf(item.source, item.capturedAt, null)} detail={item.reasons[0] ?? 'Muninn la ha dejado fuera.'}>
                      <Button variant="secondary" className="h-8 px-3" disabled={busy} onClick={() => void add([item.source])} aria-label={`Añadir ${baseName(item.source)}`}>
                        <Plus /> Añadir
                      </Button>
                    </Row>
                  ))}
                </ul>
              </section>
            ))}
          </div>
          <footer className="shrink-0 border-t border-border px-6 py-4">
            <Button variant="secondary" className="w-full" onClick={onAddFiles}>
              <ImagePlus /> Añadir fotos desde otra carpeta…
            </Button>
          </footer>
        </D.Content>
      </D.Portal>
    </D.Root>
  );
}
