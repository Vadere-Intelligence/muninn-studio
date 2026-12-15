import { Trash2 } from 'lucide-react';
import * as React from 'react';
import { useState } from 'react';
import { toast } from 'sonner';
import { collageTemplate, COLLAGE_TEMPLATES, type CollageSpec, type Slot } from 'muninn-renderer';
import { Depth3dSection } from '@/components/inspector/Depth3dSection';
import { Section, SecondsLock, Shell } from '@/components/inspector/parts';
import { SliderRow } from '@/components/text/TextPanel';
import { Segmented } from '@/components/ui/segmented';
import { mapClip, visibleSeconds } from '@/lib/edit';
import { dataLabel } from '@/lib/dataLabels';
import { friendlyError } from '@/lib/errors';
import { f, t as tr, useT } from '@/lib/i18n';
import { fileUrl } from '@/lib/rpc';
import { createCollage } from '@/lib/overlayActions';
import type { Session } from '@/lib/session';
import type { Clip } from '@/lib/types';
import { cn } from '@/lib/utils';
import { runWorking } from '@/lib/working';

/** The part of the frame a collage cell keeps when it is cut by a diagonal: a polygon in percent. */
function halfPlane(cut: [number, number], aspect: number): string {
  const W = 100 * aspect;
  const H = 100;
  const pts: [number, number][] = [[0, 0], [W, 0], [W, H], [0, H]];
  const keep = (p: [number, number]): number => (p[0] - W / 2) * cut[0] + (p[1] - H / 2) * cut[1];
  const out: [number, number][] = [];
  for (let i = 0; i < pts.length; i++) {
    const a = pts[i] as [number, number];
    const b = pts[(i + 1) % pts.length] as [number, number];
    const da = keep(a);
    const db = keep(b);
    if (da <= 0) {
      out.push(a);
    }
    if ((da < 0 && db > 0) || (da > 0 && db < 0)) {
      const t = da / (da - db);
      out.push([a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t]);
    }
  }
  return `polygon(${out.map(([x, y]) => `${(x / W) * 100}% ${(y / H) * 100}%`).join(', ')})`;
}

/** A small drawing of a template, filled with the photos the collage would use. */
export function TemplateThumb({ id, photos, aspect, className }: { id: string; photos: (string | null)[]; aspect: number; className?: string }): React.JSX.Element {
  const t = collageTemplate(id);
  const slots: Slot[] = aspect >= 1 ? t.landscape : t.portrait;
  return (
    <div className={cn('relative overflow-hidden rounded-md bg-[#1b1e29]', className)} style={{ aspectRatio: String(aspect) }}>
      {slots.map((s, i) => {
        const src = photos[i % Math.max(1, photos.length)] ?? null;
        const polaroid = s.polaroid === true;
        const loose = polaroid || s.cut !== undefined;
        return (
          <div
            key={i}
            className={cn('absolute overflow-hidden bg-raised', polaroid && 'bg-[#faf9f5] shadow-md')}
            style={{
              left: `${s.x * 100}%`,
              top: `${s.y * 100}%`,
              width: `${s.w * 100}%`,
              height: `${s.h * 100}%`,
              transform: s.rot ? `rotate(${s.rot}deg)` : undefined,
              clipPath: s.cut ? halfPlane(s.cut, aspect) : undefined,
              padding: polaroid || loose ? 0 : 1,
              boxSizing: 'border-box',
            }}
          >
            <div className={cn(polaroid ? 'absolute inset-x-[7%] bottom-[20%] top-[7%] overflow-hidden' : 'size-full')}>
              {src ? <img src={fileUrl(src)} alt="" draggable={false} className="size-full object-cover" /> : <div className="size-full bg-muted-foreground/20" />}
            </div>
          </div>
        );
      })}
    </div>
  );
}

/** Photos a collage will use, as the server picks them: the chosen scenes, then the photo scenes that follow. */
function pool(clips: Clip[], chosen: string[], count: number): Clip[] {
  const photos = clips.filter((c) => c.kind === 'photo');
  const first = photos.filter((c) => chosen.includes(c.id));
  const last = first[first.length - 1];
  const start = last ? clips.indexOf(last) + 1 : 0;
  const rest = clips.slice(start).filter((c) => c.kind === 'photo' && !first.includes(c));
  const before = clips.slice(0, first[0] ? clips.indexOf(first[0]) : 0).filter((c) => c.kind === 'photo').reverse();
  return [...first, ...rest, ...before].slice(0, count);
}

