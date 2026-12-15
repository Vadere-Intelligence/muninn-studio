import { ArrowLeft, Mic, Trash2, Wand2 } from 'lucide-react';
import * as React from 'react';
import { useEffect, useState } from 'react';
import { toast } from 'sonner';
import { CommitSlider, Field, percent, secs } from '@/components/audio/shared';
import { EnvelopeEditor } from '@/components/audio/EnvelopeEditor';
import { EqEditor } from '@/components/audio/EqEditor';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { Segmented } from '@/components/ui/segmented';
import { Select } from '@/components/ui/select';
import { Spinner } from '@/components/ui/spinner';
import { Switch } from '@/components/ui/switch';
import { allClips, removeClip, updateClip } from '@/lib/audio';
import { toastError } from '@/lib/errors';
import { useT } from '@/lib/i18n';
import { isCancelled, rpc } from '@/lib/rpc';
import type { Session } from '@/lib/session';
import { callWorking } from '@/lib/workingCall';
import type { AudioClip } from '@/lib/types';
import { useVoices } from '@/components/audio/useVoices';

/** Everything about one piece of sound: level, fades, curve, cleaning, and what made it. */
export function ClipEditor({ session, clipId, onBack, onRerecord }: { session: Session; clipId: string; onBack: () => void; onRerecord: (clip: AudioClip) => void }): React.JSX.Element {
  const { t: tr } = useT();
  const film = session.project.films[0]!;
  const clip = allClips(film).find((c) => c.id === clipId);
  const voices = useVoices();
  const [text, setText] = useState(clip?.text ?? '');
  const [busy, setBusy] = useState(false);
  useEffect(() => setText(clip?.text ?? ''), [clip?.id, clip?.text]);
  if (!clip) {
    return (
      <div className="space-y-4">
        <Button variant="ghost" onClick={onBack}>
          <ArrowLeft /> {tr('audio.clip.back')}
        </Button>
        <p className="text-sm text-muted-foreground">{tr('audio.clip.gone')}</p>
      </div>
    );
  }
  const set = (patch: Partial<AudioClip>, step: 'none' = 'none'): void => session.edit((p) => updateClip(p, clip.id, patch), { kind: step });
  const isVoice = clip.origin === 'speech' || clip.origin === 'recording' || clip.origin === 'import';

  const speakAgain = async (): Promise<void> => {
    if (!text.trim()) {
      return;
    }
    setBusy(true);
    try {
      const r = await callWorking(tr('audio.voice.creating'), () => rpc<{ file: string; duration: number; voice: string }>('tts.speak', { text, voice: clip.voice ?? undefined }), { cancel: true });
      set({ file: r.file, duration: r.duration, text, voice: r.voice, in: 0 });
    } catch (e) {
      if (!isCancelled(e)) {
        toastError(tr('audio.clip.speakFailed'), e);
      }
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="space-y-5">
      <div className="flex items-center gap-2">
        <Button variant="ghost" size="icon" className="size-9" onClick={onBack} aria-label={tr('audio.clip.backAria')}>
          <ArrowLeft />
        </Button>
        <Input
          aria-label={tr('audio.clip.nameAria')}
          defaultValue={clip.label ?? ''}
          key={clip.id}
          placeholder={tr('audio.clip.namePlaceholder')}
          onBlur={(e) => e.target.value.trim() !== (clip.label ?? '') && set({ label: e.target.value.trim() })}
          className="min-w-0 flex-1"
        />
      </div>

      <CommitSlider label={tr('audio.clip.volume')} value={clip.volume ?? 1} min={0} max={2} step={0.05} onCommit={(v) => set({ volume: v })} format={percent} />
      <div className="grid grid-cols-2 gap-4">
        <CommitSlider label={tr('audio.clip.fadeIn')} value={clip.fadeIn ?? 0} min={0} max={Math.max(0.5, Math.min(5, clip.duration / 2))} step={0.1} onCommit={(v) => set({ fadeIn: v })} format={secs} />
        <CommitSlider label={tr('audio.clip.fadeOut')} value={clip.fadeOut ?? 0} min={0} max={Math.max(0.5, Math.min(5, clip.duration / 2))} step={0.1} onCommit={(v) => set({ fadeOut: v })} format={secs} />
      </div>

      <Field label={tr('audio.clip.startsAt')} value={tr('audio.clip.lasts', { value: secs(clip.duration) })}>
        <Input
          type="number"
          min={0}
          step={0.1}
          aria-label={tr('audio.clip.startAria')}
          defaultValue={clip.start}
          key={`${clip.id}-${clip.start}`}
          onBlur={(e) => {
            const n = Number(e.target.value);
            if (Number.isFinite(n) && n >= 0 && n !== clip.start) {
              set({ start: Math.round(n * 100) / 100 });
            }
          }}
        />
      </Field>

      <Field label={tr('audio.clip.envelope')}>
        <EnvelopeEditor points={clip.envelope ?? []} length={Math.max(0.5, clip.duration)} onChange={(envelope) => set({ envelope })} />
      </Field>

      <Field label={tr('audio.clip.eq')}>
        <EqEditor eq={clip.eq} onChange={(eq) => set({ eq })} />
      </Field>

      {isVoice ? (
        <div className="space-y-3">
          <label className="flex items-center justify-between gap-4">
            <span>
              <span className="block text-sm font-medium">{tr('audio.clip.denoise')}</span>
              <span className="block text-xs text-muted-foreground">{tr('audio.clip.denoiseHint')}</span>
            </span>
            <Switch checked={!!clip.denoise} onCheckedChange={(v) => set({ denoise: v })} aria-label={tr('audio.clip.denoise')} />
          </label>
          <Field label={tr('audio.clip.enhance')}>
            <Segmented
              label={tr('audio.clip.enhance')}
              value={clip.enhance ?? 'none'}
              onChange={(v) => set({ enhance: v === 'none' ? null : v })}
              options={[
                { value: 'none', label: tr('common.no') },
                { value: 'voice-clear', label: tr('audio.enhance.clear') },
                { value: 'warm', label: tr('audio.enhance.warm') },
              ]}
            />
          </Field>
        </div>
      ) : null}

      {clip.origin === 'speech' ? (
        <Field label={tr('audio.clip.says')}>
          <textarea
            value={text}
            onChange={(e) => setText(e.target.value)}
            rows={4}
            aria-label={tr('audio.clip.speechAria')}
            className="w-full select-text resize-y rounded-lg border border-border bg-raised px-3 py-2 text-sm leading-relaxed focus-visible:border-accent focus-visible:outline-none"
          />
          <div className="flex items-center gap-2">
            <Select<string> label={tr('audio.clip.voice')} className="min-w-0 flex-1" value={clip.voice ?? voices[0]?.id ?? 'none'} onChange={(v) => set({ voice: v })} options={voices.map((v) => ({ value: v.id, label: `${v.name} (${v.gender})` }))} />
            <Button variant="secondary" disabled={busy || !text.trim() || text === clip.text} onClick={() => void speakAgain()}>
              {busy ? <Spinner /> : <Wand2 />} {tr('audio.clip.sayAgain')}
            </Button>
          </div>
        </Field>
      ) : null}

      {clip.origin === 'recording' ? (
        <Button variant="secondary" className="w-full" onClick={() => onRerecord(clip)}>
          <Mic /> {tr('audio.clip.rerecord')}
        </Button>
      ) : null}

      {clip.credit ? <p className="rounded-lg bg-raised px-3 py-2 text-xs text-muted-foreground">{tr('audio.clip.credit', { credit: clip.credit })}</p> : null}

      <Button
        variant="danger"
        className="w-full"
        onClick={() => {
          session.edit((p) => removeClip(p, clip.id), { kind: 'none' });
          onBack();
          toast(tr('audio.clip.removed'), { action: { label: tr('common.undo'), onClick: session.undoAction() } });
        }}
      >
        <Trash2 /> {tr('audio.clip.remove')}
      </Button>
    </div>
  );
}
