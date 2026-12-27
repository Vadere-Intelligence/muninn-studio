import { Plus } from 'lucide-react';
import * as React from 'react';
import { SongRows, type SongRow } from '@/components/SongRows';
import { Button } from '@/components/ui/button';
import { musicLength, musicSongs } from '@/lib/edit';
import { clock, songTitle } from '@/lib/format';
import { useT } from '@/lib/i18n';
import { shownTitle, useOriginalTitles } from '@/lib/libraryTitles';
import type { Session } from '@/lib/session';
import { moveSong } from '@/lib/timeline';
import type { Song } from '@/lib/types';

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
    return { key: `${nth}|${s.file}`, file: s.file, title: shownTitle(titles, s.libraryId, s.title?.trim() || songTitle(s.file)), subtitle: s.artist ?? undefined, seconds: s.duration };
  });
  const count = t('common.songs', { count: songs.length });
  return (
    <section aria-label={t('audio.sounds.filmTitle')} data-testid="film-songs" className="space-y-2">
      <div className="flex items-center justify-between gap-3">
        <h3 className="text-sm font-semibold">{t('audio.sounds.filmTitle')}</h3>
        <Button variant="ghost" className="h-8 shrink-0 px-3" onClick={onAdd}>
          <Plus /> {t('audio.sounds.addMine')}
        </Button>
      </div>
      {songs.length === 0 ? (
        <p className="text-sm text-muted-foreground">{t('audio.sounds.filmEmpty')}</p>
      ) : (
        <>
          <SongRows
            rows={rows}
            label={t('music.panel.ownList')}
            onMove={(from, to) => onSongs((now) => moveSong(now, from, to))}
            onRemove={onRemove}
            onBeforePlay={onBeforePlay}
            className="-mr-2 max-h-[324px] pr-2 pt-0.5"
          />
          <p className="text-xs text-muted-foreground">
            {t('music.panel.summaryTimed', { songs: count, duration: clock(musicLength(film)) })} {songs.length > 1 ? t('music.panel.reorderHint') : null}
          </p>
        </>
      )}
    </section>
  );
}