/** New collage: pick a template and the chosen scenes (or the one on screen and the next ones) become one scene. */
export function CollagePicker({ session, clipIds, onCreated, onClose }: { session: Session; clipIds: string[]; onCreated: (clipId: string) => void; onClose: () => void }): React.JSX.Element {
  useT();
  const { project, preview } = session;
  const film = project.films[0]!;
  const clips = film.tracks.visual;
  const aspect = project.output.width / project.output.height;
  const [busy, setBusy] = useState<string | null>(null);
  const groups = [...new Set(COLLAGE_TEMPLATES.map((t) => t.group))];
  const photos = clips.filter((c) => c.kind === 'photo');

  const make = async (templateId: string): Promise<void> => {
    if (busy) {
      return;
    }
    setBusy(templateId);
    try {
      const base = session.current();
      const reply = await runWorking({ title: tr('overlay.collage.working') }, () => createCollage(base, clipIds, templateId));
      session.adopt(reply.project, base);
      onCreated(reply.clipId);
    } catch (e) {
      toast.error(tr('overlay.collage.failed'), { description: friendlyError(e) });
    } finally {
      setBusy(null);
    }
  };

  return (
    <Shell title={tr('overlay.collage.makeTitle')} subtitle={clipIds.length > 1 ? tr('overlay.collage.withChosen', { count: clipIds.length }) : tr('overlay.collage.withThis')} onClose={onClose}>
      {photos.length === 0 ? <p className="text-sm text-muted-foreground">{tr('overlay.collage.needPhotos')}</p> : null}
      {groups.map((group) => (
        <Section key={group} title={dataLabel('collageGroup', group, group)}>
          <div className="grid grid-cols-2 gap-2">
            {COLLAGE_TEMPLATES.filter((t) => t.group === group).map((t) => {
              const used = pool(clips, clipIds, t.count).map((c) => preview.thumbnails[c.id] ?? null);
              return (
                <button
                  key={t.id}
                  type="button"
                  disabled={photos.length === 0 || busy !== null}
                  onClick={() => void make(t.id)}
                  aria-label={dataLabel('collage', t.id, t.name)}
                  className="group space-y-1.5 rounded-xl p-1.5 text-left transition-[background,transform] duration-150 hover:bg-raised focus-visible:bg-raised disabled:opacity-50"
                >
                  <TemplateThumb id={t.id} photos={used} aspect={aspect} className="w-full ring-1 ring-border transition-shadow group-hover:ring-accent" />
                  <span className="block truncate px-0.5 text-xs text-muted-foreground group-hover:text-foreground">{busy === t.id ? tr('overlay.collage.making') : dataLabel('collage', t.id, t.name)}</span>
                </button>
              );
            })}
          </div>
        </Section>
      ))}
    </Shell>
  );
}

const entrances = (): { value: string; label: string }[] => [
  { value: 'pop', label: tr('overlay.collage.entrancePop') },
  { value: 'fade', label: tr('overlay.collage.entranceFade') },
  { value: 'slide', label: tr('overlay.collage.entranceSlide') },
  { value: 'none', label: tr('overlay.collage.entranceNone') },
];

const backgrounds = (): { value: string; label: string }[] => [
  { value: 'blur', label: tr('overlay.collage.bgBlur') },
  { value: '#101418', label: tr('overlay.collage.bgDark') },
  { value: '#f4f1ea', label: tr('overlay.collage.bgLight') },
];

