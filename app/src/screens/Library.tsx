import { ArrowLeft, Camera, Clapperboard, FolderPlus, Search, Sparkles, X } from 'lucide-react';
import * as React from 'react';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { toast } from 'sonner';
import { Brand } from '@/components/Brand';
import { MemoriesHeader, MemoryRow } from '@/components/MemoryCards';
import { DevicesDialog } from '@/components/library/DevicesDialog';
import { DevicesNotice } from '@/components/library/DevicesNotice';
import { Stars } from '@/components/library/bits';
import { DetailPanel } from '@/components/library/DetailPanel';
import { PhotoGrid } from '@/components/library/PhotoGrid';
import { Sidebar } from '@/components/library/Sidebar';
import { ThemeToggle } from '@/components/ThemeToggle';
import { Select } from '@/components/ui/select';
import { Button } from '@/components/ui/button';
import { Progress } from '@/components/ui/progress';
import { Segmented } from '@/components/ui/segmented';
import { Skeleton } from '@/components/ui/skeleton';
import { baseName } from '@/lib/format';
import { f, t, useT } from '@/lib/i18n';
import {
  EMPTY_SELECTION,
  activeFilterCount,
  asSmartFilter,
  cleanFilter,
  clickSelect,
  keepRows,
  pruneSelection,
  scanLabel,
  shortPlace,
  withRating,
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
import { useDevices, type DevicesScope } from '@/lib/devices';
import { createFilm as stageMemory, useMemories, type Memory } from '@/lib/memories';
import { errorMessage, isCancelled, rpc } from '@/lib/rpc';
import { useSlow } from '@/lib/slow';
import { useThemes } from '@/lib/themes';
import type { Theme } from '@/lib/theme';
import { cn } from '@/lib/utils';
import { runWorking } from '@/lib/working';
import { ModelOffer } from '@/components/ModelOffer';

interface Props {
  theme: Theme;
  toggleTheme: () => void;
  onBack: () => void;
  onImport: () => void;
  /** Starts a new film from a folder of links (the same flow as dropping a folder on the start screen). */
  onNewFilm: (folder: string, count: number, theme?: string | null) => void;
}

/** While the library reads its folders the counts change with every look at them: what is on screen is asked for again no more often than this. */
const SCAN_REFRESH_MS = 4000;
const EMPTY_FACETS: LibFacets = { places: [], tags: [], years: [], people: [], albums: [] };
const SORTS: { value: LibSort; key: 'library.sort.dateDesc' | 'library.sort.dateAsc' | 'library.sort.rating' | 'library.sort.name' }[] = [
  { value: 'date-desc', key: 'library.sort.dateDesc' },
  { value: 'date-asc', key: 'library.sort.dateAsc' },
  { value: 'rating', key: 'library.sort.rating' },
  { value: 'name', key: 'library.sort.name' },
];

export function Library({ theme, toggleTheme, onBack, onImport, onNewFilm }: Props): React.JSX.Element {
  const { t } = useT();
  const [status, setStatus] = useState<LibStatus | null>(null);
  const [facets, setFacets] = useState<LibFacets>(EMPTY_FACETS);
  const [filter, setFilter] = useState<LibFilter>({ sort: 'date-desc' });
  const [typed, setTyped] = useState('');
  const [result, setResult] = useState<LibQueryReply | null>(null);
  /** The filter `result` answers: while it is another one, the grid is waiting. */
  const [answered, setAnswered] = useState<string | null>(null);
  const [selection, setSelection] = useState<SelectionState>(EMPTY_SELECTION);
  const [detail, setDetail] = useState<LibDetail | null>(null);
  const [tick, setTick] = useState(0);
  const [scanning, setScanning] = useState(false);
  const [creating, setCreating] = useState(false);
  const lastCounts = useRef('');
  const lastRefresh = useRef(0);
  /** Stars on their way to the engine: the library is asked again when the last ones are written, so an answer never puts old stars back. */
  const rating = useRef(0);
  const themes = useThemes();
  const memories = useMemories(tick);
  const [memoryBusy, setMemoryBusy] = useState<string | null>(null);
  const [memoriesFolded, setMemoriesFolded] = useState<boolean>(() => readFolded());
  const [devicesOpen, setDevicesOpen] = useState(false);

  const refresh = useCallback(() => setTick((n) => n + 1), []);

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
        // a library with photos on screen is not asked for again with every step of a scan (the first photos and the end are shown at once)
        const soon = s.scan.running && lastCounts.current !== '' && !lastCounts.current.startsWith('0|') && Date.now() - lastRefresh.current < SCAN_REFRESH_MS;
        if (sig !== lastCounts.current && !soon) {
          lastCounts.current = sig;
          lastRefresh.current = Date.now();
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
        // stars on their way: this answer may have the old ones, and the library is asked again when they are written
        if (alive && rating.current === 0) {
          setResult((old) => (old ? { ...r, items: keepRows(old.items, r.items) } : r));
          setAnswered(requestKey);
          setSelection((s) => pruneSelection(s, r.items.map((i) => i.id)));
        }
      })
      .catch((e) => {
        if (!isCancelled(e) && alive) {
          setAnswered(requestKey);
          toast.error(t('library.error.search'), { description: errorMessage(e) });
        }
      });
    return () => {
      alive = false;
      call.cancel();
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [requestKey, tick]);

  const waiting = useSlow(answered !== requestKey);
  const opening = useSlow(status === null);

  const items = useMemo(() => result?.items ?? [], [result]);
  const order = useMemo(() => items.map((i) => i.id), [items]);
  const selectedSet = useMemo(() => new Set(selection.ids), [selection.ids]);
  const selectedRows = useMemo(() => items.filter((i) => selectedSet.has(i.id)), [items, selectedSet]);
  const album = facets.albums.find((a) => a.id === filter.albumId) ?? null;

  // photos of several phones: asked about what is selected, or else about what a filter or an album narrowed the library to (never the whole library)
  const narrowed = album !== null || activeFilterCount(filter) > 0;
  const devicesScope = useMemo<DevicesScope | null>(() => (selection.ids.length > 0 ? { ids: selection.ids } : narrowed ? { filter: request } : null), [selection.ids, narrowed, requestKey]);
  const devices = useDevices(devicesScope, tick);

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
      await runWorking({ title: t('library.working.saving') }, () => rpc(method, params).promise);
      refresh();
      return true;
    } catch (e) {
      toast.error(title, { description: errorMessage(e) });
      return false;
    }
  }, [refresh]);

  /** The stars show at once; the engine writes them meanwhile. */
  const rate = useCallback(async (ids: number[], stars: number): Promise<void> => {
    setResult((r) => (r ? { ...r, items: withRating(r.items, ids, stars) } : r));
    rating.current++;
    try {
      await rpc('library.rate', { ids, rating: stars }).promise;
    } catch (e) {
      toast.error(t('library.error.rate'), { description: errorMessage(e) });
    } finally {
      rating.current--;
      if (rating.current === 0) {
        refresh();
      }
    }
  }, [refresh]);

  const rescan = useCallback((folder?: string) => {
    setScanning(true);
    void rpc<{ added: number; running: boolean }>('library.scan', folder ? { folder } : {}).promise
      .then((r) => {
        if (r.added > 0) {
          toast(t('library.newPhotos', { count: r.added }));
        }
      })
      .catch((e) => !isCancelled(e) && fail(t('library.error.scan'))(e))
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
      const r = await runWorking({ title: t('library.working.addFolder'), detail: baseName(path) }, () => rpc<{ takeout?: { detected: boolean; zips: number } }>('library.addFolder', { path }).promise);
      refresh();
      const takeout = r.takeout;
      if (takeout?.detected) {
        toast(t('library.watching', { name: baseName(path) }), { description: t('library.watching.takeout') });
      } else if (takeout && takeout.zips > 0) {
        toast(t('library.watching', { name: baseName(path) }), { description: t('library.watching.zips') });
      } else {
        toast(t('library.watching', { name: baseName(path) }), { description: t('library.watching.looking') });
      }
      rescan();
    } catch (e) {
      toast.error(t('library.error.addFolder'), { description: errorMessage(e) });
    }
  }, [rescan, refresh, t]);

  const removeFolder = useCallback(async (path: string) => {
    if (await run('library.removeFolder', { path }, t('library.error.removeFolder'))) {
      toast(t('library.unwatched', { name: baseName(path) }), { description: t('library.unwatched.hint') });
      setFilter((f) => ({ ...f, folderId: null }));
    }
  }, [run]);

  const onClickItem = useCallback((id: number, mods: { shift: boolean; toggle: boolean }) => setSelection((s) => clickSelect(s, order, id, mods)), [order]);

  const ids = selection.ids;
  const createFilm = useCallback(async () => {
    if (ids.length === 0) {
      return;
    }
    setCreating(true);
    try {
      const name = album?.name ?? t('library.selectionName', { date: f.date(Date.now(), 'long') });
      const r = await runWorking({ title: t('start.working.photos') }, () => rpc<{ folder: string; count: number; devices?: number; aligned?: boolean }>('library.stage', { ids, name }).promise);
      if (r.aligned) {
        toast(t('devices.auto'), { description: t('devices.auto.hint') });
        devices.reload();
      }
      onNewFilm(r.folder, r.count);
    } catch (e) {
      fail(t('library.error.stage'))(e);
    } finally {
      setCreating(false);
    }
  }, [ids, album, onNewFilm]);

  const createMemory = useCallback(
    async (m: Memory) => {
      setMemoryBusy(m.key);
      try {
        const r = await runWorking({ title: t('start.working.photos') }, () => stageMemory(m.key));
        if (r.aligned) {
          toast(t('devices.auto'), { description: t('devices.auto.hint') });
        }
        onNewFilm(r.folder, r.count, r.theme);
      } catch (e) {
        fail(t('memories.error.create'))(e);
      } finally {
        setMemoryBusy(null);
      }
    },
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [onNewFilm],
  );
  const dismissMemory = useCallback(
    (m: Memory) => {
      void memories.hide(m.key).then(() => toast(t('memories.dismissed'), { description: m.title }));
    },
    [memories],
  );
  const themeNames = useMemo(() => Object.fromEntries(themes.map((th) => [th.id, th.name])), [themes]);
  const toggleMemories = (): void => {
    setMemoriesFolded((v) => {
      writeFolded(!v);
      return !v;
    });
  };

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
          <Button variant="ghost" onClick={onBack} aria-label={t('library.back.label')}>
            <ArrowLeft /> {t('library.back.button')}
          </Button>
          <Brand />
          <h1 className="font-display text-2xl font-semibold tracking-tight">{t('library.title')}</h1>
          {counts && counts.items > 0 ? <span className="text-sm text-muted-foreground tabular">{counts.videos > 0 ? t('library.counts.both', { photos: t('common.photos', { count: counts.photos }), videos: t('common.videos', { count: counts.videos }) }) : t('common.photos', { count: counts.photos })}</span> : null}
          {counts && (counts.motionPhotos ?? 0) > 0 ? (
            <span className="text-sm text-muted-foreground tabular" data-testid="motion-summary">
              {t('library.counts.motion', { count: counts.motionPhotos ?? 0 })}
            </span>
          ) : null}
          {counts && (counts.takeoutDates ?? 0) + (counts.takeoutPlaces ?? 0) > 0 ? (
            <span className="text-sm text-muted-foreground tabular" data-testid="takeout-summary">
              {t('library.takeout.summary', { dates: t('library.takeout.dates', { count: counts.takeoutDates ?? 0 }), places: t('library.takeout.places', { count: counts.takeoutPlaces ?? 0 }) })}
            </span>
          ) : null}
        </div>
        <div className="flex items-center gap-2">
          <Button variant="outline" onClick={onImport}>
            <Camera /> {t('library.importFrom')}
          </Button>
          <ThemeToggle theme={theme} toggle={toggleTheme} />
        </div>
      </header>

      {scanText ? (
        <div className="mx-auto mt-1 flex w-full max-w-[1900px] items-center gap-3 text-sm text-muted-foreground" role="status" aria-live="polite">
          <Progress label={t('library.progress.label')} className="h-1.5 w-40" value={status && status.scan.total > 0 ? status.scan.done / status.scan.total : 0.04} />
          {scanText}
        </div>
      ) : null}

      {status && !status.aiAvailable && !emptyLibrary ? <ModelOffer pack="photos" note={t('library.noAi')} className="mx-auto mt-2 flex w-full max-w-[1900px] flex-wrap items-center justify-between gap-x-4 gap-y-2 rounded-lg bg-raised px-4 py-2" /> : null}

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
            onNewAlbum={(name) => void run('library.albumCreate', { name, kind: 'manual', ids: selection.ids }, t('library.error.createAlbum')).then((ok) => ok && toast(t('library.albumCreated', { name })))}
            onDeleteAlbum={(a) => {
              void run('library.albumDelete', { id: a.id }, t('library.error.deleteAlbum'));
              if (filter.albumId === a.id) {
                patchFilter({ albumId: null });
              }
            }}
            onNamePerson={(id, name) => void run('library.namePerson', { id, name }, t('library.error.saveName')).then((ok) => ok && toast(t('library.personNamed', { name }), { description: t('library.personNamed.hint') }))}
            onHidePerson={(id) => void run('library.hidePerson', { id }, t('library.error.hidePerson'))}
          />
        ) : (
          <SidebarPlaceholder shown={opening} />
        )}

        <main className="flex min-h-0 min-w-0 flex-col gap-3">
          {emptyLibrary ? (
            <EmptyLibrary hasFolders={hasFolders} working={scanning || (status?.scan.running ?? false)} onAddFolder={() => void addFolder()} onImport={onImport} />
          ) : (
            <>
              {memories.items.length > 0 ? (
                <section aria-label={t('memories.list.label')} data-testid="memories-library" className="flex flex-col gap-2">
                  <MemoriesHeader count={memories.items.length} collapsed={memoriesFolded} onToggle={toggleMemories} />
                  {memoriesFolded ? null : <MemoryRow items={memories.items} themeNames={themeNames} busyKey={memoryBusy} layout="wide" compact cardClass="w-[392px]" onCreate={(m) => void createMemory(m)} onDismiss={dismissMemory} />}
                </section>
              ) : null}
              <div className="flex flex-col gap-2" role="search">
              <div className="flex items-center gap-2">
                <div className="relative min-w-0 flex-1">
                  <Search className="pointer-events-none absolute left-3 top-3 size-4 text-muted-foreground" />
                  <input
                    aria-label={t('library.search.label')}
                    placeholder={t('library.search.placeholder')}
                    value={typed}
                    onChange={(e) => setTyped(e.target.value)}
                    className="h-10 w-full select-text rounded-lg border border-border bg-raised pl-10 pr-10 text-sm text-foreground placeholder:text-muted-foreground"
                  />
                  {typed ? (
                    <button type="button" aria-label={t('library.search.clear')} onClick={() => setTyped('')} className="absolute right-1.5 top-1.5 grid size-7 place-items-center rounded-md text-muted-foreground hover:text-foreground">
                      <X className="size-4" />
                    </button>
                  ) : null}
                </div>
                <Segmented
                  label={t('library.kind.label')}
                  value={filter.kind ?? 'all'}
                  onChange={(v) => patchFilter({ kind: v === 'all' ? null : v })}
                  options={[
                    { value: 'all', label: t('library.kind.all') },
                    { value: 'photo', label: t('library.kind.photos') },
                    { value: 'video', label: t('library.kind.videos') },
                  ]}
                />
              </div>
              <div className="grid grid-cols-[1fr_1fr_auto_1fr] items-center gap-2">
                <Select<string>
                  label={t('library.filter.year')}
                  value={filter.years?.[0] !== undefined ? String(filter.years[0]) : 'all'}
                  onChange={(v) => patchFilter({ years: v === 'all' ? [] : [Number(v)] })}
                  options={[{ value: 'all', label: t('library.filter.anyYear') }, ...yearOptions.map((y) => ({ value: String(y), label: String(y) }))]}
                />
                <Select<string>
                  label={t('library.filter.place')}
                  value={filter.place ?? 'all'}
                  onChange={(v) => patchFilter({ place: v === 'all' ? undefined : v })}
                  options={[{ value: 'all', label: t('library.filter.anyPlace') }, ...facets.places.map((p) => ({ value: p.name, label: `${shortPlace(p.name)} (${p.count})` }))]}
                />
                <div className="flex h-10 items-center gap-1 rounded-lg border border-border bg-raised px-2">
                  <span className="pr-1 text-xs text-muted-foreground">{t('library.filter.from')}</span>
                  <Stars value={filter.minRating ?? 0} onChange={(v) => patchFilter({ minRating: v })} size="sm" label={t('library.filter.minStars')} />
                </div>
                <Select<string> label={t('library.filter.order')} value={filter.sort ?? 'date-desc'} onChange={(v) => patchFilter({ sort: v as LibSort })} options={SORTS.map((x) => ({ value: x.value, label: t(x.key) }))} />
              </div>
              </div>

              <div className="flex min-h-9 flex-wrap items-center gap-x-4 gap-y-2 text-sm text-muted-foreground" aria-live="polite">
                <span className="tabular" data-testid="library-count">
                  {result && !waiting ? (selection.ids.length > 0 ? t('library.results.ofTotal', { selected: selection.ids.length, total: t('library.results', { count: result.total }) }) : t('library.results', { count: result.total })) : t('library.results.searching')}
                  {album ? t('library.results.inAlbum', { name: album.name }) : ''}
                </span>
                {result && result.understood.length > 0 ? <span>{t('library.results.understood', { parts: result.understood.join(' · ') })}</span> : null}
                {result && !result.textModel && result.english ? <span>{t('library.results.noTextModel', { text: filter.text ?? '' })}</span> : null}
                {result && result.unindexed > 0 ? <span>{t('library.results.unindexed', { photos: t('common.photos', { count: result.unindexed }) })}</span> : null}
                {devices.list?.multi ? <DevicesNotice devices={devices.list.devices} onOpen={() => setDevicesOpen(true)} /> : null}
                {filterCount > 0 ? (
                  <Button variant="ghost" className="h-8 px-2" onClick={clearFilters}>
                    <X /> {t('library.filter.clear')}
                  </Button>
                ) : null}
                {filterCount > 0 && !album ? (
                  <Button
                    variant="ghost"
                    className="h-8 px-2 text-accent-text"
                    onClick={() => void saveSmart(asSmartFilter(request), filter, run)}
                  >
                    <Sparkles /> {t('library.filter.saveSmart')}
                  </Button>
                ) : null}
              </div>

              <div className="min-h-0 flex-1">
                {result && !waiting && items.length === 0 ? (
                  <EmptyResults filtered={filterCount > 0} onClear={clearFilters} text={filter.text} />
                ) : (
                  <PhotoGrid
                    items={items}
                    selected={selectedSet}
                    resetKey={requestKey.replace(/"sort":"[^"]*"/, '')}
                    loading={waiting}
                    onClickItem={onClickItem}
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
            onRate={(stars) => void rate(ids, stars)}
            onAddTags={(tags) => void run('library.tag', { ids, add: tags }, t('library.error.tag'))}
            onRemoveTag={(tag) => void run('library.tag', { ids, remove: [tag] }, t('library.error.untag'))}
            onNamePerson={(id, name) => void run('library.namePerson', { id, name }, t('library.error.saveName')).then((ok) => ok && toast(t('library.personNamed', { name }), { description: t('library.personNamed.hint') }))}
            onCreateFilm={() => void createFilm()}
            onAddToAlbum={(target) => void addToAlbum(target, ids, run, facets)}
            onRemoveFromAlbum={() => album && void run('library.albumUpdate', { id: album.id, remove: ids }, t('library.error.removeFromAlbum'))}
          />
        ) : null}
      </div>
      {devicesScope && devices.list?.multi ? (
        <DevicesDialog
          open={devicesOpen}
          onOpenChange={setDevicesOpen}
          scope={devicesScope}
          summaries={devices.list.devices}
          onChanged={() => {
            devices.reload();
            refresh();
          }}
        />
      ) : null}
    </div>
  );
}

/** The left column while the library opens: nothing at first, and grey rows where its own will be once it takes long. */
function SidebarPlaceholder({ shown }: { shown: boolean }): React.JSX.Element {
  return (
    <div className="space-y-2 pr-2" aria-hidden="true">
      {shown ? Array.from({ length: 9 }, (_, i) => <Skeleton key={i} className={cn('h-9', i % 3 === 1 && 'mt-6 w-1/2')} />) : null}
    </div>
  );
}

const FOLDED_KEY = 'muninn.memories.folded';

/** The row starts open on a tall window and folded on a short one, until the person chooses. */
function readFolded(): boolean {
  try {
    const saved = window.localStorage.getItem(FOLDED_KEY);
    if (saved === '1' || saved === '0') {
      return saved === '1';
    }
  } catch {
    // no storage: the default below
  }
  return window.innerHeight < 860;
}

function writeFolded(folded: boolean): void {
  try {
    window.localStorage.setItem(FOLDED_KEY, folded ? '1' : '0');
  } catch {
    // the choice is not remembered
  }
}

async function addToAlbum(target: number | 'new', ids: number[], run: (m: Parameters<typeof rpc>[0], p: unknown, title: string) => Promise<boolean>, facets: LibFacets): Promise<void> {
  if (target === 'new') {
    const name = await askName(t('library.album.newName'));
    if (name && (await run('library.albumCreate', { name, kind: 'manual', ids }, t('library.error.createAlbum')))) {
      toast(t('library.albumCreated', { name }), { description: t('library.album.photosInside', { count: ids.length }) });
    }
    return;
  }
  const name = facets.albums.find((a) => a.id === target)?.name ?? t('library.album.fallbackName');
  if (await run('library.albumUpdate', { id: target, add: ids }, t('library.error.addToAlbum'))) {
    toast(t('library.album.added', { name }));
  }
}

async function saveSmart(filter: LibFilter, shown: LibFilter, run: (m: Parameters<typeof rpc>[0], p: unknown, title: string) => Promise<boolean>): Promise<void> {
  const suggestion = shown.text?.trim() || t('library.smart.defaultName');
  const name = await askName(t('library.smart.nameTitle'), suggestion);
  if (name && (await run('library.albumCreate', { name, kind: 'smart', filter }, t('library.error.saveAlbum')))) {
    toast(t('library.smart.created', { name }), { description: t('library.smart.hint') });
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
    cancel.textContent = t('common.cancel');
    cancel.className = 'h-10 rounded-lg px-4 text-sm text-muted-foreground hover:bg-raised';
    const ok = document.createElement('button');
    ok.type = 'submit';
    ok.textContent = t('library.album.create');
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
  const { t } = useT();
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
            <h2 className="font-display text-3xl font-semibold tracking-tight">{t('library.empty.working.title')}</h2>
            <p className="text-muted-foreground">{t('library.empty.working.body')}</p>
          </>
        ) : hasFolders ? (
          <>
            <h2 className="font-display text-3xl font-semibold tracking-tight">{t('library.empty.noFiles.title')}</h2>
            <p className="text-muted-foreground">{t('library.empty.noFiles.body')}</p>
          </>
        ) : (
          <>
            <h2 className="font-display text-3xl font-semibold tracking-tight">{t('library.empty.none.title')}</h2>
            <p className="text-muted-foreground">{t('library.empty.none.body')}</p>
          </>
        )}
        <div className="flex flex-wrap items-center justify-center gap-3">
          <Button variant="primary" size="lg" onClick={onAddFolder}>
            <FolderPlus /> {t('library.empty.addFolder')}
          </Button>
          <Button variant="outline" size="lg" onClick={onImport}>
            <Camera /> {t('library.empty.importCamera')}
          </Button>
        </div>
      </div>
    </div>
  );
}

function EmptyResults({ filtered, onClear, text }: { filtered: boolean; onClear: () => void; text?: string }): React.JSX.Element {
  const { t } = useT();
  return (
    <div className="grid h-full place-items-center rounded-xl border border-dashed border-border" data-testid="library-no-results">
      <div className="max-w-[420px] space-y-3 px-6 text-center">
        <h2 className="font-display text-2xl font-semibold tracking-tight">{filtered ? t('library.noResults.filtered') : t('library.noResults.plain')}</h2>
        <p className="text-sm text-muted-foreground">{text ? t('library.noResults.tryText') : t('library.noResults.changeFilters')}</p>
        {filtered ? (
          <Button variant="outline" onClick={onClear}>
            {t('library.noResults.clear')}
          </Button>
        ) : null}
      </div>
    </div>
  );
}
