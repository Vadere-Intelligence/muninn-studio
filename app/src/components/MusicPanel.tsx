import { Check, GripVertical, TriangleAlert, Music2, Pause, Play, Plus, VolumeX, X } from 'lucide-react';
import * as React from 'react';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Button } from '@/components/ui/button';
import { useSlow } from '@/components/ui/loading';
import { Segmented } from '@/components/ui/segmented';
import { Spinner } from '@/components/ui/spinner';
import { Tip } from '@/components/ui/tooltip';
import { friendlyError } from '@/lib/errors';
import { fileUrl, rpc } from '@/lib/rpc';
import { baseName, clock, songTitle } from '@/lib/format';
import { tDynamic, useT } from '@/lib/i18n';
import { SuggestedSongs } from '@/components/SuggestedSongs';
import type { MatchSong, MatchState } from '@/lib/musicMatch';
import { moodForTheme, proposeSongs, type LibrarySong, type Mood } from '@/lib/startMusic';
import type { SongInfo } from '@/lib/types';
import { cn } from '@/lib/utils';

/** Where the music comes from: Muninn's own library, the person's files, or nothing at all. */
export type MusicMode = 'muninn' | 'mine' | 'none';

export interface MusicLibrary {
  installed: boolean;
  items: LibrarySong[];
  categories: { id: string; labelEs: string; count: number }[];
}

/** Muninn's own music (`library.list`), asked of the server once. Null until it answers. */
export function useMusicLibrary(): MusicLibrary | null {
  const [library, setLibrary] = useState<MusicLibrary | null>(null);
  useEffect(() => {
    let alive = true;
    let timer: number | undefined;
    // A busy machine can make the first call fail: ask again a few times before deciding the library is not there.
    const load = (attempt: number): void => {
      rpc<MusicLibrary>('library.list', { kind: 'music' })
        .promise.then((r) => alive && setLibrary(r))
        .catch(() => {
          if (!alive) {
            return;
          }
          if (attempt >= 3) {
            setLibrary({ installed: false, items: [], categories: [] });
          } else {
            timer = window.setTimeout(() => load(attempt + 1), 1500);
          }
        });
    };
    load(0);
    return () => {
      alive = false;
      window.clearTimeout(timer);
    };
  }, []);
  return library;
}

interface Props {
  mode: MusicMode;
  onModeChange: (mode: MusicMode) => void;
  library: MusicLibrary | null;
  songs: string[];
  setSongs: React.Dispatch<React.SetStateAction<string[]>>;
  info: Record<string, SongInfo>;
  /** Library songs by the file they were added with (their title and author are known without reading the file). */
  fromLibrary: Record<string, LibrarySong>;
  onAddLibrary: (items: LibrarySong[]) => Promise<void>;
  themeId: string | null;
  themeName: string | null;
  musicSeconds: number;
  dropActive: boolean;
  onPickOwn: () => void;
  /** What `music.suggest` found for the photos (idle when nothing was asked). */
  match?: MatchState;
  /** Adds a suggested song (library songs by id, the person's own by file). */
  onAddMatch?: (song: MatchSong) => Promise<void>;
  /** «Elegir por mí»: adds the playlist Muninn would choose. */
  onPickForMe?: () => Promise<void>;
  /** A line about what the film will do with this music (and the way out), under the songs. */
  note?: React.ReactNode;
}

/** «Música alegre» -> «Alegre»: the mood of a library category, in the active language. */
function moodName(id: string, labelEs: string): string {
  const short = labelEs.replace(/^Música\s+/i, '');
  return tDynamic(`music.mood.long.${id}`, short.charAt(0).toUpperCase() + short.slice(1));
}

/** Short names for the chips, so all of them fit in the panel. */
function chipName(id: string, labelEs: string): string {
  return tDynamic(`music.mood.chip.${id}`, moodName(id, labelEs));
}