/** A collage scene selected in the storyboard: template, entrance, background and timing. */
export function CollagePanel({ session, clipId, onClose, onRemove }: { session: Session; clipId: string; onClose: () => void; onRemove: (ids: string[]) => void }): React.JSX.Element | null {
  useT();
  const { project, preview, edit } = session;
  const film = project.films[0]!;
  const clips = film.tracks.visual;
  const clip = clips.find((c) => c.id === clipId);
  const spec = clip?.collage;
  if (!clip || !spec) {
    return null;
  }
  const aspect = project.output.width / project.output.height;
  const index = clips.indexOf(clip);
  const visible = visibleSeconds(film, index);
  const patch = (change: Partial<CollageSpec>): void => edit((p) => mapClip(p, clip.id, (c) => ({ ...c, collage: { ...(c.collage as CollageSpec), ...change } })), { kind: 'none' });
  const thumbs = spec.cells.map((_, i) => preview.thumbnails[`${clip.id}#${i}`] ?? null);
  const setLength = (seconds: number | null): void => {
    edit((p) => mapClip(p, clip.id, (c) => ({ ...c, durationLocked: seconds !== null })), { kind: 'update', options: { durations: { [clip.id]: seconds } } });
  };
  /** Another template keeps the same photos, cycling them when it has more spots. */
  const retemplate = (templateId: string): void => {
    const tpl = collageTemplate(templateId);
    const cells = Array.from({ length: tpl.count }, (_, i) => spec.cells[i % spec.cells.length] as CollageSpec['cells'][number]);
    patch({ template: templateId, cells });
  };
  const current = collageTemplate(spec.template);

  return (
    <Shell title={tr('overlay.collage.title')} subtitle={tr('overlay.collage.subtitle', { name: dataLabel('collage', current.id, current.name), index: index + 1, total: clips.length })} onClose={onClose}>
      <TemplateThumb id={spec.template} photos={thumbs} aspect={aspect} className="w-full ring-1 ring-border" />

      <Section title={tr('overlay.when.length')} hint={tr('overlay.collage.lengthHint')}>
        <SecondsLock label={tr('common.duration')} value={visible} locked={!!clip.durationLocked} min={2} max={20} step={0.5} onCommit={(s) => setLength(s)} onUnlock={() => setLength(null)} />
      </Section>

      <Section title={tr('overlay.collage.entrance')}>
        <div role="group" aria-label={tr('overlay.collage.entrance')} className="grid grid-cols-2 gap-1.5">
          {entrances().map((o) => (
            <button key={o.value} type="button" aria-pressed={spec.entrance === o.value} onClick={() => patch({ entrance: o.value })} className={cn('h-10 rounded-lg border text-sm transition-colors', spec.entrance === o.value ? 'border-accent bg-accent/10 text-accent-text' : 'border-border hover:bg-raised')}>
              {o.label}
            </button>
          ))}
        </div>
      </Section>

      <Section title={tr('overlay.collage.background')}>
        <Segmented label={tr('overlay.collage.background')} className="w-full [&>button]:flex-1" value={backgrounds().some((b) => b.value === spec.background) ? spec.background : 'blur'} onChange={(v) => patch({ background: v })} options={backgrounds()} />
      </Section>

      <Section title={tr('overlay.collage.otherTemplate')} hint={tr('overlay.collage.otherTemplateHint')}>
        <div className="grid grid-cols-3 gap-1.5">
          {COLLAGE_TEMPLATES.map((t) => (
            <button key={t.id} type="button" aria-label={dataLabel('collage', t.id, t.name)} title={dataLabel('collage', t.id, t.name)} aria-pressed={spec.template === t.id} onClick={() => retemplate(t.id)} className={cn('rounded-lg p-1 transition-colors', spec.template === t.id ? 'bg-accent/15 ring-1 ring-accent' : 'hover:bg-raised')}>
              <TemplateThumb id={t.id} photos={thumbs} aspect={aspect} className="w-full" />
            </button>
          ))}
        </div>
      </Section>

      <Section title={tr('overlay.collage.moreOptions')}>
        <SliderRow label={tr('overlay.collage.gap')} value={spec.gap} min={0} max={0.05} step={0.002} format={(v) => f.number(v * 100, 1)} onCommit={(v) => patch({ gap: v })} />
        <SliderRow label={tr('overlay.collage.corners')} value={spec.radius} min={0} max={0.2} step={0.005} format={(v) => f.percent(v * 5)} onCommit={(v) => patch({ radius: v })} />
        <SliderRow label={tr('overlay.collage.zoom')} value={spec.motion} min={0} max={2} step={0.1} format={(v) => (v === 0 ? tr('overlay.collage.still') : f.percent(v))} onCommit={(v) => patch({ motion: v })} />
        <SliderRow label={tr('overlay.collage.pause')} value={spec.stagger} min={0} max={1} step={0.05} format={(v) => tr('common.seconds_short', { value: f.number(v, 1) })} onCommit={(v) => patch({ stagger: v })} />
      </Section>

      <Depth3dSection session={session} clip={clip} />

      <button type="button" onClick={() => onRemove([clip.id])} className="flex h-10 w-full items-center justify-center gap-2 rounded-lg bg-destructive/15 text-sm font-medium text-destructive hover:bg-destructive/25">
        <Trash2 className="size-4" /> {tr('overlay.collage.remove')}
      </button>
      <button type="button" onClick={onClose} className="sr-only">
        {tr('common.close')}
      </button>
    </Shell>
  );
}
