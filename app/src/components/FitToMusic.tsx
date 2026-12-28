import { Scaling, TriangleAlert } from 'lucide-react';
import * as React from 'react';
import { useEffect, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Popover, PopoverCloseButton, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { Segmented } from '@/components/ui/segmented';
import { Spinner } from '@/components/ui/spinner';
import { Switch } from '@/components/ui/switch';
import { clock } from '@/lib/format';
import { useEditBusy } from '@/lib/editBusy';
import { fadeMusicEnd, fitReport, photosToLeaveOut, repeatMusic, songsSeconds, trimMusicTo, wholeSongs, withFit, clearFit, FIT_TOLERANCE } from '@/lib/fitMusic';
import { rpc } from '@/lib/rpc';
import { musicSongs, removeClips, setSongs, setTiming, withoutRepeats } from '@/lib/edit';
import { changeMusic, NEW_MUSIC_FITTED } from '@/lib/musicEdit';
import { useT } from '@/lib/i18n';
import type { Session } from '@/lib/session';
import type { FitScope, Project, SongInfo } from '@/lib/types';
import { cn } from '@/lib/utils';

/** Real length of each song file (what the film can play of it), asked of the server when the playlist changes. */
function useSongLengths(files: string[]): ReadonlyMap<string, number> {
  const key = files.join('|');
  const [lengths, setLengths] = useState<ReadonlyMap<string, number>>(new Map());
  useEffect(() => {
    if (!key) {
      return;
    }
    let alive = true;
    rpc<{ songs: SongInfo[] }>('media.songs', { files: key.split('|') })
      .promise.then((r) => alive && setLengths(new Map(r.songs.filter((s) => s.duration > 0).map((s) => [s.file, s.duration]))))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [key]);
  return lengths;
}

/** «25 s» under a minute, «1:05» from there. */
function shortLength(seconds: number): string {
  const s = Math.round(seconds);
  return s < 60 ? `${s} s` : clock(s);
}

/** The film without the repeats that filled its fixed photo time: it is fitted to its songs. */
function onItsSongs(project: Project): Project {
  const songs = project.films[0] ? musicSongs(project.films[0]) : [];
  return withoutRepeats(songs) === songs ? project : setSongs(project, withoutRepeats(songs));
}

/**
 * «Ajustar a la música»: a button beside the film length that makes the film exactly as long as its music (photos and transitions scale
 * proportionally, videos never change), plus the persistent mode and the way out when the limits stop an exact fit.
 */
export function FitToMusic({ session, onAddSongs }: { session: Session; onAddSongs: () => void }): React.JSX.Element | null {
  const { t } = useT();
  const [open, setOpen] = useState(false);
  const [dismissed, setDismissed] = useState<string | null>(null);
  const film = session.project.films[0];
  const files = film?.tracks.audio.find((a) => a.kind === 'music')?.songs.map((s) => s.file) ?? [];
  const lengths = useSongLengths(files);
  const work = useEditBusy(session.saveState);
  if (!film || film.tracks.visual.length === 0 || (film.tracks.audio.find((a) => a.kind === 'music')?.songs.length ?? 0) === 0) {
    return null;
  }
  const report = fitReport(film);
  const timing = film.timing;
  const exact = Math.abs(report.miss) <= FIT_TOLERANCE;
  const problemKey = `${report.problem}:${Math.round(report.miss)}`;
  const showProblem = report.problem !== 'none' && dismissed !== problemKey;
  const difference = Math.abs(report.miss);
  // The automatic edit may have cut the songs to the pictures: then «the music» is the whole songs, and the way forward is a film as long as them.
  const whole = wholeSongs(film, lengths);
  const wholeSeconds = whole ? songsSeconds(film, whole) : report.musicSeconds;
  const cut = whole !== null && wholeSeconds - report.musicSeconds > 1;

  const fitNow = (): void => {
    work.start();
    const next = withFit(timing, {});
    session.edit((p) => setTiming(onItsSongs(p), next), { kind: 'retime', timing: next, fitNow: true });
  };
  /** The songs played to their end and the film fitted to them, in one step (one undo). */
  const fitWhole = (): void => {
    if (whole) {
      work.start();
      changeMusic(session, () => whole, NEW_MUSIC_FITTED);
    }
  };
  const setScope = (scope: FitScope): void => {
    const next = withFit(timing, { scope });
    session.edit((p) => setTiming(p, next), report.active ? { kind: 'retime', timing: next } : { kind: 'none' });
  };
  const setMode = (on: boolean): void => {
    const next = withFit(timing, { on });
    session.edit((p) => (on ? setTiming(onItsSongs(p), next) : setTiming(clearFit(p), next)), on ? { kind: 'retime', timing: next, fitNow: true } : { kind: 'none' });
  };
  /** A way out that changes the music: the film is fitted to the new music in the same step (one undo). */
  const withNewSongs = (songs: ReturnType<typeof repeatMusic>, fit = true): void => {
    if (songs) {
      changeMusic(session, () => songs, fit ? NEW_MUSIC_FITTED : { kind: 'update' });
    }
  };
  const leaveOut = (): void => {
    const ids = photosToLeaveOut(film, report.photosToDrop);
    if (ids.length > 0) {
      session.edit((p) => removeClips(p, ids), { kind: 'update', options: { fitNow: true } });
    }
  };

  return (
    <Popover open={open} onOpenChange={setOpen}>
      <PopoverTrigger asChild>
        <Button variant="secondary" className={cn('h-8 shrink-0 gap-1.5 px-3 text-xs', report.active && 'text-accent-text')} data-testid="fit-music-button" aria-label={t('editor.fit.button')}>
          {work.busy ? <Spinner /> : <Scaling />}
          {t('editor.fit.button')}
          {showProblem ? <TriangleAlert className="text-destructive" aria-label={t('editor.fit.hasProblem')} /> : null}
        </Button>
      </PopoverTrigger>
      <PopoverContent className="max-h-[var(--radix-popover-content-available-height)] w-[min(500px,calc(100vw-32px))] space-y-4 overflow-y-auto p-5" data-testid="fit-music-panel">
        <div className="relative pr-8">
          <PopoverCloseButton className="absolute -right-2 -top-2" />
          <h3 className="text-sm font-semibold">{t('editor.fit.title')}</h3>
          <p className="mt-1 text-xs text-muted-foreground">{t('editor.fit.intro')}</p>
        </div>

        <p className="rounded-lg bg-raised/60 p-2.5 text-sm tabular" data-testid="fit-music-status">
          {t('editor.fit.status', { film: clock(Math.round(report.filmSeconds)), music: clock(Math.round(cut ? wholeSeconds : report.musicSeconds)) })}{' '}
          <span className={cn('block text-xs', exact && !cut ? 'text-muted-foreground' : 'text-destructive')}>
            {cut
              ? t('editor.fit.songsCut', { cut: shortLength(wholeSeconds - report.musicSeconds) })
              : exact
                ? t('editor.fit.same')
                : report.miss > 0
                  ? t('editor.fit.filmLonger', { seconds: Math.round(difference) })
                  : t('editor.fit.filmShorter', { seconds: Math.round(difference) })}
          </span>
        </p>

        <div className="space-y-1.5">
          <span className="block text-sm font-medium">{t('editor.fit.scopeLabel')}</span>
          <Segmented
            label={t('editor.fit.scopeLabel')}
            fill
            className="[&>button:last-child]:flex-[2]"
            value={report.scope}
            onChange={setScope}
            options={[
              { value: 'photos', label: t('editor.fit.scopePhotos') },
              { value: 'transitions', label: t('editor.fit.scopeTransitions') },
              { value: 'both', label: t('editor.fit.scopeBoth') },
            ]}
          />
          <p className="text-xs text-muted-foreground">{t('editor.fit.videosKept')}</p>
        </div>

        <label className="flex items-start justify-between gap-4">
          <span>
            <span className="block text-sm font-medium">{t('editor.fit.keep')}</span>
            <span className="block text-xs text-muted-foreground">{t('editor.fit.keepHint')}</span>
          </span>
          <Switch checked={report.active} onCheckedChange={setMode} aria-label={t('editor.fit.keep')} data-testid="fit-music-keep" />
        </label>

        <Button variant="primary" className="w-full" disabled={work.busy || (exact && !cut)} onClick={cut ? fitWhole : fitNow} data-testid="fit-music-apply">
          {work.busy ? <Spinner /> : <Scaling />} {work.busy ? t('editor.fit.working') : cut ? t('editor.fit.applyWhole', { length: clock(Math.round(wholeSeconds)) }) : t('editor.fit.apply')}
        </Button>
        {cut && !exact && !work.busy ? (
          // songs cut on purpose («Recortar la música»): the film can still follow the music as it sounds now
          <Button variant="ghost" className="-mt-2 h-8 w-full text-xs" onClick={fitNow} data-testid="fit-music-apply-current">
            {t('editor.fit.applyCurrent', { length: clock(Math.round(report.musicSeconds)) })}
          </Button>
        ) : null}

        {showProblem ? (
          <div className="space-y-2 rounded-lg border border-destructive/40 bg-destructive/10 p-3" role="alert" data-testid="fit-music-problem">
            <p className="flex items-start gap-2 text-sm font-medium">
              <TriangleAlert className="mt-0.5 size-4 shrink-0 text-destructive" />
              {report.problem === 'videosLongerThanMusic' ? t('editor.fit.videosLonger') : report.problem === 'photosBelowMinimum' ? t('editor.fit.photosTooMany') : t('editor.fit.musicTooLong')}
            </p>
            <p className="text-xs text-muted-foreground">
              {report.problem === 'videosLongerThanMusic'
                ? t('editor.fit.videosLongerBody', { videos: clock(Math.round(report.videoSeconds)), music: clock(Math.round(report.musicSeconds)) })
                : report.problem === 'photosBelowMinimum'
                  ? t('editor.fit.photosTooManyBody', { count: report.photos, min: 1, seconds: Math.round(difference) })
                  : t('editor.fit.musicTooLongBody', { max: 30, seconds: Math.round(difference) })}
            </p>
            <div className="flex flex-wrap gap-2">
              {report.problem !== 'musicTooLong' ? (
                <>
                  <Button variant="secondary" className="h-8 text-xs" onClick={onAddSongs} data-testid="fit-music-add-songs">
                    {t('editor.fit.addSongs')}
                  </Button>
                  <Button variant="secondary" className="h-8 text-xs" onClick={() => withNewSongs(repeatMusic(film))} data-testid="fit-music-repeat">
                    {t('editor.fit.repeatMusic')}
                  </Button>
                </>
              ) : (
                <Button variant="secondary" className="h-8 text-xs" onClick={() => withNewSongs(trimMusicTo(film, report.longest))} data-testid="fit-music-trim">
                  {t('editor.fit.trimMusic')}
                </Button>
              )}
              {report.problem === 'photosBelowMinimum' ? (
                <>
                  <Button variant="secondary" className="h-8 text-xs" onClick={leaveOut} data-testid="fit-music-drop">
                    {t('editor.fit.dropPhotos', { count: report.photosToDrop })}
                  </Button>
                  <Button variant="secondary" className="h-8 text-xs" onClick={() => withNewSongs(fadeMusicEnd(film), false)} data-testid="fit-music-fade">
                    {t('editor.fit.musicEndsFirst')}
                  </Button>
                </>
              ) : null}
              <Button variant="ghost" className="h-8 text-xs" onClick={() => setDismissed(problemKey)}>
                {t('editor.fit.leaveAsIs')}
              </Button>
            </div>
          </div>
        ) : null}
      </PopoverContent>
    </Popover>
  );
}