export function MusicPanel({ mode, onModeChange, library, songs, setSongs, info, fromLibrary, onAddLibrary, themeId, themeName, musicSeconds, dropActive, onPickOwn, match, onAddMatch, onPickForMe, note }: Props): React.JSX.Element {
  const { t } = useT();
  const hasLibrary = library?.installed === true && library.items.length > 0;
  const options: { value: MusicMode; label: string }[] = [
    ...(hasLibrary ? [{ value: 'muninn' as const, label: t('music.panel.muninn') }] : []),
    { value: 'mine', label: t('music.panel.mine') },
    { value: 'none', label: t('music.panel.none') },
  ];
  return (
    <section aria-label={t('music.panel.aria')} data-drop-zone="songs" data-testid="music-panel" className={cn('flex min-h-0 flex-col gap-3 rounded-xl border bg-surface p-4 transition-colors', dropActive ? 'border-accent bg-accent/10' : 'border-border')}>
      <Segmented label={t('music.panel.sourceLabel')} value={mode} onChange={onModeChange} options={options} fill />
      {mode === 'muninn' && library ? (
        <LibraryList library={library} songs={songs} setSongs={setSongs} fromLibrary={fromLibrary} onAddLibrary={onAddLibrary} themeId={themeId} themeName={themeName} musicSeconds={musicSeconds} match={match} onAddMatch={onAddMatch} onPickForMe={onPickForMe} />
      ) : null}
      {mode === 'mine' ? <OwnList songs={songs} setSongs={setSongs} info={info} fromLibrary={fromLibrary} musicSeconds={musicSeconds} onPickOwn={onPickOwn} /> : null}
      {mode !== 'none' ? note : null}
      {mode === 'none' ? (
        <div className="grid min-h-[132px] flex-1 place-items-center rounded-lg border border-dashed border-border text-center">
          <span className="flex flex-col items-center gap-2 px-6">
            <span className="grid size-10 place-items-center rounded-full bg-raised text-muted-foreground">
              <VolumeX className="size-5" />
            </span>
            <span className="font-medium">{t('music.panel.noneTitle')}</span>
            <span className="text-sm text-muted-foreground">{t('music.panel.noneHint')}</span>
          </span>
        </div>
      ) : null}
    </section>
  );
}

function Summary({ songs, musicSeconds, hint }: { songs: string[]; musicSeconds: number; hint?: string }): React.JSX.Element | null {
  const { t } = useT();
  if (songs.length === 0) {
    return null;
  }
  const count = t('common.songs', { count: songs.length });
  const line = musicSeconds > 0 ? t('music.panel.summaryTimed', { songs: count, duration: clock(musicSeconds) }) : t('music.panel.summaryPlain', { songs: count });
  return <p className="text-xs text-muted-foreground">{hint ? `${line} ${hint}` : line}</p>;
}

