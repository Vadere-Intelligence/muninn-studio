import { Plus } from 'lucide-react';
import * as React from 'react';
import { SongRows, type SongRow } from '@/components/SongRows';
import { Button } from '@/components/ui/button';
import { musicLength, musicSongs, withoutRepeats } from '@/lib/edit';
import { fitReport } from '@/lib/fitMusic';
import { clock, songTitle } from '@/lib/format';
import { useT } from '@/lib/i18n';
import { shownTitle, useOriginalTitles } from '@/lib/libraryTitles';
import type { Session } from '@/lib/session';
import { moveSong } from '@/lib/timeline';
import type { Song } from '@/lib/types';
import { cn } from '@/lib/utils';

/** «La música de tu película»: every song of the film in order, to hear, reorder, take out or add to. */
export function FilmSongs({ session, onSongs, onAdd, onRemove, onBeforePlay }: { session: Session; onSongs: (change: (songs: Song[]) => Song[]) => void; onAdd: () => void; onRemove: (index: number) => void; onBeforePlay: () => void }): React.JSX.Element {
  const { t } = useT();
  const titles = useOriginalTitles();
  const film = session.project.films[0]!;
  const songs = musicSongs(film);
  const seen = new Map<string, number>();
  const rows: SongRow[] = songs.map((s) => {
    // the same song can be twice in a film
    const nth = (seen.get(s.file) ?? 0) + 1;
    seen.set(s.file, nth);
    return { key: `${nth}|${s.file}`, file: s.file, title: shownTitle(titles, s.libraryId, s.title?.trim() || songTitle(s.file)), subtitle: s.repeat ? t('music.panel.repeat') : (s.artist ?? undefined), seconds: s.duration, repeat: s.repeat };
  });
  const listed = withoutRepeats(songs).length;
  const count = t('common.songs', { count: listed });
  // the film ends before its music: what is left over is not heard
  const over = film.tracks.visual.length > 0 && session.saveState !== 'working' ? -fitReport(film).miss : 0;
  return (
    <section aria-label={t('audio.sounds.filmTitle')} data-testid="film-songs" className="space-y-2">
      <h3 className="text-sm font-semibold">{t('audio.sounds.filmTitle')}</h3>
      <div className="flex items-center justify-between gap-3">
        <p className={cn('min-w-0 text-muted-foreground', songs.length === 0 ? 'text-sm' : 'text-xs')}>{songs.length === 0 ? t('audio.sounds.filmEmpty') : `${count} · ${clock(musicLength(film))}`}</p>
        <Button variant="ghost" className="h-8 shrink-0 px-3" onClick={onAdd}>
          <Plus /> {t('audio.sounds.addMine')}
        </Button>
      </div>
      {over > 1 ? (
        <p className="text-xs" data-testid="music-over">
          {t('audio.sounds.musicOver', { duration: clock(over) })}
        </p>
      ) : null}
      {songs.length === 0 ? null : (
        <>
          <SongRows
            rows={rows}
            label={t('music.panel.ownList')}
            onMove={(from, to) => onSongs((now) => moveSong(now, from, to))}
            onRemove={onRemove}
            onBeforePlay={onBeforePlay}
            className="-mr-2 max-h-[324px] pr-2 pt-0.5"
          />
          {listed > 1 ? <p className="text-xs text-muted-foreground">{t('music.panel.reorderHint')}</p> : null}
        </>
      )}
    </section>
  );
}
