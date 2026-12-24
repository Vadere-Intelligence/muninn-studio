import { BookmarkPlus, Trash2 } from 'lucide-react';
import * as React from 'react';
import { useEffect, useState } from 'react';
import { Section } from '@/components/inspector/parts';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { addMark, canMarkAt, nextMarkTitle, offsetOf, removeMark, renameMark } from '@/lib/chapters';
import { clock } from '@/lib/format';
import { useT } from '@/lib/i18n';
import type { Session } from '@/lib/session';
import type { ChapterMark, Clip, Film } from '@/lib/types';
import { isFrozen } from '@/lib/video';

interface Props {
  session: Session;
  film: Film;
  clip: Clip;
  /** Where the scene begins, in film seconds. */
  start: number;
  /** Seconds after the scene begins where the playhead is; null when it is somewhere else. */
  playhead: number | null;
  onSeek: (time: number) => void;
}

/** One chapter: its moment (press it to go there), its name and the way to take it out. */
function MarkRow({ mark, at, onSeek, onRename, onRemove }: { mark: ChapterMark; at: number | null; onSeek: (time: number) => void; onRename: (title: string) => void; onRemove: () => void }): React.JSX.Element {
  const { t } = useT();
  const [draft, setDraft] = useState(mark.title);
  useEffect(() => setDraft(mark.title), [mark.title]);
  const commit = (): void => {
    if (!draft.trim()) {
      setDraft(mark.title);
    } else if (draft.trim() !== mark.title) {
      onRename(draft);
    }
  };
  return (
    <li className="space-y-1">
      <div className="flex items-center gap-1.5">
        <Button variant="ghost" className="h-9 w-16 shrink-0 px-1 tabular" disabled={at === null} aria-label={t('tools.chapters.go', { title: mark.title })} onClick={() => at !== null && onSeek(at)}>
          {at === null ? '–' : clock(at)}
        </Button>
        <Input
          className="h-9 w-full min-w-0"
          value={draft}
          maxLength={80}
          aria-label={t('tools.chapters.title')}
          onChange={(e) => setDraft(e.target.value)}
          onBlur={commit}
          onKeyDown={(e) => {
            if (e.key === 'Enter') {
              e.currentTarget.blur();
            }
          }}
        />
        <Button variant="ghost" className="size-9 shrink-0 px-0" aria-label={t('tools.chapters.remove', { title: mark.title })} onClick={onRemove}>
          <Trash2 />
        </Button>
      </div>
      {at === null ? <p className="pl-[4.4rem] text-xs text-muted-foreground">{t('tools.chapters.outside')}</p> : null}
    </li>
  );
}

/** «Capítulos»: the chapters inside a video. They are chapters of the film too: in the MP4 and in the menu of the disc. */
export function ChaptersSection({ session, film, clip, start, playhead, onSeek }: Props): React.JSX.Element {
  const { t } = useT();
  const marks = clip.chapterMarks ?? [];
  const frozen = isFrozen(clip);
  const free = canMarkAt(clip, playhead);
  const hint = frozen ? t('tools.chapters.frozen') : playhead === null ? t('tools.video.cutHintNone') : free ? t('tools.chapters.hint') : t('tools.chapters.taken');
  return (
    <Section title={t('tools.chapters.section')} hint={hint}>
      <div className="space-y-2" data-testid="video-chapters">
        {marks.length > 0 ? (
          <ul className="space-y-1.5">
            {marks.map((m) => {
              const offset = offsetOf(clip, m.time);
              return (
                <MarkRow
                  key={m.time}
                  mark={m}
                  at={offset === null ? null : start + offset}
                  onSeek={onSeek}
                  onRename={(title) => session.edit((p) => renameMark(p, clip.id, m.time, title), { kind: 'none' })}
                  onRemove={() => session.edit((p) => removeMark(p, clip.id, m.time), { kind: 'none' })}
                />
              );
            })}
          </ul>
        ) : null}
        <Button variant="secondary" className="w-full" disabled={!free} onClick={() => playhead !== null && session.edit((p) => addMark(p, clip.id, playhead, nextMarkTitle(film)), { kind: 'none' })}>
          <BookmarkPlus /> {t('tools.chapters.add')}
        </Button>
      </div>
    </Section>
  );
}
