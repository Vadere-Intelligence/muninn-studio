import { ArrowLeft, ArrowRight, Camera, FolderOpen, Images, Library, PenLine, SlidersHorizontal, Sparkles } from 'lucide-react';
import * as React from 'react';
import { toast } from 'sonner';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Brand } from '@/components/Brand';
import { MemoriesHeader, MemoriesHint, MemoryCard, MemoryRow } from '@/components/MemoryCards';
import { LeftOutLines } from '@/components/LeftOutSongs';
import { MusicPanel, useMusicLibrary, type MusicMode } from '@/components/MusicPanel';
import { playlistLibrarySongs, useMusicSuggest, type MatchSong, type MusicSuggestReply } from '@/lib/musicMatch';
import { ContinueCard } from '@/components/RecentProjects';
import { DEFAULT_SETTINGS, SettingsPanel, type Settings } from '@/components/SettingsPanel';
import { ThemePicker } from '@/components/ThemePicker';
import { ThemeToggle } from '@/components/ThemeToggle';
import { QueueButton } from '@/components/QueuePanel';
import { Button } from '@/components/ui/button';
import { Skeleton } from '@/components/ui/skeleton';
import { Switch } from '@/components/ui/switch';
import { Popover, PopoverCloseButton, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { Tip } from '@/components/ui/tooltip';
import { baseName, songTitle } from '@/lib/format';
import { t, useT } from '@/lib/i18n';
import { dataLabel } from '@/lib/dataLabels';
import { useJobsGlance } from '@/lib/jobs';
import { useSlow } from '@/lib/slow';
import { runWorking } from '@/lib/working';
import { listFolder, runPool, spread, thumbnail, type FolderListing } from '@/lib/media';
import { createFilm as stageMemory, themeFor, useMemories, type Memory } from '@/lib/memories';
import { errorMessage, fileUrl, rpc } from '@/lib/rpc';
import type { Theme } from '@/lib/theme';
import { estimateFilmSeconds, moodForTheme, musicCut, proposeSongs, type LibrarySong } from '@/lib/startMusic';
import { useThemes } from '@/lib/themes';
import type { BlankProjectRequest, NewProjectRequest, SongInfo } from '@/lib/types';
import { blankHintKey, blankRequest } from '@/lib/blank';
import { droppedPaths, overSongsZone, sortDrop, startDropTarget } from '@/lib/drop';
import { cn } from '@/lib/utils';
import type { RecentProject } from '@shared/api';

interface Props {
  theme: Theme;
  toggleTheme: () => void;
  recent: RecentProject[];
  onCreate: (request: NewProjectRequest) => void;
  /** «Empezar desde cero»: a film made by hand, with no style and no automatic editing (the folder and songs chosen, if any, go in as they are). */
  onCreateBlank: (request: BlankProjectRequest) => void;
  onOpen: (path: string) => void;
  onForgetRecent: (path: string) => void;
  /** A folder chosen elsewhere (the library's «Nueva película»): it starts as if it had been dropped here. */
  prefillFolder?: string | null;
  /** Songs chosen before (the analysis was cancelled): they come back with the folder. */
  prefillSongs?: string[];
  /** The theme a suggestion of «Recuerdos» chose: it starts selected and can be changed here. */
  prefillTheme?: string | null;
  onLibrary: () => void;
  onImport: () => void;
  /** «+ Sección»: what is chosen here is one more part of this film, not a film of its own. */
  section?: { name: string; onBack: () => void } | null;
}

type DropTarget = 'folder' | 'songs' | null;

function useMosaic(folder: string | null): { listing: FolderListing | null; thumbs: (string | null | undefined)[] } {
  const [listing, setListing] = useState<FolderListing | null>(null);
  const [thumbs, setThumbs] = useState<(string | null | undefined)[]>([]);
  useEffect(() => {
    setListing(null);
    setThumbs([]);
    if (!folder) {
      return;
    }
    let cancelled = false;
    void listFolder(folder)
      .then(async (l) => {
        if (cancelled) {
          return;
        }
        setListing(l);
        const picks = spread([...l.photos, ...l.videos.slice(0, 2)], 9);
        const out: (string | null | undefined)[] = [];
        await runPool(
          picks,
          3,
          async (p, i) => {
            // null: a picture that cannot be made leaves its place empty, not waiting for ever
            const thumb = await thumbnail(p, 480).catch(() => null);
            if (!cancelled) {
              // each picture in its own place: one that arrives earlier never moves the others
              out[i] = thumb;
              setThumbs(Array.from(out));
            }
          },
          () => cancelled,
        );
      })
      .catch(() => undefined);
    return () => {
      cancelled = true;
    };
  }, [folder]);
  return { listing, thumbs };
}

export function Start({ theme, toggleTheme, recent, onCreate, onCreateBlank, onOpen, onForgetRecent, prefillFolder = null, prefillSongs, prefillTheme = null, onLibrary, onImport, section = null }: Props): React.JSX.Element {
  const { t } = useT();
  const [folder, setFolder] = useState<string | null>(prefillFolder);
  const [songs, setSongs] = useState<string[]>(prefillSongs ?? []);
  const { setCleanOpen, total: queuedJobs } = useJobsGlance();
  const [settings, setSettings] = useState<Settings>({ ...DEFAULT_SETTINGS, theme: prefillTheme });
  const themes = useThemes();
  const memories = useMemories(0);
  const [memoryBusy, setMemoryBusy] = useState<string | null>(null);
  const [memoriesOpen, setMemoriesOpen] = useState(false);
  const [settingsOpen, setSettingsOpen] = useState(false);
  const [libraryItems, setLibraryItems] = useState<number | null>(null);
  useEffect(() => {
    let alive = true;
    void rpc<{ counts: { items: number } }>('library.status', {})
      .promise.then((s) => alive && setLibraryItems(s.counts.items))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, []);
  const themeNames = useMemo(() => Object.fromEntries(themes.map((th) => [th.id, th.name])), [themes]);
  const [dropTarget, setDropTarget] = useState<DropTarget>(null);
  const [musicMode, setMusicMode] = useState<MusicMode | null>(null);
  const [fillMusic, setFillMusic] = useState(false);
  const [fromLibrary, setFromLibrary] = useState<Record<string, LibrarySong>>({});
  const library = useMusicLibrary();
  const dragDepth = useRef(0);
  const { listing, thumbs } = useMosaic(folder);
  const [info, setInfo] = useState<Record<string, SongInfo>>({});
  useEffect(() => {
    const missingFiles = songs.filter((s) => !info[s]);
    if (missingFiles.length === 0) {
      return;
    }
    let alive = true;
    rpc<{ songs: SongInfo[] }>('media.songs', { files: missingFiles })
      .promise.then((r) => alive && setInfo((prev) => ({ ...prev, ...Object.fromEntries(r.songs.map((x) => [x.file, x])) })))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [songs, info]);
  const musicSeconds = songs.reduce((sum, s) => sum + (info[s]?.duration ?? 0), 0);
  // Until the person chooses, Muninn's own music is the first offer when it is installed.
  const slowMusic = useSlow(library === null);
  const mode: MusicMode | null = musicMode ?? (library === null ? null : library.installed && library.items.length > 0 ? 'muninn' : 'mine');

  const addLibrarySongs = useCallback(async (items: LibrarySong[]): Promise<void> => {
    for (const item of items) {
      const used = await rpc<{ file: string }>('library.use', { id: item.id }).promise;
      setFromLibrary((prev) => ({ ...prev, [used.file]: item }));
      setInfo((prev) => ({ ...prev, [used.file]: { file: used.file, title: item.title, artist: item.author, duration: item.duration } }));
      setSongs((prev) => (prev.includes(used.file) ? prev : [...prev, used.file]));
    }
  }, []);

  const addSongs = useCallback((paths: string[]) => {
    setSongs((prev) => [...prev, ...paths.filter((p) => !prev.includes(p))]);
  }, []);

  const chooseFolder = useCallback(async () => {
    const p = await window.muninn.pickFolder();
    if (p) {
      setFolder(p);
    }
  }, []);
  const chooseSongs = useCallback(async () => {
    const picked = await window.muninn.pickSongs();
    if (picked.length > 0) {
      addSongs(picked);
      setMusicMode('mine');
    }
  }, [addSongs]);

  const handleDrop = useCallback(
    async (event: React.DragEvent) => {
      event.preventDefault();
      dragDepth.current = 0;
      setDropTarget(null);
      if (event.dataTransfer.types.includes('application/x-muninn-song')) {
        return;
      }
      const onSongs = overSongsZone(event.target);
      const { paths, mimes } = droppedPaths(event.dataTransfer.files, (f) => window.muninn.pathForFile(f));
      if (paths.length === 0) {
        return;
      }
      const dropped = sortDrop(await window.muninn.classify(paths), mimes);
      const { audio, media } = dropped;
      if (audio.length > 0) {
        addSongs(audio);
        setMusicMode('mine');
      }
      if (dropped.folder) {
        setFolder(dropped.folder);
      } else if (dropped.project && audio.length === 0) {
        onOpen(dropped.project);
      } else if (media.length > 0 && audio.length === 0 && onSongs) {
        // Photos on the music panel: say where they go instead of taking them for songs.
        toast(t('start.drop.notSongsTitle', { count: media.length }), { description: t('start.drop.notSongsHint') });
      } else if (media.length > 0) {
        // A film starts from a folder: loose photos are not lost without a word.
        toast(t('start.drop.looseTitle', { count: media.length }), { description: t('start.drop.looseHint') });
      } else if (audio.length === 0 && dropped.other.length > 0) {
        toast(t('start.drop.unknownTitle', { count: dropped.other.length }), { description: t('start.drop.unknownHint') });
      }
    },
    [addSongs, onOpen],
  );

  const onDragOver = (event: React.DragEvent): void => {
    if (event.dataTransfer.types.includes('application/x-muninn-song')) {
      return;
    }
    event.preventDefault();
    const types = Array.from(event.dataTransfer.items)
      .filter((i) => i.kind === 'file')
      .map((i) => i.type);
    setDropTarget(startDropTarget(event.target, types));
  };

  const mediaCount = listing ? listing.photos.length + listing.videos.length : null;
  const emptyFolder = folder !== null && mediaCount === 0;
  const chosenSongs = mode === 'none' ? [] : songs;
  const needsMusic = mode !== 'none' && songs.length === 0 && !(mode === 'muninn' && library?.installed === true && library.items.length > 0);
  const unusable = mode === 'none' ? [] : songs.filter((x) => info[x]?.error);
  const ready = folder !== null && !emptyFolder && !needsMusic && unusable.length === 0;
  const missing =
    folder === null
      ? t('start.missing.chooseFolder')
      : emptyFolder
        ? t('start.missing.emptyFolder')
        : needsMusic
          ? t('start.missing.needsMusic')
          : unusable.length > 0
            ? t('start.missing.unusableSong')
            : '';
  const chosenTheme = themes.find((th) => th.id === settings.theme) ?? null;
  const photoSeconds = typeof settings.photoSeconds === 'number' ? settings.photoSeconds : null;
  // Music longer than the pictures need: the film ends with them and some music is cut. Said where the songs are chosen, with the way out.
  const cut =
    listing && mediaCount && chosenSongs.length > 0
      ? musicCut({
          photos: listing.photos.length,
          videos: listing.videos.length,
          style: chosenTheme?.style ?? settings.style,
          photoSeconds,
          intro: settings.intro,
          songs: chosenSongs.map((s) => ({ title: fromLibrary[s]?.title ?? info[s]?.title ?? songTitle(s), seconds: info[s]?.duration ?? null })),
        })
      : null;
  const filling = fillMusic && cut !== null;
  const estimate =
    listing && mediaCount
      ? filling
        ? musicSeconds
        : estimateFilmSeconds({
            photos: listing.photos.length,
            videos: listing.videos.length,
            style: chosenTheme?.style ?? settings.style,
            photoSeconds,
            musicSeconds: mode === 'none' ? 0 : musicSeconds,
            intro: settings.intro,
          })
      : null;

  const approximateLength = (seconds: number): string => {
    if (seconds < 45) {
      return t('start.length.underMinute');
    }
    const minutes = Math.max(1, Math.round(seconds / 60));
    return minutes === 1 ? t('start.length.oneMinute') : t('start.length.minutes', { count: minutes });
  };

  const hasLibrary = library?.installed === true && library.items.length > 0;
  const matchStyle = chosenTheme?.style ?? settings.style;
  const match = useMusicSuggest({ folder }, matchStyle, mode === 'muninn' && hasLibrary && folder !== null && !emptyFolder);
  const takenLibraryIds = new Set(Object.entries(fromLibrary).filter(([file]) => songs.includes(file)).map(([, item]) => item.id));

  const addMatchSong = useCallback(
    async (song: MatchSong): Promise<void> => {
      const item = song.source === 'library' ? library?.items.find((i) => i.id === song.id) : undefined;
      if (item) {
        await addLibrarySongs([item]);
      } else if (song.file) {
        addSongs([song.file]);
      }
    },
    [library, addLibrarySongs, addSongs],
  );
  const pickForMe = useCallback(async (): Promise<void> => {
    if (match.status !== 'ready' || !library) {
      return;
    }
    await addLibrarySongs(playlistLibrarySongs(match.reply, library.items).filter((i) => !takenLibraryIds.has(i.id)));
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [match, library, addLibrarySongs, songs, fromLibrary]);

  // «Música de Muninn» with nothing chosen: the songs that fit the photos (never when the person picked any).
  const [creating, setCreating] = useState(false);
  const autoSongs = async (): Promise<string[]> => {
    if (!library) {
      return [];
    }
    let reply: MusicSuggestReply | null = match.status === 'ready' ? match.reply : null;
    if (!reply && folder) {
      try {
        reply = await rpc<MusicSuggestReply>('music.suggest', { folder, style: matchStyle, count: 5 }).promise;
      } catch {
        reply = null;
      }
    }
    const chosen = reply?.available ? playlistLibrarySongs(reply, library.items) : proposeSongs(library.items, moodForTheme(settings.theme) ?? 'music-calm');
    const files: string[] = [];
    for (const item of chosen) {
      const used = await rpc<{ file: string }>('library.use', { id: item.id }).promise;
      files.push(used.file);
    }
    return files;
  };

  /** «Crear película» of a suggestion: its photos become the folder of this film and its theme starts selected; music and the rest stay as they are. */
  const startFromMemory = async (m: Memory): Promise<void> => {
    setMemoryBusy(m.key);
    try {
      const r = await runWorking({ title: t('start.working.photos') }, () => stageMemory(m.key));
      setFolder(r.folder);
      // a theme this build does not know is left out: the picker keeps its default
      setSettings((s) => ({ ...s, theme: themes.length > 0 ? themeFor({ theme: r.theme }, themes) : r.theme }));
      toast(t('memories.ready', { title: r.name }), { description: t('memories.ready.hint') });
    } catch (e) {
      toast.error(t('memories.error.create'), { description: errorMessage(e) });
    } finally {
      setMemoryBusy(null);
    }
  };
  const dismissMemory = (m: Memory): void => {
    void memories.hide(m.key).then(() => toast(t('memories.dismissed'), { description: m.title }));
  };

  const create = async (): Promise<void> => {
    if (!folder || creating) {
      return;
    }
    setCreating(true);
    let songsToUse = chosenSongs;
    if (mode === 'muninn' && songs.length === 0 && hasLibrary) {
      try {
        songsToUse = await runWorking({ title: t('start.working.music') }, autoSongs);
      } catch {
        songsToUse = [];
      }
    }
    setCreating(false);
    const theme = themes.find((th) => th.id === settings.theme) ?? null;
    onCreate({
      mediaFolder: folder,
      songs: songsToUse,
      style: theme?.style ?? settings.style,
      theme: theme?.id ?? null,
      seed: settings.seed,
      timing: { photoSeconds: settings.photoSeconds, transitionSeconds: settings.transitionSeconds, snapToBeat: true },
      intro: settings.intro ? 'auto' : 'off',
      motionPhotos: settings.motionPhotos,
      fillMusic: filling,
      libraryIds: Object.fromEntries(Object.entries(fromLibrary).map(([file, item]) => [file, item.id])),
    });
  };

  return (
    <div
      className="screen-in relative flex h-full flex-col px-12 pb-8 pt-5"
      onDragEnter={() => {
        dragDepth.current++;
      }}
      onDragLeave={() => {
        dragDepth.current--;
        if (dragDepth.current <= 0) {
          setDropTarget(null);
        }
      }}
      onDragOver={onDragOver}
      onDrop={(e) => void handleDrop(e)}
    >
      <header className="mx-auto flex h-12 w-full max-w-[1500px] items-center justify-between">
        {section ? (
          <Button variant="ghost" className="min-w-0 max-w-[50%] px-3" onClick={section.onBack} data-testid="section-back">
            <ArrowLeft /> <span className="truncate">{t('sections.new.back', { name: section.name })}</span>
          </Button>
        ) : (
          <Brand />
        )}
        <div className="flex items-center gap-2">
          {section ? null : (
            <>
              <Tip label={t('start.library.tip')}>
                <Button variant="outline" onClick={onLibrary}>
                  <Library /> {t('start.library.button')}
                </Button>
              </Tip>
              <Tip label={t('start.clean.tip')}>
                <Button variant="outline" onClick={() => setCleanOpen(true)}>
                  <Sparkles /> {t('start.clean.button')}
                </Button>
              </Tip>
            </>
          )}
          {queuedJobs > 0 ? <QueueButton /> : null}
          {section ? null : (
            <Tip label={t('start.import.tip')}>
              <Button variant="outline" onClick={onImport}>
                <Camera /> {t('start.import.button')}
              </Button>
            </Tip>
          )}
          {memories.items.length > 0 ? (
            <Popover open={memoriesOpen} onOpenChange={setMemoriesOpen}>
              <Tip label={t('memories.button.tip')}>
                <PopoverTrigger asChild>
                  <Button variant="outline" className="[@media(min-height:900px)]:hidden" data-testid="memories-button">
                    <Sparkles /> {t('memories.button')}
                  </Button>
                </PopoverTrigger>
              </Tip>
              <PopoverContent align="end" aria-label={t('memories.list.label')} className="max-h-[var(--radix-popover-content-available-height)] w-[min(680px,calc(100vw-64px))] overflow-y-auto p-3">
                <div className="mb-2 flex items-center justify-between gap-3 pl-1">
                  <h2 className="text-sm font-semibold">{t('memories.list.label')}</h2>
                  <PopoverCloseButton />
                </div>
                <div className="grid grid-cols-2 gap-3" data-testid="memories-popover">
                  {memories.items.map((m) => (
                    <MemoryCardInPopover
                      key={m.key}
                      memory={m}
                      themeNames={themeNames}
                      busyKey={memoryBusy}
                      onCreate={(x) => {
                        setMemoriesOpen(false);
                        void startFromMemory(x);
                      }}
                      onDismiss={dismissMemory}
                    />
                  ))}
                </div>
              </PopoverContent>
            </Popover>
          ) : null}
          <Tip label={section ? t('sections.new.fromFilmTip') : t('start.openProject.tip')} shortcut={section ? undefined : 'Ctrl+O'}>
            <Button variant="outline" onClick={() => void window.muninn.pickProject().then((p) => p && onOpen(p))} data-testid={section ? 'section-from-film' : undefined}>
              <FolderOpen /> {section ? t('sections.new.fromFilm') : t('start.openProject.button')}
            </Button>
          </Tip>
          <ThemeToggle theme={theme} toggle={toggleTheme} />
        </div>
      </header>

      <div className="mx-auto flex min-h-0 w-full max-w-[1500px] flex-1 flex-col justify-center gap-6 pt-2 [@media(max-height:800px)]:gap-4">
        <div className="flex items-end justify-between gap-6">
          <div className="min-w-0">
            {/* a short window gives the height to the folder and the music */}
            <h1 className="font-display text-[clamp(32px,4.2vw,52px)] font-semibold leading-[1.05] tracking-tight [@media(max-height:800px)]:text-[clamp(30px,3.2vw,40px)]">{section ? t('sections.new.title') : t('start.hero.title')}</h1>
            <p className="mt-2 text-base text-muted-foreground [@media(max-height:800px)]:mt-1">{section ? t('sections.new.subtitle') : t('start.hero.subtitle')}</p>
          </div>
          {section ? null : <ContinueCard recent={recent} onOpen={onOpen} onForget={onForgetRecent} className="w-[min(480px,42%)] shrink-0" />}
        </div>

        {memories.items.length > 0 ? (
          <section aria-label={t('memories.list.label')} data-testid="memories-start" className="hidden min-w-0 [@media(min-height:900px)]:block">
            <MemoriesHeader count={memories.items.length} />
            <MemoryRow items={memories.items} themeNames={themeNames} busyKey={memoryBusy} layout="wide" compact cardClass="w-[392px]" onCreate={(m) => void startFromMemory(m)} onDismiss={dismissMemory} />
          </section>
        ) : memories.loaded && libraryItems === 0 ? (
          <div className="hidden [@media(min-height:900px)]:block">
            <MemoriesHint onAddFolder={onLibrary} />
          </div>
        ) : null}

        <div className="grid min-h-0 grid-cols-[minmax(0,1.3fr)_minmax(0,1fr)] gap-6">
          <FolderScreen folder={folder} listing={listing} thumbs={thumbs} short={memories.items.length > 0} active={dropTarget === 'folder'} onChoose={() => void chooseFolder()} />
          {mode ? (
            <MusicPanel
              mode={mode}
              onModeChange={setMusicMode}
              library={library}
              songs={songs}
              setSongs={setSongs}
              info={info}
              fromLibrary={fromLibrary}
              onAddLibrary={addLibrarySongs}
              themeId={settings.theme}
              themeName={chosenTheme?.name ?? null}
              musicSeconds={musicSeconds}
              dropActive={dropTarget === 'songs'}
              onPickOwn={() => void chooseSongs()}
              match={match}
              onAddMatch={addMatchSong}
              onPickForMe={pickForMe}
              note={
                cut ? (
                  <div className="shrink-0 space-y-2 rounded-lg bg-raised/60 px-3 py-2.5 text-xs [@media(max-height:800px)]:space-y-1.5 [@media(max-height:800px)]:py-2" data-testid="music-cut-note">
                    {!filling && cut.leftOut.length > 0 ? (
                      <LeftOutLines text={t('start.music.cutLeftOut', { count: cut.leftOut.length, length: approximateLength(cut.filmSeconds) })} titles={cut.leftOut} />
                    ) : (
                      <p>{filling ? t('start.music.fillOn', { length: approximateLength(musicSeconds) }) : t('start.music.cutShort', { length: approximateLength(cut.filmSeconds) })}</p>
                    )}
                    <label className="flex items-center justify-between gap-3 text-sm font-medium">
                      {t('start.music.fill')}
                      <Switch checked={fillMusic} onCheckedChange={setFillMusic} aria-label={t('start.music.fill')} data-testid="fill-music" />
                    </label>
                  </div>
                ) : null
              }
            />
          ) : (
            <section aria-label={t('start.music.label')} aria-busy="true" className="space-y-3 rounded-xl border border-border bg-surface p-4">{slowMusic ? <><Skeleton className="h-10 w-full" /><Skeleton className="h-12 w-full" /><Skeleton className="h-12 w-full" /></> : null}</section>
          )}
        </div>

        {themes.length > 0 ? (
          <section aria-label={t('start.style.label')} className="min-w-0">
            <div className="mb-1 flex items-baseline gap-3">
              <h2 className="font-display text-lg font-semibold tracking-tight">{t('start.style.title')}</h2>
              <span className="text-sm text-muted-foreground">{chosenTheme ? dataLabel('themeBlurb', chosenTheme.id, chosenTheme.blurb) : t('start.style.hint')}</span>
            </div>
            <ThemePicker themes={themes} value={settings.theme} onChange={(id) => setSettings((s) => ({ ...s, theme: id }))} />
          </section>
        ) : null}

        <div className="flex items-center justify-between gap-4">
          <Popover open={settingsOpen} onOpenChange={setSettingsOpen}>
            <Tip label={t('start.settings.tip')}>
              <PopoverTrigger asChild>
                <Button variant="outline">
                  <SlidersHorizontal /> {t('start.settings.button')}
                </Button>
              </PopoverTrigger>
            </Tip>
            <PopoverContent side="top" collisionPadding={16} aria-label={t('settings.film.title')} className="max-h-[var(--radix-popover-content-available-height)] overflow-y-auto">
              <SettingsPanel value={settings} onChange={setSettings} themeName={themes.find((th) => th.id === settings.theme)?.name ?? null} closeButton={<PopoverCloseButton />} />
            </PopoverContent>
          </Popover>
          <div className="flex items-center gap-5">
            <div className="flex flex-col items-end text-right text-sm" aria-live="polite">
              {estimate !== null ? <p className="text-muted-foreground">{t('start.estimate', { length: approximateLength(estimate) })}</p> : null}
              {!ready ? <p className={estimate !== null ? 'text-foreground' : 'text-muted-foreground'}>{missing}</p> : null}
            </div>
            <Tip label={t(blankHintKey({ folder, emptyFolder }))}>
              <Button
                variant="outline"
                size="lg"
                data-testid="start-blank"
                disabled={creating}
                onClick={() => onCreateBlank(blankRequest({ folder, emptyFolder, songs, noMusic: mode === 'none', unusable }))}
              >
                <PenLine /> {t('start.blank.button')}
              </Button>
            </Tip>
            <Button variant="primary" size="lg" disabled={!ready || creating} onClick={() => void create()}>
              {section ? t('sections.new.create') : t('start.create')} <ArrowRight />
            </Button>
          </div>
        </div>
      </div>

    </div>
  );
}

/** «30 fotos y 2 vídeos», never «4 fotos y 0 vídeos». */
function folderCounts(photos: number, videos: number): string {
  if (videos === 0) {
    return t('common.photos', { count: photos });
  }
  if (photos === 0) {
    return t('common.videos', { count: videos });
  }
  return t('start.folder.counts', { photos: t('common.photos', { count: photos }), videos: t('common.videos', { count: videos }) });
}

function FolderScreen({ folder, listing, thumbs, active, short, onChoose }: { folder: string | null; listing: FolderListing | null; thumbs: (string | null | undefined)[]; active: boolean; short: boolean; onChoose: () => void }): React.JSX.Element {
  const { t } = useT();
  return (
    <section aria-label={t('start.folder.label')} className="relative">
      <div
        aria-hidden="true"
        className="pointer-events-none absolute -inset-6 -z-10 rounded-[40px] opacity-60 blur-3xl transition-opacity"
        style={{ background: 'radial-gradient(60% 60% at 30% 40%, color-mix(in srgb, var(--accent) 22%, transparent), transparent 70%), radial-gradient(50% 60% at 80% 70%, color-mix(in srgb, #5b7cff 18%, transparent), transparent 70%)', opacity: folder ? 0.9 : 0.5 }}
      />
      <button
        type="button"
        onClick={onChoose}
        aria-label={folder ? t('start.folder.change') : t('start.folder.choose')}
        className={cn(
          'group relative block aspect-video max-h-[38vh] w-full overflow-hidden rounded-2xl border bg-surface text-left transition-[border-color,box-shadow] duration-200',
          short && '[@media(min-height:900px)]:max-h-[28vh]',
          folder ? 'border-border' : 'border-dashed border-border hover:border-accent',
          active && 'border-accent shadow-[0_0_0_4px_color-mix(in_srgb,var(--accent)_30%,transparent)]',
        )}
      >
        {folder && listing && listing.photos.length + listing.videos.length === 0 ? (
          <span className="absolute inset-0 flex flex-col items-center justify-center gap-3 px-8 text-center">
            <span className="grid size-14 place-items-center rounded-full bg-raised text-muted-foreground">
              <Images className="size-6" />
            </span>
            <span className="font-display text-xl font-semibold tracking-tight">{t('start.folder.emptyTitle', { name: baseName(folder) })}</span>
            <span className="rounded-lg bg-raised px-3 py-2 text-sm font-medium group-hover:bg-border">{t('start.folder.chooseAnother')}</span>
          </span>
        ) : folder ? (
          <>
            <div className="absolute inset-0 grid grid-cols-4 grid-rows-3 gap-1 bg-background p-1">
              {Array.from({ length: 9 }, (_, i) => {
                const src = thumbs[i];
                const cls = i === 0 ? 'col-span-2 row-span-2' : '';
                return src ? (
                  <img key={src} src={fileUrl(src)} alt="" className={cn('pop-in size-full rounded-lg object-cover', cls)} style={{ animationDelay: `${i * 50}ms` }} />
                ) : src === undefined && (!listing || i < listing.photos.length + Math.min(2, listing.videos.length)) ? (
                  <Skeleton key={i} className={cn('size-full', cls)} />
                ) : (
                  // a folder with fewer pictures than places: nothing more is coming
                  <div key={i} className={cn('rounded-lg bg-raised', cls)} />
                );
              })}
            </div>
            <div className="absolute inset-x-0 bottom-0 flex items-end justify-between gap-4 bg-gradient-to-t from-black/85 via-black/45 to-transparent px-6 pb-5 pt-16 text-white">
              <div className="min-w-0">
                <div className="truncate font-display text-2xl font-semibold tracking-tight">{baseName(folder)}</div>
                <div className="text-sm text-white/80">{listing ? folderCounts(listing.photos.length, listing.videos.length) : t('start.folder.looking')}</div>
              </div>
              <span className="shrink-0 rounded-lg bg-white/15 px-3 py-2 text-sm backdrop-blur group-hover:bg-white/25">{t('start.folder.changeShort')}</span>
            </div>
          </>
        ) : (
          <span className="absolute inset-0 flex flex-col items-center justify-center gap-4 px-8 text-center">
            <span className="grid size-16 place-items-center rounded-full bg-raised text-accent-text transition-transform group-hover:scale-105">
              <Images className="size-7" />
            </span>
            <span className="font-display text-2xl font-semibold tracking-tight">{t('start.folder.dropTitle')}</span>
            <span className="text-sm text-muted-foreground">{t('start.folder.dropHint')}</span>
          </span>
        )}
      </button>
    </section>
  );
}

function MemoryCardInPopover({ memory, themeNames, busyKey, onCreate, onDismiss }: { memory: Memory; themeNames: Record<string, string>; busyKey: string | null; onCreate: (m: Memory) => void; onDismiss: (m: Memory) => void }): React.JSX.Element {
  return <MemoryCard memory={memory} themeName={themeNames[memory.theme] ?? null} busy={busyKey === memory.key} compact onCreate={onCreate} onDismiss={onDismiss} />;
}
