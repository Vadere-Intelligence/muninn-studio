import { Check, Pause, Play, Plus, Sparkles } from 'lucide-react';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { Button } from '@/components/ui/button';
import { AfterAWhile } from '@/components/ui/loading';
import { useSlow } from '@/lib/slow';
import { Skeleton } from '@/components/ui/skeleton';
import { Spinner } from '@/components/ui/spinner';
import { friendlyError } from '@/lib/errors';
import { clock } from '@/lib/format';
import { useT } from '@/lib/i18n';
import { shownTitle, useOriginalTitles } from '@/lib/libraryTitles';
import { freshSuggestions, moodLine, pace, type MatchSong, type MatchState } from '@/lib/musicMatch';
import { fileUrl, rpc } from '@/lib/rpc';

interface Props {
  state: MatchState;
  /** Library ids already in the film. */
  taken: ReadonlySet<string>;
  /** Adds one suggested song. Rejects when it cannot be added. */
  onAdd: (song: MatchSong) => Promise<void>;
  /** Adds the playlist Muninn would choose («Elegir por mí»). Absent = no such button. */
  onPickForMe?: () => Promise<void>;
  /** Called just before a preview starts (the editor stops the film's own playback). */
  onBeforePlay?: () => void;
  className?: string;
}

/** «Sugeridas para estas fotos»: the five songs that fit the photos best, each with the reason, a preview and an add button. */
export function SuggestedSongs({ state, taken, onAdd, onPickForMe, onBeforePlay, className }: Props): React.JSX.Element | null {
  const { t } = useT();
  const [playing, setPlaying] = useState<string | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [starting, setStarting] = useState<string | null>(null);
  const startingSlow = useSlow(starting !== null);
  const [problem, setProblem] = useState<string | null>(null);
  const audio = useRef<HTMLAudioElement | null>(null);
  const titles = useOriginalTitles();

  useEffect(
    () => () => {
      audio.current?.pause();
    },
    [],
  );

  if (state.status === 'idle' || state.status === 'unavailable') {
    return null;
  }
  if (state.status === 'loading') {
    return (
      <section aria-label={t('music.suggested.title')} aria-busy="true" className={className}>
        <p className="flex items-center gap-2 text-sm text-muted-foreground">
          <Sparkles className="size-4 animate-pulse text-accent-text motion-reduce:animate-none" aria-hidden="true" /> {t('music.suggested.searching')}
        </p>
        <AfterAWhile className="mt-2 flex flex-col gap-1.5">
          {[0, 1, 2, 3, 4].map((i) => (
            <Skeleton key={i} className="h-12" />
          ))}
        </AfterAWhile>
      </section>
    );
  }

  const reply = state.reply;
  const list = freshSuggestions(reply, taken);
  if (reply.suggestions.length === 0) {
    return null;
  }
  const line = moodLine(reply.mood);

  const preview = async (song: MatchSong): Promise<void> => {
    if (playing === song.id) {
      audio.current?.pause();
      setPlaying(null);
      return;
    }
    audio.current?.pause();
    setProblem(null);
    setStarting(song.id);
    try {
      onBeforePlay?.();
      const path = song.source === 'library' ? (await rpc<{ path: string }>('library.preview', { id: song.id }).promise).path : (song.file ?? '');
      const el = (audio.current ??= new Audio());
      el.src = fileUrl(path);
      el.onended = () => setPlaying(null);
      await el.play();
      setPlaying(song.id);
    } catch (e) {
      setPlaying(null);
      setProblem(t('music.panel.playFailed', { detail: friendlyError(e) }));
    } finally {
      setStarting(null);
    }
  };

  const run = async (key: string, action: () => Promise<void>): Promise<void> => {
    setBusy(key);
    setProblem(null);
    try {
      await action();
    } catch {
      setProblem(t('music.suggested.addFailed'));
    } finally {
      setBusy(null);
    }
  };

  return (
    <section aria-label={t('music.suggested.title')} className={className}>
      <div className="mb-2 flex items-center justify-between gap-3">
        <div className="min-w-0">
          <h3 className="flex items-center gap-1.5 text-sm font-semibold">
            <Sparkles className="size-4 shrink-0 text-accent-text" aria-hidden="true" /> {t('music.suggested.title')}
          </h3>
          {line ? <p className="line-clamp-2 text-xs text-muted-foreground">{line}</p> : null}
        </div>
        {onPickForMe ? (
          <Button variant="outline" className="h-8 shrink-0 px-3" disabled={busy !== null || list.length === 0} onClick={() => void run('pick', onPickForMe)}>
            {t('music.suggested.pickForMe')}
          </Button>
        ) : null}
      </div>
      <ul className="flex flex-col gap-1.5" aria-label={t('music.suggested.list')}>
        {reply.suggestions.map((s) => {
          const added = s.song.source === 'library' && taken.has(s.song.id);
          const rhythm = pace(s.song.bpm);
          const title = shownTitle(titles, s.song.source === 'library' ? s.song.id : null, s.song.title);
          return (
            <li key={s.song.id} className="flex min-h-12 items-center gap-2 rounded-lg bg-raised py-1 pl-1.5 pr-2">
              <Button variant="ghost" size="icon" className="size-8 shrink-0" aria-label={t(playing === s.song.id ? 'music.panel.stopTitle' : 'music.panel.listenTitle', { title })} onClick={() => void preview(s.song)}>
                {starting === s.song.id && startingSlow ? <Spinner /> : playing === s.song.id ? <Pause /> : <Play />}
              </Button>
              {/* the reason is the same mood line as the heading: it stays as the row's tooltip */}
              <span className="min-w-0 flex-1" title={s.reason}>
                <span className="block truncate text-sm font-medium">{title}</span>
                <span className="block truncate text-[11px] text-muted-foreground/80">
                  {clock(s.song.duration)}
                  {rhythm ? ` · ${rhythm}` : ''}
                </span>
              </span>
              <Button
                variant={added ? 'secondary' : 'outline'}
                className="h-8 shrink-0 px-3"
                aria-pressed={added}
                aria-label={added ? t('music.suggested.alreadyAdded', { title }) : t('music.panel.addTitle', { title })}
                disabled={busy !== null || added}
                onClick={() => void run(s.song.id, () => onAdd(s.song))}
              >
                {added ? (
                  <>
                    <Check /> {t('music.panel.added')}
                  </>
                ) : (
                  <>
                    <Plus /> {t('music.panel.add')}
                  </>
                )}
              </Button>
            </li>
          );
        })}
      </ul>
      {problem ? (
        <p role="alert" className="mt-1 text-xs text-destructive">
          {problem}
        </p>
      ) : null}
    </section>
  );
}