function LibraryList({
  library,
  songs,
  setSongs,
  fromLibrary,
  onAddLibrary,
  themeId,
  themeName,
  musicSeconds,
  match,
  onAddMatch,
  onPickForMe,
}: Pick<Props, 'songs' | 'setSongs' | 'fromLibrary' | 'onAddLibrary' | 'themeId' | 'themeName' | 'musicSeconds' | 'match' | 'onAddMatch' | 'onPickForMe'> & { library: MusicLibrary }): React.JSX.Element {
  const { t, locale } = useT();
  const suggested: Mood | null = moodForTheme(themeId);
  const [picked, setPicked] = useState<{ theme: string | null; mood: string | null } | null>(null);
  // The mood follows the style until the person picks one by hand.
  const mood = picked && picked.theme === themeId ? picked.mood : suggested;
  // Songs keep their original title in every language (see `libraryTitles`), so they are listed in its order.
  const shown = useMemo(() => (mood ? library.items.filter((i) => i.category === mood) : library.items).slice().sort((a, b) => a.title.localeCompare(b.title, locale)), [library.items, mood, locale]);
  const proposal = useMemo(() => (suggested ? proposeSongs(library.items, suggested) : []), [library.items, suggested]);
  const [playing, setPlaying] = useState<string | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const slow = useSlow(busy !== null);
  const [starting, setStarting] = useState<string | null>(null);
  const startingSlow = useSlow(starting !== null);
  const [problem, setProblem] = useState<string | null>(null);
  const audio = useRef<HTMLAudioElement | null>(null);

  useEffect(
    () => () => {
      audio.current?.pause();
    },
    [],
  );

  const fileOf = useCallback((item: LibrarySong): string | null => Object.keys(fromLibrary).find((f) => fromLibrary[f]?.id === item.id && songs.includes(f)) ?? null, [fromLibrary, songs]);

  const preview = async (item: LibrarySong): Promise<void> => {
    if (playing === item.id) {
      audio.current?.pause();
      setPlaying(null);
      return;
    }
    audio.current?.pause();
    setProblem(null);
    setStarting(item.id);
    try {
      const { path } = await rpc<{ path: string }>('library.preview', { id: item.id }).promise;
      const el = (audio.current ??= new Audio());
      el.src = fileUrl(path);
      el.onended = () => setPlaying(null);
      await el.play();
      setPlaying(item.id);
    } catch (e) {
      setPlaying(null);
      setProblem(t('music.panel.playFailed', { detail: friendlyError(e) }));
    } finally {
      setStarting(null);
    }
  };

  const toggle = async (item: LibrarySong): Promise<void> => {
    const file = fileOf(item);
    if (file) {
      setSongs((prev) => prev.filter((s) => s !== file));
      return;
    }
    setBusy(item.id);
    try {
      await onAddLibrary([item]);
    } catch {
      setProblem(t('music.panel.addOneFailed'));
    } finally {
      setBusy(null);
    }
  };

  const useProposal = async (): Promise<void> => {
    setBusy('proposal');
    try {
      await onAddLibrary(proposal.filter((p) => fileOf(p) === null));
    } catch {
      setProblem(t('music.panel.addManyFailed'));
    } finally {
      setBusy(null);
    }
  };

  const takenIds = useMemo(() => new Set(library.items.filter((i) => fileOf(i) !== null).map((i) => i.id)), [library.items, fileOf]);
  const showMatch = match !== undefined && match.status !== 'idle' && onAddMatch !== undefined;
  // With a match for the photos, the fixed proposal by style steps aside.
  const proposalPending = !showMatch && proposal.length > 0 && proposal.some((p) => fileOf(p) === null) && songs.length === 0;
  const chips: { id: string | null; label: string }[] = [{ id: null, label: t('music.panel.all') }, ...library.categories.map((c) => ({ id: c.id, label: chipName(c.id, c.labelEs) }))];

  return (
    <>
      <div role="group" aria-label={t('music.panel.moodGroup')} className="flex shrink-0 flex-wrap gap-1.5">
        {chips.map((c) => (
          <button
            key={c.id ?? 'all'}
            type="button"
            aria-pressed={mood === c.id}
            onClick={() => setPicked({ theme: themeId, mood: c.id })}
            className={cn(
              'h-8 shrink-0 rounded-lg px-3 text-sm font-medium transition-colors focus-visible:outline-2 focus-visible:outline-accent',
              mood === c.id ? 'bg-accent text-accent-foreground' : 'bg-raised text-muted-foreground hover:text-foreground',
            )}
          >
            {c.label}
          </button>
        ))}
      </div>
      {proposalPending ? (
        <div className="flex shrink-0 items-center justify-between gap-3 text-sm">
          <span className="min-w-0 truncate text-muted-foreground">{themeName ? t('music.panel.proposalTheme', { theme: themeName, count: proposal.length }) : t('music.panel.proposalDefault')}</span>
          <Button variant="outline" className="h-8 shrink-0 px-3" disabled={busy !== null} onClick={() => void useProposal()}>
            {t('music.panel.useProposal')}
          </Button>
        </div>
      ) : null}
      <div className="-mr-2 flex min-h-[96px] flex-1 flex-col gap-3 overflow-y-auto pr-2">
        {showMatch ? <SuggestedSongs state={match} taken={takenIds} onAdd={onAddMatch} onPickForMe={onPickForMe} /> : null}
        <ul className="flex flex-col gap-1.5" aria-label={t('music.panel.libraryList')}>
          {shown.map((item) => {
          const added = fileOf(item) !== null;
          const title = item.title;
          return (
            <li key={item.id} className="flex h-12 shrink-0 items-center gap-2 rounded-lg bg-raised pl-1.5 pr-2">
              <Tip label={playing === item.id ? t('music.panel.stop') : t('music.panel.listen')}>
                <Button variant="ghost" size="icon" className="size-8" aria-label={t(playing === item.id ? 'music.panel.stopTitle' : 'music.panel.listenTitle', { title })} onClick={() => void preview(item)}>
                  {starting === item.id && startingSlow ? <Spinner /> : playing === item.id ? <Pause /> : <Play />}
                </Button>
              </Tip>
              <span className="min-w-0 flex-1" title={`${title} · ${item.author}`}>
                <span className="block truncate text-sm font-medium">{title}</span>
                <span className="block truncate text-xs text-muted-foreground">
                  {moodName(item.category, item.categoryEs)} · {clock(item.duration)}
                </span>
              </span>
              <Button
                variant={added ? 'secondary' : 'outline'}
                className="h-8 shrink-0 px-3"
                aria-pressed={added}
                aria-label={added ? t('music.panel.removeTitle', { title }) : t('music.panel.addTitle', { title })}
                disabled={busy !== null}
                onClick={() => void toggle(item)}
              >
                {added ? (
                  <>
                    {slow && busy === item.id ? <Spinner /> : <Check />} {t('music.panel.added')}
                  </>
                ) : (
                  <>
                    {slow && busy === item.id ? <Spinner /> : <Plus />} {t('music.panel.add')}
                  </>
                )}
              </Button>
            </li>
          );
        })}
        </ul>
      </div>
      {problem ? (
        <p role="alert" className="text-xs text-destructive">
          {problem}
        </p>
      ) : null}
      {songs.length === 0 && showMatch ? <p className="text-xs text-muted-foreground">{t('music.panel.noPick')}</p> : null}
      <Summary songs={songs} musicSeconds={musicSeconds} hint={songs.length > 1 ? t('music.panel.orderHint') : undefined} />
    </>
  );
}

