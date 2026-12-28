import { X } from 'lucide-react';
import * as React from 'react';
import { useEffect, useState } from 'react';
import { ClipEditor } from '@/components/audio/ClipEditor';
import { MixTab } from '@/components/audio/MixTab';
import { SoundsTab } from '@/components/audio/SoundsTab';
import { SubtitlesTab } from '@/components/audio/SubtitlesTab';
import { VoiceTab } from '@/components/audio/VoiceTab';
import type { Transport } from '@/components/audio/shared';
import { Button } from '@/components/ui/button';
import { Segmented } from '@/components/ui/segmented';
import { useT } from '@/lib/i18n';
import type { ClockStore } from '@/lib/playhead';
import type { Session } from '@/lib/session';
import type { AudioClip, Song } from '@/lib/types';

export type AudioTab = 'voice' | 'sounds' | 'subtitles' | 'mix';

/** What the «Sonidos y música» tab shows when it is opened from somewhere that asks for one list (`n` tells two requests apart). */
export interface SoundsRequest {
  kind: 'sound' | 'music';
  n: number;
}

const TABS: AudioTab[] = ['voice', 'sounds', 'subtitles', 'mix'];

/** Side panel for everything about sound: record or write a voice-over, library, subtitles, mix and music. */
export function AudioPanel({
  session,
  transport,
  clock,
  tab,
  onTab,
  clipId,
  onClip,
  onClose,
  onSongs,
  onAddSongs,
  onRemoveSong,
  soundsRequest = null,
}: {
  session: Session;
  transport: Transport;
  clock: ClockStore;
  tab: AudioTab;
  onTab: (t: AudioTab) => void;
  clipId: string | null;
  onClip: (id: string | null) => void;
  onClose: () => void;
  /** Changes the songs of the film, which is put together again on the new list. */
  onSongs: (change: (songs: Song[]) => Song[]) => void;
  /** Asks for songs of the person's own and puts them at the end of the music. */
  onAddSongs: () => void;
  /** Takes the song at this place out of the music (with an undo). */
  onRemoveSong: (index: number) => void;
  soundsRequest?: SoundsRequest | null;
}): React.JSX.Element {
  const { t } = useT();
  const [replace, setReplace] = useState<AudioClip | null>(null);
  useEffect(() => {
    if (clipId) {
      setReplace(null);
    }
  }, [clipId]);

  return (
    <aside className="flex h-full w-[348px] shrink-0 flex-col border-l border-border bg-surface/80 backdrop-blur-sm" aria-label={t('audio.panel.title')}>
      <header className="flex h-14 shrink-0 items-center justify-between gap-2 px-5">
        <h2 className="font-display text-lg font-semibold tracking-tight">{t('audio.panel.title')}</h2>
        <Button variant="ghost" size="icon" className="size-9" onClick={onClose} aria-label={t('audio.panel.close')}>
          <X />
        </Button>
      </header>
      {clipId ? null : (
        <div className="shrink-0 px-5 pb-3">
          <Segmented<AudioTab>
            label={t('audio.panel.tabsLabel')}
            value={tab}
            onChange={(v) => {
              setReplace(null);
              onTab(v);
            }}
            options={TABS.map((k) => ({ value: k, label: t(`audio.panel.tab.${k}` as const) }))}
            className="w-full [&>button]:flex-1 [&>button]:px-1"
          />
        </div>
      )}
      <div className="min-h-0 flex-1 overflow-y-auto px-5 pb-6 pt-1">
        {clipId ? (
          <ClipEditor
            session={session}
            clipId={clipId}
            onBack={() => onClip(null)}
            onRerecord={(clip) => {
              setReplace(clip);
              onClip(null);
              onTab('voice');
            }}
          />
        ) : tab === 'voice' ? (
          <VoiceTab session={session} transport={transport} replace={replace} onDone={() => setReplace(null)} onSelect={(id) => onClip(id)} />
        ) : tab === 'sounds' ? (
          <SoundsTab session={session} transport={transport} onSelect={(id) => onClip(id)} onSongs={onSongs} onAddSongs={onAddSongs} onRemoveSong={onRemoveSong} request={soundsRequest} />
        ) : tab === 'subtitles' ? (
          <SubtitlesTab session={session} transport={transport} clock={clock} />
        ) : (
          <MixTab session={session} />
        )}
      </div>
    </aside>
  );
}
