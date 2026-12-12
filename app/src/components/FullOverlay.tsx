import { Download, Minimize2, Pause, Pencil, Play, Volume2, VolumeX, X } from 'lucide-react';
import * as React from 'react';
import { useEffect, useState } from 'react';
import { Scrubber } from '@/components/Scrubber';
import { Button } from '@/components/ui/button';
import { Tip } from '@/components/ui/tooltip';
import { clock } from '@/lib/format';
import { useT } from '@/lib/i18n';

interface Props {
  mode: 'full' | 'premiere';
  playing: boolean;
  time: number;
  duration: number;
  chapters: { title: string; time: number }[];
  clipStarts: number[];
  muted: boolean;
  /** The first showing of a new film has been played (or paused): offer to keep it or to touch it up. */
  showEnd: boolean;
  onToggle: () => void;
  onSeek: (t: number) => void;
  onMute: () => void;
  onExit: () => void;
  onSave: () => void;
}

/** Controls over the preview when it fills the window: a bar that hides while the film plays, and the two choices after the premiere. */
export function FullOverlay({ mode, playing, time, duration, chapters, clipStarts, muted, showEnd, onToggle, onSeek, onMute, onExit, onSave }: Props): React.JSX.Element {
  const { t } = useT();
  const [awake, setAwake] = useState(true);
  useEffect(() => {
    let timer = 0;
    const wake = (): void => {
      setAwake(true);
      window.clearTimeout(timer);
      timer = window.setTimeout(() => setAwake(false), 2500);
    };
    wake();
    window.addEventListener('mousemove', wake);
    window.addEventListener('keydown', wake);
    return () => {
      window.clearTimeout(timer);
      window.removeEventListener('mousemove', wake);
      window.removeEventListener('keydown', wake);
    };
  }, []);
  const showBar = awake || !playing;

  return (
    <div className="pointer-events-none absolute inset-0 z-20">
      {showEnd ? (
        <div role="group" aria-label={t('editor.fullOverlay.endChoice')} className="pop-in pointer-events-auto absolute inset-0 grid place-items-center bg-black/55 backdrop-blur-[2px]">
          <div className="flex flex-col items-center gap-5 px-6 text-center">
            <p className="font-display text-3xl font-semibold tracking-tight text-white">{t('editor.fullOverlay.filmReady')}</p>
            <div className="flex flex-wrap items-center justify-center gap-3">
              <Button variant="primary" size="lg" onClick={onSave} autoFocus>
                <Download /> {t('editor.fullOverlay.keep')}
              </Button>
              <Button variant="secondary" size="lg" onClick={onExit}>
                <Pencil /> {t('editor.fullOverlay.touchUp')}
              </Button>
            </div>
          </div>
        </div>
      ) : null}
      <div className={`pointer-events-auto absolute right-5 top-5 flex items-center gap-2 transition-opacity duration-200 motion-reduce:transition-none ${showBar ? 'opacity-100' : 'opacity-0'}`}>
        {mode === 'premiere' && showEnd ? null : mode === 'premiere' ? (
          <Button variant="secondary" className="bg-black/55 text-white hover:bg-black/75" onClick={onExit}>
            {t('editor.fullOverlay.skip')}
          </Button>
        ) : (
          <Tip label={t('editor.fullOverlay.exitFullscreen')} shortcut="Esc">
            <Button variant="secondary" size="icon" className="bg-black/55 text-white hover:bg-black/75" onClick={onExit} aria-label={t('editor.fullOverlay.exitFullscreen')}>
              {mode === 'full' ? <Minimize2 /> : <X />}
            </Button>
          </Tip>
        )}
      </div>
      <div className={`pointer-events-auto absolute inset-x-0 bottom-0 bg-gradient-to-t from-black/75 to-transparent px-8 pb-5 pt-12 transition-opacity duration-200 motion-reduce:transition-none ${showBar ? 'opacity-100' : 'pointer-events-none opacity-0'}`}>
        <div className="mx-auto flex max-w-[1200px] items-center gap-3 text-white">
          <Button variant="secondary" size="icon" className="bg-white/15 text-white hover:bg-white/25" onClick={onToggle} aria-label={playing ? t('common.pause') : t('common.play')}>
            {playing ? <Pause className="fill-current" /> : <Play className="fill-current" />}
          </Button>
          <span className="shrink-0 text-sm tabular text-white/80">
            <span className="text-white">{clock(time)}</span> / {clock(duration)}
          </span>
          <div className="min-w-0 flex-1">
            <Scrubber duration={duration} time={time} chapters={chapters} clipStarts={clipStarts} onSeek={onSeek} />
          </div>
          <Tip label={muted ? t('editor.fullOverlay.unmute') : t('editor.fullOverlay.mute')}>
            <Button variant="ghost" size="icon" className="text-white/80 hover:bg-white/15 hover:text-white" onClick={onMute} aria-label={muted ? t('editor.fullOverlay.unmute') : t('editor.fullOverlay.mute')}>
              {muted ? <VolumeX /> : <Volume2 />}
            </Button>
          </Tip>
        </div>
      </div>
    </div>
  );
}
