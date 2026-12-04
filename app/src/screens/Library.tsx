import { ArrowLeft, Camera, Clapperboard, FolderPlus, Search, Sparkles, X } from 'lucide-react';
import * as React from 'react';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { toast } from 'sonner';
import { Brand } from '@/components/Brand';
import { Stars } from '@/components/library/bits';
import { DetailPanel } from '@/components/library/DetailPanel';
import { PhotoGrid } from '@/components/library/PhotoGrid';
import { Sidebar } from '@/components/library/Sidebar';
import { ThemeToggle } from '@/components/ThemeToggle';
import { Select } from '@/components/ui/select';
import { Button } from '@/components/ui/button';
import { Progress } from '@/components/ui/progress';
import { Segmented } from '@/components/ui/segmented';
import { baseName, plural } from '@/lib/format';
import {
  EMPTY_SELECTION,
  activeFilterCount,
  asSmartFilter,
  cleanFilter,
  clickSelect,
  pruneSelection,
  scanLabel,
  shortPlace,
  type LibAlbum,
  type LibDetail,
  type LibFacets,
  type LibFilter,
  type LibQueryReply,
  type LibRow,
  type LibSort,
  type LibStatus,
  type SelectionState,
} from '@/lib/library';
import { errorMessage, isCancelled, rpc } from '@/lib/rpc';
import type { Theme } from '@/lib/theme';
import { cn } from '@/lib/utils';

interface Props {
  theme: Theme;
  toggleTheme: () => void;
  onBack: () => void;
  onImport: () => void;
  /** Starts a new film from a folder of links (the same flow as dropping a folder on the start screen). */
  onNewFilm: (folder: string, count: number) => void;
}

const EMPTY_FACETS: LibFacets = { places: [], tags: [], years: [], people: [], albums: [] };
const SORTS: { value: LibSort; label: string }[] = [
  { value: 'date-desc', label: 'Recientes primero' },
  { value: 'date-asc', label: 'Antiguas primero' },
  { value: 'rating', label: 'Mejor valoradas' },
  { value: 'name', label: 'Por nombre' },
];

