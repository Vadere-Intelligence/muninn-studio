import { Copy, Music2 } from 'lucide-react';
import * as React from 'react';
import { useEffect, useState } from 'react';
import { toast } from 'sonner';
import { CommitSlider, Field, percent, secs } from '@/components/audio/shared';
import { EqEditor } from '@/components/audio/EqEditor';
import { Button } from '@/components/ui/button';
import { Segmented } from '@/components/ui/segmented';
import { Select } from '@/components/ui/select';
import { Switch } from '@/components/ui/switch';
import { creditLines, DUCK_LEVELS, duckLevel, musicUnderVideoOf, setDucking, setMusicUnderVideo, setTrack, trackOf, updateSong, type DuckLevel } from '@/lib/audio';
import { withoutRepeats } from '@/lib/edit';
import { songTitle } from '@/lib/format';
import { useT } from '@/lib/i18n';
import { shownTitle, useOriginalTitles } from '@/lib/libraryTitles';
import { rpc } from '@/lib/rpc';
import { NEW_MUSIC } from '@/lib/musicEdit';
import type { Session } from '@/lib/session';

function Row({ title, hint, checked, onChange }: { title: string; hint?: string; checked: boolean; onChange: (v: boolean) => void }): React.JSX.Element {
  return (
    <label className="flex items-center justify-between gap-4">
      <span>
        <span className="block text-sm font-medium">{title}</span>
        {hint ? <span className="block text-xs text-muted-foreground">{hint}</span> : null}
      </span>
      <Switch checked={checked} onCheckedChange={onChange} aria-label={title} />
    </label>
  );
}

