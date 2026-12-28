import { ExtrasLink } from './ExtrasLink';
import { Captions, Download, Plus, Trash2 } from 'lucide-react';
import * as React from 'react';
import { useState } from 'react';
import { toast } from 'sonner';
import { CommitSlider, Field, type Transport } from '@/components/audio/shared';
import { useAudioTools } from '@/components/audio/useVoices';
import { Button } from '@/components/ui/button';
import { Segmented } from '@/components/ui/segmented';
import { Spinner } from '@/components/ui/spinner';
import { Switch } from '@/components/ui/switch';
import { addCue, editCueText, heardSubtitles, removeCue, setSubtitles, updateCue } from '@/lib/audio';
import { clock } from '@/lib/format';
import { pickWhisperModel, useWhisperModel } from '@/lib/prefs';
import { toastError } from '@/lib/errors';
import { getLocale, useT } from '@/lib/i18n';
import { useClockValue, type ClockStore } from '@/lib/playhead';
import { isCancelled, rpc } from '@/lib/rpc';
import type { Session } from '@/lib/session';
import type { SubtitleCue, SubtitlePreset } from '@/lib/types';
import { cn } from '@/lib/utils';
import { callWorking } from '@/lib/workingCall';

const PRESETS: SubtitlePreset[] = ['classic', 'box', 'karaoke', 'cine'];

function CueRow({ cue, clock: playhead, onSeek, session }: { cue: SubtitleCue; clock: ClockStore; onSeek: () => void; session: Session }): React.JSX.Element {
  const { t } = useT();
  const active = useClockValue(playhead, (time) => time >= cue.start && time < cue.end);
  return (
    <li className={cn('space-y-1.5 rounded-xl border p-2.5 transition-colors', active ? 'border-accent/60 bg-accent/10' : 'border-transparent bg-raised/60')}>
      <div className="flex items-center justify-between gap-2">
        <button type="button" onClick={onSeek} className="rounded-md px-1.5 py-0.5 text-xs tabular text-muted-foreground hover:bg-raised hover:text-foreground" aria-label={t('audio.subtitles.goToAria', { second: Math.round(cue.start) })}>
          {clock(cue.start)} → {clock(cue.end)}
        </button>
        <button type="button" onClick={() => session.edit((p) => removeCue(p, cue.id), { kind: 'none' })} aria-label={t('audio.subtitles.removeCueAria')} className="grid size-7 place-items-center rounded-md text-muted-foreground hover:bg-raised hover:text-destructive">
          <Trash2 className="size-3.5" />
        </button>
      </div>
      <textarea
        defaultValue={cue.text}
        key={`${cue.id}-${cue.text}`}
        rows={Math.min(3, cue.text.split('\n').length)}
        aria-label={t('audio.subtitles.cueTextAria')}
        onBlur={(e) => e.target.value !== cue.text && session.edit((p) => editCueText(p, cue.id, e.target.value), { kind: 'none' })}
        className="w-full select-text resize-none rounded-lg bg-transparent px-1.5 text-sm leading-snug focus-visible:bg-surface focus-visible:outline-none"
      />
      <div className="flex gap-2">
        {(['start', 'end'] as const).map((k) => (
          <label key={k} className="flex items-center gap-1.5 text-xs text-muted-foreground">
            {k === 'start' ? t('audio.subtitles.cueIn') : t('audio.subtitles.cueOut')}
            <input
              type="number"
              step={0.1}
              min={0}
              defaultValue={cue[k]}
              key={`${cue.id}-${k}-${cue[k]}`}
              aria-label={k === 'start' ? t('audio.subtitles.cueInAria') : t('audio.subtitles.cueOutAria')}
              onBlur={(e) => {
                const n = Number(e.target.value);
                if (Number.isFinite(n) && n >= 0 && n !== cue[k]) {
                  session.edit((p) => updateCue(p, cue.id, { [k]: n, words: [] }), { kind: 'none' });
                }
              }}
              className="h-8 w-[72px] rounded-md border border-border bg-surface px-2 text-xs tabular text-foreground"
            />
          </label>
        ))}
      </div>
    </li>
  );
}