function OwnList({ songs, setSongs, info, fromLibrary, musicSeconds, onPickOwn }: Pick<Props, 'songs' | 'setSongs' | 'info' | 'fromLibrary' | 'musicSeconds' | 'onPickOwn'>): React.JSX.Element {
  const { t } = useT();
  const [dragFrom, setDragFrom] = useState<number | null>(null);
  const [dragOver, setDragOver] = useState<number | null>(null);
  const moveSong = (from: number, to: number): void => {
    setSongs((prev) => {
      if (from === to || to < 0 || to >= prev.length) {
        return prev;
      }
      const next = [...prev];
      const [item] = next.splice(from, 1);
      next.splice(to, 0, item as string);
      return next;
    });
  };
  if (songs.length === 0) {
    return (
      <button
        type="button"
        onClick={onPickOwn}
        className="grid min-h-[132px] flex-1 place-items-center rounded-lg border border-dashed border-border text-center transition-colors hover:border-accent hover:bg-accent/5 focus-visible:outline-2 focus-visible:outline-accent"
      >
        <span className="flex flex-col items-center gap-2 px-6">
          <span className="grid size-10 place-items-center rounded-full bg-raised text-accent-text">
            <Music2 className="size-5" />
          </span>
          <span className="font-medium">{t('music.panel.dragHere')}</span>
          <span className="text-sm text-muted-foreground">{t('music.panel.dragHint')}</span>
        </span>
      </button>
    );
  }
  return (
    <>
      <ul className="-mr-2 flex min-h-[96px] flex-1 flex-col gap-1.5 overflow-y-auto pr-2" aria-label={t('music.panel.ownList')}>
        {songs.map((s, i) => {
          const known = fromLibrary[s];
          const title = known ? known.title : (info[s]?.title ?? songTitle(s));
          const subtitle = known ? known.author : (info[s]?.artist ?? '');
          const length = info[s]?.duration ?? known?.duration;
          const problem = info[s]?.error ?? null;
          return (
            <li
              key={s}
              draggable
              onDragStart={(e) => {
                e.dataTransfer.setData('application/x-muninn-song', String(i));
                e.dataTransfer.effectAllowed = 'move';
                setDragFrom(i);
              }}
              onDragOver={(e) => {
                if (dragFrom !== null) {
                  e.preventDefault();
                  setDragOver(i);
                }
              }}
              onDrop={(e) => {
                if (dragFrom !== null) {
                  e.preventDefault();
                  moveSong(dragFrom, i);
                }
                setDragFrom(null);
                setDragOver(null);
              }}
              onDragEnd={() => {
                setDragFrom(null);
                setDragOver(null);
              }}
              className={cn(
                'group flex h-12 shrink-0 items-center gap-2 rounded-lg bg-raised pl-2 pr-1 transition-[box-shadow,opacity]',
                dragOver === i && dragFrom !== i && 'shadow-[0_-2px_0_0_var(--accent)]',
                dragFrom === i && 'opacity-40',
              )}
            >
              <GripVertical className="size-4 shrink-0 cursor-grab text-muted-foreground" aria-hidden="true" />
              <span className="min-w-0 flex-1" title={baseName(s)}>
                <span className="block truncate text-sm font-medium">{title}</span>
                {problem ? (
                  <span className="flex items-center gap-1 truncate text-xs text-destructive" title={problem}>
                    <TriangleAlert className="size-3.5 shrink-0" aria-hidden="true" /> <span className="truncate">{problem}</span>
                  </span>
                ) : length ? (
                  <span className="block truncate text-xs text-muted-foreground">
                    {subtitle ? `${subtitle} · ` : ''}
                    {clock(length)}
                  </span>
                ) : null}
              </span>
              <Tip label={t('music.panel.remove')}>
                <Button variant="ghost" size="icon" className="size-8" onClick={() => setSongs((p) => p.filter((x) => x !== s))} aria-label={t('music.panel.removeTitle', { title })}>
                  <X />
                </Button>
              </Tip>
            </li>
          );
        })}
      </ul>
      <div className="flex shrink-0 items-center justify-between gap-3">
        <Summary songs={songs} musicSeconds={musicSeconds} hint={songs.length > 1 ? t('music.panel.reorderHint') : undefined} />
        <Button variant="ghost" className="h-8 shrink-0 px-3" onClick={onPickOwn}>
          <Plus /> {t('music.panel.addMore')}
        </Button>
      </div>
    </>
  );
}