function SongTools({ session }: { session: Session }): React.JSX.Element | null {
  const { t } = useT();
  const film = session.project.films[0]!;
  const heard = trackOf(film, 'music')?.songs ?? [];
  const songs = withoutRepeats(heard);
  const [index, setIndex] = useState(0);
  const [full, setFull] = useState<Record<string, number>>({});
  const titles = useOriginalTitles();
  const song = songs[Math.min(index, songs.length - 1)];
  useEffect(() => {
    if (!song || full[song.file]) {
      return;
    }
    let alive = true;
    void rpc<{ duration: number }>('media.waveform', { file: song.file, buckets: 400 })
      .promise.then((w) => alive && setFull((f) => ({ ...f, [song.file]: w.duration })))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [song, full]);
  if (!song) {
    return null;
  }
  const i = heard.indexOf(song);
  const length = full[song.file] ?? (song.in ?? 0) + song.duration;
  const start = song.in ?? 0;
  const edit = (patch: Parameters<typeof updateSong>[2], retime = true): void => session.edit((p) => updateSong(p, i, patch), retime ? NEW_MUSIC : { kind: 'none' });
  const loop = song.loop;
  return (
    <div className="space-y-4">
      {songs.length > 1 ? (
        <Select<string> label={t('audio.mix.song')} className="w-full" value={String(songs.indexOf(song))} onChange={(v) => setIndex(Number(v))} options={songs.map((s, k) => ({ value: String(k), label: shownTitle(titles, s.libraryId, s.title?.trim() || songTitle(s.file)) }))} />
      ) : (
        <p className="flex items-center gap-2 text-sm text-muted-foreground">
          <Music2 className="size-4" /> {shownTitle(titles, song.libraryId, song.title?.trim() || songTitle(song.file))}
        </p>
      )}
      <CommitSlider label={t('audio.mix.songVolume')} value={song.volume ?? 1} min={0} max={1.5} step={0.05} onCommit={(v) => edit({ volume: v }, false)} format={percent} />
      <div className="grid grid-cols-2 gap-4">
        <CommitSlider label={t('audio.clip.fadeIn')} value={song.fadeIn ?? 0} min={0} max={8} step={0.5} onCommit={(v) => edit({ fadeIn: v }, false)} format={secs} />
        <CommitSlider label={t('audio.clip.fadeOut')} value={song.fadeOut ?? 0} min={0} max={10} step={0.5} onCommit={(v) => edit({ fadeOut: v }, false)} format={secs} />
      </div>
      <CommitSlider
        label={t('audio.mix.startsAtSecond')}
        value={start}
        min={0}
        max={Math.max(1, length - 5)}
        step={0.5}
        onCommit={(v) => edit({ in: v, duration: Math.max(1, Math.min(song.duration, length - v)), loop: loop && loop.start < v ? null : loop })}
        format={secs}
      />
      <CommitSlider label={t('audio.mix.howLong')} value={song.duration} min={5} max={Math.max(6, length - start)} step={0.5} onCommit={(v) => edit({ duration: v, whole: true })} format={secs} />
      <Row
        title={t('audio.mix.loop')}
        hint={t('audio.mix.loopHint')}
        checked={!!loop}
        onChange={(v) => edit(v ? { loop: { start: Math.round((start + song.duration * 0.25) * 10) / 10, end: Math.round((start + song.duration * 0.75) * 10) / 10 }, duration: Math.round(song.duration * 1.6 * 10) / 10 } : { loop: null })}
      />
      {loop ? (
        <div className="grid grid-cols-2 gap-4">
          <CommitSlider label={t('audio.mix.loopStart')} value={loop.start} min={start} max={Math.max(start + 1, loop.end - 1)} step={0.1} onCommit={(v) => edit({ loop: { start: v, end: loop.end } })} format={secs} />
          <CommitSlider label={t('audio.mix.loopEnd')} value={loop.end} min={loop.start + 1} max={Math.max(loop.start + 2, length)} step={0.1} onCommit={(v) => edit({ loop: { start: loop.start, end: v } })} format={secs} />
        </div>
      ) : null}
    </div>
  );
}

export function MixTab({ session }: { session: Session }): React.JSX.Element {
  const { t } = useT();
  const film = session.project.films[0]!;
  const ducking = film.ducking ?? {};
  const original = trackOf(film, 'original');
  const credits = creditLines(film);
  const level = duckLevel(film);

  return (
    <div className="space-y-7">
      <section className="space-y-3">
        <h3 className="text-sm font-medium">{t('audio.mix.duckingTitle')}</h3>
        <Row title={t('audio.mix.duck')} checked={ducking.enabled !== false} onChange={(v) => session.edit((p) => setDucking(p, { enabled: v }), { kind: 'none' })} />
        {ducking.enabled !== false ? (
          <>
            <Segmented
              label={t('audio.mix.duckAmount')}
              value={level}
              onChange={(v: DuckLevel) => session.edit((p) => setDucking(p, { ratio: DUCK_LEVELS[v].ratio, threshold: DUCK_LEVELS[v].threshold }), { kind: 'none' })}
              options={[
                { value: 'soft', label: t('audio.mix.duckSoft') },
                { value: 'normal', label: t('audio.mix.duckNormal') },
                { value: 'strong', label: t('audio.mix.duckStrong') },
              ]}
            />
            <div className="space-y-2 pt-1">
              <Row title={t('audio.mix.duckVoice')} checked={ducking.voice !== false} onChange={(v) => session.edit((p) => setDucking(p, { voice: v }), { kind: 'none' })} />
              <Row title={t('audio.mix.duckOriginal')} checked={ducking.original !== false} onChange={(v) => session.edit((p) => setDucking(p, { original: v }), { kind: 'none' })} />
              <Row title={t('audio.mix.duckEffects')} checked={!!ducking.effects} onChange={(v) => session.edit((p) => setDucking(p, { effects: v }), { kind: 'none' })} />
            </div>
          </>
        ) : null}
      </section>

      {original ? (
        <section className="space-y-3">
          <h3 className="text-sm font-medium">{t('audio.mix.originalTitle')}</h3>
          <CommitSlider label={t('audio.clip.volume')} value={original.volume} min={0} max={2} step={0.05} onCommit={(v) => session.edit((p) => setTrack(p, 'original', { volume: v }), { kind: 'none' })} format={percent} />
          <Row title={t('audio.clip.denoise')} hint={t('audio.mix.originalDenoiseHint')} checked={!!original.denoise} onChange={(v) => session.edit((p) => setTrack(p, 'original', { denoise: v }), { kind: 'none' })} />
          <Field label={t('audio.mix.enhanceVoices')}>
            <Segmented
              label={t('audio.mix.enhanceVoices')}
              value={original.enhance ?? 'none'}
              onChange={(v) => session.edit((p) => setTrack(p, 'original', { enhance: v === 'none' ? null : v }), { kind: 'none' })}
              options={[
                { value: 'none', label: t('common.no') },
                { value: 'voice-clear', label: t('audio.enhance.clear') },
                { value: 'warm', label: t('audio.enhance.warm') },
              ]}
            />
          </Field>
          <Field label={t('audio.clip.eq')}>
            <EqEditor eq={original.eq} onChange={(eq) => session.edit((p) => setTrack(p, 'original', { eq }), { kind: 'none' })} />
          </Field>
        </section>
      ) : null}

      <section className="space-y-3">
        <h3 className="text-sm font-medium">{t('audio.mix.musicTitle')}</h3>
        <SongTools session={session} />
        {trackOf(film, 'music') ? (
          <div className="space-y-1">
            <CommitSlider label={t('audio.mix.underVideo')} value={musicUnderVideoOf(film)} min={0} max={1} step={0.05} onCommit={(v) => session.edit((p) => setMusicUnderVideo(p, v), { kind: 'none' })} format={percent} />
            <p className="text-xs text-muted-foreground">{t('audio.mix.underVideoHint')}</p>
          </div>
        ) : null}
        {trackOf(film, 'music') ? (
          <Field label={t('audio.mix.musicEq')}>
            <EqEditor eq={trackOf(film, 'music')?.eq} onChange={(eq) => session.edit((p) => setTrack(p, 'music', { eq }), { kind: 'none' })} />
          </Field>
        ) : null}
      </section>

      {credits.length > 0 ? (
        <section className="space-y-2">
          <h3 className="text-sm font-medium">{t('audio.mix.creditsTitle')}</h3>
          <ul className="space-y-1.5 rounded-xl bg-raised p-3 text-xs text-muted-foreground">
            {credits.map((c) => (
              <li key={c}>{c}</li>
            ))}
          </ul>
          <Button
            variant="ghost"
            onClick={() => {
              void navigator.clipboard.writeText(credits.join('\n')).then(() => toast(t('audio.mix.creditsCopied')));
            }}
          >
            <Copy /> {t('common.copy')}
          </Button>
        </section>
      ) : null}
    </div>
  );
}