export function SubtitlesTab({ session, transport, clock: playhead }: { session: Session; transport: Transport; clock: ClockStore }): React.JSX.Element {
  const { t, f } = useT();
  const tools = useAudioTools();
  const film = session.project.films[0]!;
  const subs = film.subtitles;
  const cues = subs?.cues ?? [];
  const [busy, setBusy] = useState(false);
  const [wanted, setModel] = useWhisperModel();
  const models = tools?.subtitles.models ?? [];
  const model = pickWhisperModel(wanted, models);

  const generate = async (): Promise<void> => {
    setBusy(true);
    // the language of the window can change while it listens
    const language = getLocale();
    try {
      const { cues: made } = await callWorking(t('audio.subtitles.writing'), () => rpc<{ cues: SubtitleCue[] }>('subtitles.generate', { project: session.project, language, model }), { cancel: true });
      if (made.length === 0) {
        toast(t('audio.subtitles.nobody'), { description: t('audio.subtitles.nobodyHint') });
      } else {
        session.edit((p) => heardSubtitles(p, language, made), { kind: 'none' });
        toast.success(t('audio.subtitles.ready', { count: made.length }));
      }
    } catch (e) {
      if (!isCancelled(e)) {
        toastError(t('audio.subtitles.generateFailed'), e);
      }
    } finally {
      setBusy(false);
    }
  };

  const saveSrt = async (): Promise<void> => {
    const target = await window.muninn.pickSavePath(`${session.project.name || t('audio.subtitles.defaultFileName')}`, 'srt', t('audio.subtitles.saveTitle'));
    if (!target) {
      return;
    }
    try {
      await rpc('subtitles.save', { cues, path: target, format: 'srt' }).promise;
      toast.success(t('audio.subtitles.saved'));
    } catch (e) {
      toastError(t('audio.subtitles.saveFailed'), e);
    }
  };

  const style = subs?.style ?? {};
  const currentPreset: SubtitlePreset = style.preset ?? (style.highlight ? 'karaoke' : style.background === false ? 'classic' : 'box');
  const setStyle = (patch: NonNullable<typeof subs>['style']): void => session.edit((p) => setSubtitles(p, (s) => ({ ...s, style: { ...s.style, ...patch } })), { kind: 'none' });

  if (cues.length === 0) {
    return (
      <div className="space-y-4">
        <div className="space-y-3 rounded-2xl bg-raised p-4">
          <Captions className="size-6 text-accent-text" />
          <div>
            <h3 className="text-sm font-medium">{t('audio.subtitles.introTitle')}</h3>
            <p className="mt-1 text-xs text-muted-foreground">{t('audio.subtitles.introText')}</p>
          </div>
          {models.length > 1 ? (
            <Segmented
              label={t('common.quality')}
              value={model}
              onChange={setModel}
              options={models
                .filter((m) => m === 'small' || m === 'medium' || m === 'base')
                .map((m) => ({ value: m, label: m === 'small' ? t('audio.subtitles.modelSmall') : m === 'medium' ? t('audio.subtitles.modelMedium') : t('audio.subtitles.modelBase') }))}
            />
          ) : null}
          <Button variant="primary" className="w-full" disabled={busy || (tools !== null && !tools.subtitles.available)} onClick={() => void generate()}>
            {busy ? <Spinner /> : <Captions />} {busy ? t('audio.subtitles.listening') : t('audio.subtitles.create')}
          </Button>
          {tools && !tools.subtitles.available ? (
            <p className="text-xs text-muted-foreground">
              {t('audio.subtitles.whisperMissing')} <ExtrasLink extra="whisper" />
            </p>
          ) : null}
        </div>
        <Button variant="outline" className="w-full" onClick={() => session.edit((p) => addCue(p, transport.time()), { kind: 'none' })}>
          <Plus /> {t('audio.subtitles.writeByHand')}
        </Button>
      </div>
    );
  }

  return (
    <div className="space-y-5">
      <label className="flex items-center justify-between gap-4">
        <span className="text-sm font-medium">{t('audio.subtitles.show')}</span>
        <Switch checked={subs?.enabled !== false} onCheckedChange={(v) => session.edit((p) => setSubtitles(p, (s) => ({ ...s, enabled: v })), { kind: 'none' })} aria-label={t('audio.subtitles.show')} />
      </label>
      <Field label={t('audio.subtitles.how')}>
        <Segmented
          label={t('audio.subtitles.how')}
          value={subs?.burn ? 'burn' : 'track'}
          onChange={(v) => session.edit((p) => setSubtitles(p, (s) => ({ ...s, burn: v === 'burn' })), { kind: 'none' })}
          options={[
            { value: 'track', label: t('audio.subtitles.switchable') },
            { value: 'burn', label: t('audio.subtitles.burned') },
          ]}
        />
        <p className="text-xs text-muted-foreground">{subs?.burn ? t('audio.subtitles.burnedHint') : t('audio.subtitles.switchableHint')}</p>
      </Field>
      <Field label={t('audio.subtitles.style')}>
        <Segmented
          label={t('audio.subtitles.style')}
          value={currentPreset}
          onChange={(v: SubtitlePreset) => setStyle({ preset: v, highlight: v === 'karaoke', background: v === 'box' })}
          options={PRESETS.map((p) => ({ value: p, label: t(`audio.subtitles.preset.${p}` as const) }))}
          className="w-full [&>button]:flex-1 [&>button]:px-1.5"
        />
        <p className="text-xs text-muted-foreground">{t(`audio.subtitles.hint.${currentPreset}` as const)}</p>
      </Field>
      <div className="grid grid-cols-2 gap-4">
        <Field label={t('audio.subtitles.position')}>
          <Segmented label={t('audio.subtitles.position')} value={style.position ?? 'bottom'} onChange={(v) => setStyle({ position: v })} options={[{ value: 'bottom', label: t('audio.subtitles.bottom') }, { value: 'top', label: t('audio.subtitles.top') }]} className="[&>button]:px-2" />
        </Field>
        <CommitSlider label={t('common.size')} value={style.size ?? 5.2} min={3} max={9} step={0.2} onCommit={(v) => setStyle({ size: v })} format={(v) => f.number(v, 1)} />
      </div>
      <ul className="space-y-2" aria-label={t('audio.panel.tab.subtitles')}>
        {cues.map((c) => (
          <CueRow key={c.id} cue={c} clock={playhead} onSeek={() => transport.seek(c.start)} session={session} />
        ))}
      </ul>
      <div className="grid grid-cols-2 gap-2">
        <Button variant="outline" onClick={() => session.edit((p) => addCue(p, transport.time()), { kind: 'none' })}>
          <Plus /> {t('common.add')}
        </Button>
        <Button variant="outline" onClick={() => void saveSrt()}>
          <Download /> {t('audio.subtitles.saveSrt')}
        </Button>
      </div>
      <Button variant="ghost" className="w-full text-muted-foreground" disabled={busy} onClick={() => void generate()}>
        {busy ? <Spinner /> : null} {t('audio.subtitles.regenerate')}
      </Button>
      <Button variant="ghost" className="w-full text-muted-foreground" onClick={() => session.edit((p) => setSubtitles(p, (s) => ({ ...s, cues: [] })), { kind: 'none' })}>
        {t('audio.subtitles.removeAll')}
      </Button>
    </div>
  );
}