export function Library({ theme, toggleTheme, onBack, onImport, onNewFilm }: Props): React.JSX.Element {
  const [status, setStatus] = useState<LibStatus | null>(null);
  const [facets, setFacets] = useState<LibFacets>(EMPTY_FACETS);
  const [filter, setFilter] = useState<LibFilter>({ sort: 'date-desc' });
  const [typed, setTyped] = useState('');
  const [result, setResult] = useState<LibQueryReply | null>(null);
  const [selection, setSelection] = useState<SelectionState>(EMPTY_SELECTION);
  const [detail, setDetail] = useState<LibDetail | null>(null);
  const [tick, setTick] = useState(0);
  const [scanning, setScanning] = useState(false);
  const [creating, setCreating] = useState(false);
  const lastCounts = useRef('');

  const refresh = useCallback(() => setTick((t) => t + 1), []);

  // status: every couple of seconds while something runs, and now and then otherwise (an import in another screen, a rescan on start)
  useEffect(() => {
    let alive = true;
    const load = (): void => {
      void rpc<LibStatus>('library.status', {}).promise.then((s) => {
        if (!alive) {
          return;
        }
        setStatus(s);
        const sig = `${s.counts.items}|${s.counts.pending}|${s.counts.pendingAi}|${s.counts.people}|${s.folders.length}|${s.scan.running}`;
        if (sig !== lastCounts.current) {
          lastCounts.current = sig;
          refresh();
        }
      }).catch(() => undefined);
    };
    load();
    const id = window.setInterval(load, 1800);
    return () => {
      alive = false;
      window.clearInterval(id);
    };
  }, [refresh]);

  // facets
  useEffect(() => {
    let alive = true;
    void rpc<LibFacets>('library.facets', {}).promise.then((f) => alive && setFacets(f)).catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [tick]);

  // the search box waits for a pause in typing
  useEffect(() => {
    const id = window.setTimeout(() => setFilter((f) => (f.text === typed.trim() || (!f.text && !typed.trim()) ? f : { ...f, text: typed.trim() })), 280);
    return () => window.clearTimeout(id);
  }, [typed]);

  const request = useMemo(() => cleanFilter(filter), [filter]);
  const requestKey = JSON.stringify(request);

  useEffect(() => {
    let alive = true;
    const call = rpc<LibQueryReply>('library.query', { filter: request });
    void call.promise
      .then((r) => {
        if (alive) {
          setResult(r);
          setSelection((s) => pruneSelection(s, r.items.map((i) => i.id)));
        }
      })
      .catch((e) => !isCancelled(e) && alive && toast.error('No he podido buscar', { description: errorMessage(e) }));
    return () => {
      alive = false;
      call.cancel();
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [requestKey, tick]);

  const items = result?.items ?? [];
  const order = useMemo(() => items.map((i) => i.id), [items]);
  const selectedSet = useMemo(() => new Set(selection.ids), [selection.ids]);
  const selectedRows = useMemo(() => items.filter((i) => selectedSet.has(i.id)), [items, selectedSet]);
  const album = facets.albums.find((a) => a.id === filter.albumId) ?? null;

  // the detail of a single selected photo
  const singleId = selectedRows.length === 1 ? selectedRows[0]!.id : null;
  const shownId = useRef<number | null>(null);
  useEffect(() => {
    let alive = true;
    if (shownId.current !== singleId) {
      shownId.current = singleId;
      setDetail(null);
    }
    if (singleId != null) {
      void rpc<{ item: LibDetail }>('library.item', { id: singleId }).promise.then((r) => alive && setDetail(r.item)).catch(() => undefined);
    }
    return () => {
      alive = false;
    };
  }, [singleId, tick]);

  const patchFilter = useCallback((patch: Partial<LibFilter>) => setFilter((f) => ({ ...f, ...patch })), []);

  const clearFilters = (): void => {
    setTyped('');
    setFilter((f) => ({ sort: f.sort, albumId: f.albumId, folderId: f.folderId }));
  };

  const fail = (title: string) => (e: unknown): void => {
    toast.error(title, { description: errorMessage(e) });
  };

  const run = useCallback(async (method: Parameters<typeof rpc>[0], params: unknown, title: string): Promise<boolean> => {
    try {
      await rpc(method, params).promise;
      refresh();
      return true;
    } catch (e) {
      toast.error(title, { description: errorMessage(e) });
      return false;
    }
  }, [refresh]);

  const rescan = useCallback((folder?: string) => {
    setScanning(true);
    void rpc<{ added: number; running: boolean }>('library.scan', folder ? { folder } : {}).promise
      .then((r) => {
        if (r.added > 0) {
          toast(plural(r.added, 'foto nueva', 'fotos nuevas'));
        }
      })
      .catch((e) => !isCancelled(e) && fail('No he podido mirar las carpetas')(e))
      .finally(() => {
        setScanning(false);
        refresh();
      });
  }, [refresh]);

  const addFolder = useCallback(async () => {
    const path = await window.muninn.pickFolder();
    if (!path) {
      return;
    }
    try {
      const r = await rpc<{ takeout?: { detected: boolean; zips: number } }>('library.addFolder', { path }).promise;
      refresh();
      const takeout = r.takeout;
      if (takeout?.detected) {
        toast(`Vigilando ${baseName(path)}`, { description: 'Es una descarga de Google Fotos: leo las fechas y los lugares de sus archivos .json.' });
      } else if (takeout && takeout.zips > 0) {
        toast(`Vigilando ${baseName(path)}`, { description: 'Hay archivos .zip: extráelos primero (si son de Google Takeout, déjalos junto a sus .json) y vuelve a mirar la carpeta.' });
      } else {
        toast(`Vigilando ${baseName(path)}`, { description: 'Mirando qué hay dentro…' });
      }
      rescan();
    } catch (e) {
      toast.error('No he podido añadir la carpeta', { description: errorMessage(e) });
    }
  }, [rescan, refresh]);

  const removeFolder = useCallback(async (path: string) => {
    if (await run('library.removeFolder', { path }, 'No he podido quitar la carpeta')) {
      toast(`Ya no vigilo ${baseName(path)}`, { description: 'Los archivos siguen donde estaban.' });
      setFilter((f) => ({ ...f, folderId: null }));
    }
  }, [run]);

  const ids = selection.ids;
  const createFilm = useCallback(async () => {
    if (ids.length === 0) {
      return;
    }
    setCreating(true);
    try {
      const name = album?.name ?? `Selección ${new Date().toLocaleDateString('es-ES').replace(/\//g, '-')}`;
      const r = await rpc<{ folder: string; count: number }>('library.stage', { ids, name }).promise;
      onNewFilm(r.folder, r.count);
    } catch (e) {
      fail('No he podido preparar la película')(e);
    } finally {
      setCreating(false);
    }
  }, [ids, album, onNewFilm]);

  const filterCount = activeFilterCount(filter);
  const scanText = status ? scanLabel(status.scan) : null;
  const counts = status?.counts;
  const hasFolders = (status?.folders.length ?? 0) > 0;
  const emptyLibrary = status !== null && counts !== undefined && counts.items === 0;
  const yearOptions = facets.years.map((y) => Number(y.name)).filter((y) => y > 0);

  return (
    <div className="screen-in flex h-full flex-col px-8 pb-5 pt-4">
      <header className="mx-auto flex h-12 w-full max-w-[1900px] items-center justify-between gap-4">
        <div className="flex items-center gap-4">
          <Button variant="ghost" onClick={onBack} aria-label="Volver al inicio">
            <ArrowLeft /> Inicio
          </Button>
          <Brand />
          <h1 className="font-display text-2xl font-semibold tracking-tight">Biblioteca</h1>
          {counts && counts.items > 0 ? <span className="text-sm text-muted-foreground tabular">{plural(counts.photos, 'foto', 'fotos')}{counts.videos > 0 ? ` y ${plural(counts.videos, 'vídeo', 'vídeos')}` : ''}</span> : null}
          {counts && (counts.takeoutDates ?? 0) + (counts.takeoutPlaces ?? 0) > 0 ? (
            <span className="text-sm text-muted-foreground tabular" data-testid="takeout-summary">
              Datos de Google Fotos: {plural(counts.takeoutDates ?? 0, 'fecha recuperada', 'fechas recuperadas')} y {plural(counts.takeoutPlaces ?? 0, 'lugar recuperado', 'lugares recuperados')}
            </span>
          ) : null}
        </div>
        <div className="flex items-center gap-2">
          <Button variant="outline" onClick={onImport}>
            <Camera /> Importar de cámara o móvil
          </Button>
          <ThemeToggle theme={theme} toggle={toggleTheme} />
        </div>
      </header>

      {scanText ? (
        <div className="mx-auto mt-1 flex w-full max-w-[1900px] items-center gap-3 text-sm text-muted-foreground" role="status" aria-live="polite">
          <Progress label="Progreso de la biblioteca" className="h-1.5 w-40" value={status && status.scan.total > 0 ? status.scan.done / status.scan.total : 0.04} />
          {scanText}
        </div>
      ) : null}

      {status && !status.aiAvailable && !emptyLibrary ? (
        <p className="mx-auto mt-2 w-full max-w-[1900px] rounded-lg bg-raised px-4 py-2 text-sm text-muted-foreground">
          Faltan los modelos de IA, así que por ahora solo hay fechas, lugares, etiquetas y estrellas. La búsqueda por lo que se ve y las personas se activan al instalarlos (mira la pantalla de comprobación).
        </p>
      ) : null}

      <div className={cn('mx-auto mt-3 grid min-h-0 w-full max-w-[1900px] flex-1 gap-5', selection.ids.length > 0 ? 'grid-cols-[230px_minmax(0,1fr)_320px]' : 'grid-cols-[230px_minmax(0,1fr)]')}>
        {status ? (
          <Sidebar
            status={status}
            facets={facets}
            filter={filter}
            busy={scanning || status.scan.running}
            onFilter={patchFilter}
            onAddFolder={() => void addFolder()}
            onRemoveFolder={(p) => void removeFolder(p)}
            onRescan={() => rescan()}
            onNewAlbum={(name) => void run('library.albumCreate', { name, kind: 'manual', ids: selection.ids }, 'No he podido crear el álbum').then((ok) => ok && toast(`Álbum «${name}» creado`))}
            onDeleteAlbum={(a) => {
              void run('library.albumDelete', { id: a.id }, 'No he podido borrar el álbum');
              if (filter.albumId === a.id) {
                patchFilter({ albumId: null });
              }
            }}
            onNamePerson={(id, name) => void run('library.namePerson', { id, name }, 'No he podido guardar el nombre').then((ok) => ok && toast(`Ahora conozco a ${name}`, { description: 'Lo reconoceré en todas sus fotos.' }))}
            onHidePerson={(id) => void run('library.hidePerson', { id }, 'No he podido quitarla')}
          />
        ) : (
          <div />
        )}

        <main className="flex min-h-0 min-w-0 flex-col gap-3">
          {emptyLibrary ? (
            <EmptyLibrary hasFolders={hasFolders} working={scanning || (status?.scan.running ?? false)} onAddFolder={() => void addFolder()} onImport={onImport} />
          ) : (
            <>
              <div className="flex flex-col gap-2" role="search">
              <div className="flex items-center gap-2">
                <div className="relative min-w-0 flex-1">
                  <Search className="pointer-events-none absolute left-3 top-3 size-4 text-muted-foreground" />
                  <input
                    aria-label="Buscar en la biblioteca"
                    placeholder="Busca «Marta en la playa», «Lisboa», «agosto 2024»…"
                    value={typed}
                    onChange={(e) => setTyped(e.target.value)}
                    className="h-10 w-full select-text rounded-lg border border-border bg-raised pl-10 pr-10 text-sm text-foreground placeholder:text-muted-foreground"
                  />
                  {typed ? (
                    <button type="button" aria-label="Borrar la búsqueda" onClick={() => setTyped('')} className="absolute right-1.5 top-1.5 grid size-7 place-items-center rounded-md text-muted-foreground hover:text-foreground">
                      <X className="size-4" />
                    </button>
                  ) : null}
                </div>
                <Segmented
                  label="Tipo"
                  value={filter.kind ?? 'all'}
                  onChange={(v) => patchFilter({ kind: v === 'all' ? null : v })}
                  options={[
                    { value: 'all', label: 'Todo' },
                    { value: 'photo', label: 'Fotos' },
                    { value: 'video', label: 'Vídeos' },
                  ]}
                />
              </div>
              <div className="grid grid-cols-[1fr_1fr_auto_1fr] items-center gap-2">
                <Select<string>
                  label="Año"
                  value={filter.years?.[0] !== undefined ? String(filter.years[0]) : 'all'}
                  onChange={(v) => patchFilter({ years: v === 'all' ? [] : [Number(v)] })}
                  options={[{ value: 'all', label: 'Cualquier año' }, ...yearOptions.map((y) => ({ value: String(y), label: String(y) }))]}
                />
                <Select<string>
                  label="Lugar"
                  value={filter.place ?? 'all'}
                  onChange={(v) => patchFilter({ place: v === 'all' ? undefined : v })}
                  options={[{ value: 'all', label: 'Cualquier lugar' }, ...facets.places.map((p) => ({ value: p.name, label: `${shortPlace(p.name)} (${p.count})` }))]}
                />
                <div className="flex h-10 items-center gap-1 rounded-lg border border-border bg-raised px-2">
                  <span className="pr-1 text-xs text-muted-foreground">Desde</span>
                  <Stars value={filter.minRating ?? 0} onChange={(v) => patchFilter({ minRating: v })} size="sm" label="Estrellas mínimas" />
                </div>
                <Select<string> label="Orden" value={filter.sort ?? 'date-desc'} onChange={(v) => patchFilter({ sort: v as LibSort })} options={SORTS.map((x) => ({ value: x.value, label: x.label }))} />
              </div>
              </div>

              <div className="flex min-h-9 flex-wrap items-center gap-x-4 gap-y-2 text-sm text-muted-foreground" aria-live="polite">
                <span className="tabular" data-testid="library-count">
                  {result ? (selection.ids.length > 0 ? `${selection.ids.length} de ${plural(result.total, 'resultado', 'resultados')}` : plural(result.total, 'resultado', 'resultados')) : 'Buscando…'}
                  {album ? ` en «${album.name}»` : ''}
                </span>
                {result && result.understood.length > 0 ? <span>He entendido: {result.understood.join(' · ')}</span> : null}
                {result && !result.textModel && result.english ? <span>Sin el modelo de texto no entiendo «{filter.text}», pero los filtros funcionan.</span> : null}
                {result && result.unindexed > 0 ? <span>Faltan {plural(result.unindexed, 'foto', 'fotos')} por analizar.</span> : null}
                {filterCount > 0 ? (
                  <Button variant="ghost" className="h-8 px-2" onClick={clearFilters}>
                    <X /> Quitar filtros
                  </Button>
                ) : null}
                {filterCount > 0 && !album ? (
                  <Button
                    variant="ghost"
                    className="h-8 px-2 text-accent-text"
                    onClick={() => void saveSmart(asSmartFilter(request), filter, run)}
                  >
                    <Sparkles /> Guardar como álbum inteligente
                  </Button>
                ) : null}
              </div>

              <div className="min-h-0 flex-1">
                {result && items.length === 0 ? (
                  <EmptyResults filtered={filterCount > 0} onClear={clearFilters} text={filter.text} />
                ) : (
                  <PhotoGrid
                    items={items}
                    selected={selectedSet}
                    resetKey={requestKey.replace(/"sort":"[^"]*"/, '')}
                    onClickItem={(id, mods) => setSelection((s) => clickSelect(s, order, id, mods))}
                    onClear={() => setSelection(EMPTY_SELECTION)}
                    onSelectAll={() => setSelection({ ids: order, anchor: order[0] ?? null })}
                  />
                )}
              </div>
            </>
          )}
        </main>

        {selection.ids.length > 0 ? (
          <DetailPanel
            rows={selectedRows}
            detail={detail}
            facets={facets}
            album={album}
            creating={creating}
            onClear={() => setSelection(EMPTY_SELECTION)}
            onRate={(rating) => void run('library.rate', { ids, rating }, 'No he podido poner las estrellas')}
            onAddTags={(tags) => void run('library.tag', { ids, add: tags }, 'No he podido etiquetar')}
            onRemoveTag={(tag) => void run('library.tag', { ids, remove: [tag] }, 'No he podido quitar la etiqueta')}
            onNamePerson={(id, name) => void run('library.namePerson', { id, name }, 'No he podido guardar el nombre').then((ok) => ok && toast(`Ahora conozco a ${name}`, { description: 'Lo reconoceré en todas sus fotos.' }))}
            onCreateFilm={() => void createFilm()}
            onAddToAlbum={(target) => void addToAlbum(target, ids, run, facets)}
            onRemoveFromAlbum={() => album && void run('library.albumUpdate', { id: album.id, remove: ids }, 'No he podido quitarlas del álbum')}
          />
        ) : null}
      </div>
    </div>
  );
}

async function addToAlbum(target: number | 'new', ids: number[], run: (m: Parameters<typeof rpc>[0], p: unknown, t: string) => Promise<boolean>, facets: LibFacets): Promise<void> {
  if (target === 'new') {
    const name = await askName('Nombre del álbum nuevo');
    if (name && (await run('library.albumCreate', { name, kind: 'manual', ids }, 'No he podido crear el álbum'))) {
      toast(`Álbum «${name}» creado`, { description: plural(ids.length, 'foto dentro', 'fotos dentro') });
    }
    return;
  }
  const name = facets.albums.find((a) => a.id === target)?.name ?? 'el álbum';
  if (await run('library.albumUpdate', { id: target, add: ids }, 'No he podido añadirlas')) {
    toast(`Añadidas a «${name}»`);
  }
}

async function saveSmart(filter: LibFilter, shown: LibFilter, run: (m: Parameters<typeof rpc>[0], p: unknown, t: string) => Promise<boolean>): Promise<void> {
  const suggestion = shown.text?.trim() || 'Mi búsqueda';
  const name = await askName('Nombre del álbum inteligente', suggestion);
  if (name && (await run('library.albumCreate', { name, kind: 'smart', filter }, 'No he podido guardar el álbum'))) {
    toast(`Álbum inteligente «${name}»`, { description: 'Se rellena solo con lo que cumpla esa búsqueda.' });
  }
}

/** A small, accessible name prompt (window.prompt is not available in Electron). */
function askName(title: string, initial = ''): Promise<string | null> {
  return new Promise((resolve) => {
    const dialog = document.createElement('dialog');
    dialog.setAttribute('aria-label', title);
    dialog.className = 'm-auto w-[min(420px,90vw)] rounded-xl border border-border bg-surface p-6 text-foreground shadow-2xl backdrop:bg-black/60';
    const form = document.createElement('form');
    form.method = 'dialog';
    form.className = 'flex flex-col gap-4';
    const h = document.createElement('h2');
    h.textContent = title;
    h.className = 'font-display text-xl font-semibold tracking-tight';
    const input = document.createElement('input');
    input.value = initial;
    input.setAttribute('aria-label', title);
    input.className = 'h-10 select-text rounded-lg border border-border bg-raised px-3 text-sm';
    const row = document.createElement('div');
    row.className = 'flex justify-end gap-2';
    const cancel = document.createElement('button');
    cancel.type = 'button';
    cancel.textContent = 'Cancelar';
    cancel.className = 'h-10 rounded-lg px-4 text-sm text-muted-foreground hover:bg-raised';
    const ok = document.createElement('button');
    ok.type = 'submit';
    ok.textContent = 'Crear';
    ok.className = 'h-10 rounded-lg bg-accent px-5 text-sm font-medium text-accent-foreground';
    row.append(cancel, ok);
    form.append(h, input, row);
    dialog.append(form);
    document.body.append(dialog);
    let answer: string | null = null;
    form.addEventListener('submit', () => {
      answer = input.value.trim() || null;
    });
    cancel.addEventListener('click', () => dialog.close());
    dialog.addEventListener('close', () => {
      dialog.remove();
      resolve(answer);
    });
    dialog.showModal();
    input.select();
  });
}

function EmptyLibrary({ hasFolders, working, onAddFolder, onImport }: { hasFolders: boolean; working: boolean; onAddFolder: () => void; onImport: () => void }): React.JSX.Element {
  return (
    <div className="grid min-h-0 flex-1 place-items-center" data-testid="library-empty">
      <div className="max-w-[520px] space-y-6 text-center">
        <div className="relative mx-auto grid size-28 place-items-center" aria-hidden="true">
          <span className="absolute inset-0 rounded-[32px] bg-accent/10 blur-xl" />
          <span className="absolute left-1 top-3 h-20 w-16 -rotate-12 rounded-xl border border-border bg-raised" />
          <span className="absolute right-1 top-3 h-20 w-16 rotate-12 rounded-xl border border-border bg-raised" />
          <span className="relative grid h-24 w-20 place-items-center rounded-xl border border-accent/50 bg-surface text-accent-text">
            <Clapperboard className="size-8" />
          </span>
        </div>
        {working ? (
          <>
            <h2 className="font-display text-3xl font-semibold tracking-tight">Mirando tus carpetas…</h2>
            <p className="text-muted-foreground">En un momento verás aquí tus fotos y vídeos.</p>
          </>
        ) : hasFolders ? (
          <>
            <h2 className="font-display text-3xl font-semibold tracking-tight">Aquí no hay nada todavía</h2>
            <p className="text-muted-foreground">Las carpetas que vigilas no tienen fotos ni vídeos. Añade otra o importa desde tu cámara.</p>
          </>
        ) : (
          <>
            <h2 className="font-display text-3xl font-semibold tracking-tight">Tus fotos, siempre a mano</h2>
            <p className="text-muted-foreground">Añade las carpetas donde guardas tus fotos y vídeos. Muninn las recuerda entre película y película, y te deja buscar por lo que se ve, por personas, por lugares y por fechas.</p>
          </>
        )}
        <div className="flex flex-wrap items-center justify-center gap-3">
          <Button variant="primary" size="lg" onClick={onAddFolder}>
            <FolderPlus /> Añadir una carpeta
          </Button>
          <Button variant="outline" size="lg" onClick={onImport}>
            <Camera /> Importar de la cámara
          </Button>
        </div>
      </div>
    </div>
  );
}

function EmptyResults({ filtered, onClear, text }: { filtered: boolean; onClear: () => void; text?: string }): React.JSX.Element {
  return (
    <div className="grid h-full place-items-center rounded-xl border border-dashed border-border" data-testid="library-no-results">
      <div className="max-w-[420px] space-y-3 px-6 text-center">
        <h2 className="font-display text-2xl font-semibold tracking-tight">{filtered ? 'No hay nada con esos filtros' : 'Nada por aquí'}</h2>
        <p className="text-sm text-muted-foreground">{text ? `Prueba con otras palabras, o con un lugar, una fecha o el nombre de alguien.` : 'Cambia los filtros o añade más carpetas.'}</p>
        {filtered ? (
          <Button variant="outline" onClick={onClear}>
            Quitar los filtros
          </Button>
        ) : null}
      </div>
    </div>
  );
}
