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
import type { Session } from '@/lib/session';
import type { AudioClip } from '@/lib/types';

export type AudioTab = 'voice' | 'sounds' | 'subtitles' | 'mix';

const TITLE: Record<AudioTab, string> = { voice: 'Voz', sounds: 'Sonidos', subtitles: 'Subtítulos', mix: 'Mezcla' };

/** Side panel for everything about sound: record or write a voice-over, library, subtitles, mix and music. */
export function AudioPanel({
  session,
  transport,
  time,
  tab,
  onTab,
  clipId,
  onClip,
  onClose,
}: {
  session: Session;
  transport: Transport;
  time: number;
  tab: AudioTab;
  onTab: (t: AudioTab) => void;
  clipId: string | null;
  onClip: (id: string | null) => void;
  onClose: () => void;
}): React.JSX.Element {
  const [replace, setReplace] = useState<AudioClip | null>(null);
  useEffect(() => {
    if (clipId) {
      setReplace(null);
    }
  }, [clipId]);

  return (
    <aside className="flex h-full w-[348px] shrink-0 flex-col border-l border-border bg-surface/80 backdrop-blur-sm" aria-label="Sonido">
      <header className="flex h-14 shrink-0 items-center justify-between gap-2 px-5">
        <h2 className="font-display text-lg font-semibold tracking-tight">Sonido</h2>
        <Button variant="ghost" size="icon" className="size-9" onClick={onClose} aria-label="Cerrar el panel de sonido">
          <X />
        </Button>
      </header>
      {clipId ? null : (
        <div className="shrink-0 px-5 pb-3">
          <Segmented<AudioTab>
            label="Qué quieres hacer con el sonido"
            value={tab}
            onChange={(v) => {
              setReplace(null);
              onTab(v);
            }}
            options={(Object.keys(TITLE) as AudioTab[]).map((k) => ({ value: k, label: TITLE[k] }))}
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
          <SoundsTab session={session} transport={transport} onSelect={(id) => onClip(id)} />
        ) : tab === 'subtitles' ? (
          <SubtitlesTab session={session} transport={transport} time={time} />
        ) : (
          <MixTab session={session} />
        )}
      </div>
    </aside>
  );
}
