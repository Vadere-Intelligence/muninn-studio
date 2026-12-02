import { ImagePlus, Plus, Search, X } from 'lucide-react';
import { Dialog as D } from 'radix-ui';
import * as React from 'react';
import { useEffect, useMemo, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { baseName } from '@/lib/format';
import { thumbnail } from '@/lib/media';
import { errorMessage, fileUrl, rpc } from '@/lib/rpc';
import type { ExcludedItem, Project } from '@/lib/types';

const GROUPS: { id: string; title: string; test: (codes: string[]) => boolean }[] = [
  { id: 'removed', title: 'Las que quitaste tú', test: (c) => c.includes('removed') },
  { id: 'stitched', title: 'Unidas en una panorámica', test: (c) => c.includes('stitched') },
  { id: 'dup', title: 'Muy parecidas a otra', test: (c) => c.includes('duplicate') || c.includes('burst') },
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

const SCOPES: { id: Scope; label: string }[] = [
  { id: 'all', label: 'Todas' },
  { id: 'film', label: 'En la película' },
  { id: 'excluded', label: 'Fuera' },
];

const EXAMPLES = ['playa', 'un perro', 'atardecer', 'agosto 2024', 'nieve'];

function dateText(iso: string | null): string | null {
  if (!iso) {
    return null;
  }
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? null : d.toLocaleDateString('es-ES', { day: 'numeric', month: 'short', year: 'numeric' });
}

function Row({ source, subtitle, children }: { source: string; subtitle: string; children: React.ReactNode }): React.JSX.Element {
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
          {baseName(source)}
        </p>
        <p className="truncate text-xs text-muted-foreground">{subtitle}</p>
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
    <button type="button" onClick={onPick} className="flex shrink-0 items-center gap-1.5 rounded-full bg-raised py-1 pl-1 pr-2.5 text-xs hover:bg-border" aria-label={`Persona ${person.number}, en ${person.photos} fotos`} data-testid={`person-${person.number}`}>
      <span className="size-6 overflow-hidden rounded-full bg-border">{src ? <img src={fileUrl(src)} alt="" className="size-full object-cover" draggable={false} /> : null}</span>
      Persona {person.number}
      <span className="text-muted-foreground">{person.photos}</span>
    </button>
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
      ? 'Solo busco palabras sueltas muy comunes: falta el modelo de lenguaje de las fotos.'
      : found.filters.length > 0
        ? `Con: ${found.filters.join(', ')}`
        : null;
  return (
    <div className={searching ? 'opacity-60 transition-opacity' : 'transition-opacity'}>
      <p className="mb-2 text-xs text-muted-foreground" aria-live="polite">
        {found.hits.length === 0 ? 'No he encontrado nada.' : found.hits.length === 1 ? '1 foto' : `${found.hits.length} fotos`} {note ? `· ${note}` : ''}
      </p>
      {found.hits.length === 0 ? <p className="py-6 text-center text-sm text-muted-foreground">Prueba con otra palabra: «playa», «un perro», «atardecer», «agosto 2024», «Lisboa»…</p> : null}
      <ul>
        {found.hits.map((h) => (
          <Row key={h.source} source={h.source} subtitle={[h.excluded ? 'Fuera de la película' : 'En la película', dateText(h.takenAt), h.place].filter(Boolean).join(' · ')}>
            {h.excluded ? (
              <Button variant="secondary" className="h-9 px-3" disabled={busy} onClick={() => onAdd(h.source)} aria-label={`Añadir ${baseName(h.source)}`}>
                <Plus /> Añadir
              </Button>
            ) : (
              <Button variant="ghost" className="h-9 px-3" onClick={() => h.clipId && onShow(h.clipId)} aria-label={`Ver ${baseName(h.source)} en la película`}>
                Ver
              </Button>
            )}
          </Row>
        ))}
      </ul>
    </div>
  );
}

/** Photos and videos Muninn left out, with the reason in plain words and a button to bring each one back where it belongs by date. */
export function ExcludedDrawer({ open, onOpenChange, project, onAdded, onAddFiles, onShowClip }: { open: boolean; onOpenChange: (open: boolean) => void; project: Project; onAdded: (project: Project, count: number, base: Project) => void; onAddFiles: () => void; onShowClip?: (clipId: string) => void }): React.JSX.Element {
  const [items, setItems] = useState<ExcludedItem[] | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [query, setQuery] = useState('');
  const [scope, setScope] = useState<Scope>('all');
  const [found, setFound] = useState<SearchReply | null>(null);
  const [searching, setSearching] = useState(false);
  const [people, setPeople] = useState<{ number: number; photos: number; sample: string }[]>([]);

  // Free-text search (what a photo shows, a date, a place, a person), a moment after the last key.
  const text = query.trim();
  // closing the drawer clears the search: it opens on the list of left out photos again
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
            setError(errorMessage(e));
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
      .catch((e) => alive && setError(errorMessage(e)));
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

  const add = async (sources: string[]): Promise<void> => {
    setBusy(true);
    try {
      const base = project;
      const reply = await rpc<{ project: Project }>('project.addMedia', { project: base, sources }).promise;
      onAdded(reply.project, sources.length, base);
      setItems((prev) => (prev ?? []).filter((i) => !sources.includes(i.source)));
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <D.Root open={open} onOpenChange={onOpenChange}>
      <D.Portal>
        <D.Overlay className="fixed inset-0 z-40 bg-black/50 data-[state=open]:animate-in data-[state=open]:fade-in-0" />
        <D.Content className="fixed inset-y-0 right-0 z-50 flex w-[min(460px,100vw)] flex-col border-l border-border bg-surface shadow-2xl outline-none data-[state=open]:animate-in data-[state=open]:slide-in-from-right-8 data-[state=open]:fade-in-0">
          <header className="flex shrink-0 items-start justify-between gap-3 px-6 pb-3 pt-6">
            <div>
              <D.Title className="font-display text-2xl font-semibold tracking-tight">Buscar y lo que quedó fuera</D.Title>
              <D.Description className="mt-1 text-sm text-muted-foreground">Fotos que Muninn no ha puesto en la película. Añade las que quieras: se colocan según su fecha.</D.Description>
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
                className="h-10 w-full pl-9"
              />
            </div>
            {text === '' ? (
              <div className="flex flex-wrap items-center gap-1.5">
                <span className="text-xs text-muted-foreground">Prueba:</span>
                {EXAMPLES.map((e) => (
                  <button key={e} type="button" onClick={() => setQuery(e)} className="rounded-full bg-raised px-2.5 py-1 text-xs text-foreground hover:bg-border">
                    {e}
                  </button>
                ))}
              </div>
            ) : (
              <div className="flex items-center gap-1.5" role="radiogroup" aria-label="Dónde buscar">
                {SCOPES.map((o) => (
                  <button
                    key={o.id}
                    type="button"
                    role="radio"
                    aria-checked={scope === o.id}
                    onClick={() => setScope(o.id)}
                    className={`rounded-full px-3 py-1 text-xs font-medium transition-colors ${scope === o.id ? 'bg-accent text-accent-foreground' : 'bg-raised text-muted-foreground hover:text-foreground'}`}
                  >
                    {o.label}
                  </button>
                ))}
              </div>
            )}
            {people.length > 0 ? (
              <div className="flex items-center gap-2 overflow-x-auto pb-0.5" aria-label="Personas">
                {people.slice(0, 8).map((p) => (
                  <PersonChip key={p.number} person={p} onPick={() => setQuery((q) => (q.includes(`persona ${p.number}`) ? q : `${q.trim()} persona ${p.number}`.trim()))} />
                ))}
              </div>
            ) : null}
          </div>
          <div className="min-h-0 flex-1 space-y-6 overflow-y-auto px-6 pb-6" data-testid={text === '' ? 'excluded-list' : 'search-results'}>
            {text !== '' ? (
              <SearchResults
                found={found}
                searching={searching}
                busy={busy}
                error={error}
                onAdd={(s) => void add([s])}
                onShow={(id) => {
                  onShowClip?.(id);
                  onOpenChange(false);
                }}
              />
            ) : null}
            {text !== '' ? null : items === null && !error ? <p className="py-8 text-center text-sm text-muted-foreground">Un momento…</p> : null}
            {text === '' && error ? <p className="text-sm text-destructive select-text">{error}</p> : null}
            {text === '' && items?.length === 0 ? <p className="py-8 text-center text-sm text-muted-foreground">Muninn ha usado todas tus fotos.</p> : null}
            {(text === '' ? groups : []).map((g) => (
              <section key={g.id} className="space-y-1.5">
                <h3 className="text-sm font-medium">
                  {g.title} <span className="font-normal text-muted-foreground">· {g.list.length}</span>
                </h3>
                <ul>
                  {g.list.map((item) => (
                    <Row key={item.source} source={item.source} subtitle={item.reasons[0] ?? 'Muninn la ha dejado fuera.'}>
                      <Button variant="secondary" className="h-9 px-3" disabled={busy} onClick={() => void add([item.source])} aria-label={`Añadir ${baseName(item.source)}`}>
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
