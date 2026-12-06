import * as React from 'react';
import { Input } from '@/components/ui/input';
import { Select } from '@/components/ui/select';
import { Segmented } from '@/components/ui/segmented';
import { Switch } from '@/components/ui/switch';
import { Button } from '@/components/ui/button';
import { TRANSITION_FAMILIES, transitionLabel } from '@/lib/edit';
import { t, useT } from '@/lib/i18n';
import { LanguageSelect } from '@/components/LanguageSelect';
import { prefState, togglePref, useTransitionPrefs, type PrefState } from '@/lib/transitionPrefs';
import type { MotionMode, Style, TimeSetting } from '@/lib/types';
import { X } from 'lucide-react';
import { ModelsSection } from '@/components/ModelsPanel';
import { LICENCE_URL, NOTICES_URL } from '@/lib/about';

export interface Settings {
  style: Style;
  photoSeconds: TimeSetting;
  transitionSeconds: TimeSetting;
  intro: boolean;
  seed: number;
  /** Film theme id (Viaje, Boda...), or null to let Muninn choose. */
  theme: string | null;
  /** What the film does with its motion photos. */
  motionPhotos: MotionMode;
}

export const DEFAULT_SETTINGS: Settings = { style: 'soft', photoSeconds: 'auto', transitionSeconds: 'auto', intro: true, seed: 1, theme: null, motionPhotos: 'still' };

function TimeField({ label, value, onChange, hint, fixedDefault }: { label: string; value: TimeSetting; onChange: (v: TimeSetting) => void; hint: string | null; fixedDefault: number }): React.JSX.Element {
  const { t } = useT();
  const fixed = value !== 'auto';
  return (
    <div className="space-y-2">
      <div className="text-sm font-medium">{label}</div>
      <div className="flex items-center gap-3">
        <Segmented
          label={label}
          value={fixed ? 'fixed' : 'auto'}
          onChange={(v) => onChange(v === 'auto' ? 'auto' : fixed ? value : fixedDefault)}
          options={[
            { value: 'auto', label: t('settings.time.auto') },
            { value: 'fixed', label: t('settings.time.fixed') },
          ]}
        />
        {fixed ? (
          <div className="flex items-center gap-2">
            <Input
              type="number"
              min={0}
              step={0.5}
              value={value}
              aria-label={t('settings.time.secondsLabel', { label })}
              onChange={(e) => {
                const n = Number(e.target.value);
                onChange(Number.isFinite(n) && n >= 0 ? n : 0);
              }}
            />
            <span className="text-sm text-muted-foreground">{t('settings.time.seconds')}</span>
          </div>
        ) : null}
      </div>
      {hint ? <p className="text-xs text-muted-foreground">{hint}</p> : null}
    </div>
  );
}

/** One-line summary for the fold title. */
export function transitionPrefsSummary(favourite: number, banned: number): string {
  if (favourite + banned === 0) {
    return t('settings.transitions.none');
  }
  const parts = [favourite > 0 ? t('settings.transitions.favourites', { count: favourite }) : '', banned > 0 ? t('settings.transitions.banned', { count: banned }) : ''];
  return parts.filter(Boolean).join(' · ');
}

/** Global (all projects) favourite and banned transitions for the automatic pick, by family; single ones are listed below. */
export function TransitionPrefsSection(): React.JSX.Element {
  const { t } = useT();
  const [prefs, setPrefs] = useTransitionPrefs();
  const setFamily = (family: string, to: PrefState): void => {
    let next = { favourite: prefs.favourite.filter((k) => k !== family), banned: prefs.banned.filter((k) => k !== family) };
    if (to !== 'none') {
      next = togglePref(next, family, to);
    }
    setPrefs(next);
  };
  const singles = [...prefs.favourite.map((k) => ({ k, kind: 'favourite' as const })), ...prefs.banned.map((k) => ({ k, kind: 'banned' as const }))].filter((x) => !(TRANSITION_FAMILIES as readonly string[]).includes(x.k));
  const empty = prefs.favourite.length === 0 && prefs.banned.length === 0;
  return (
    <div className="space-y-2" data-testid="transition-prefs">
      <p className="text-xs text-muted-foreground">{t('settings.transitions.intro')}</p>
      <div className="space-y-1.5">
        {TRANSITION_FAMILIES.map((family) => (
          <div key={family} className="flex items-center justify-between gap-3">
            <span className="min-w-0 truncate text-[13px]">{family}</span>
            <Segmented
              label={t('settings.transitions.randomLabel', { family })}
              className="shrink-0 [&>button]:px-1.5 [&>button]:text-xs"
              value={prefState(prefs, family)}
              onChange={(v) => setFamily(family, v as PrefState)}
              options={[
                { value: 'none', label: t('settings.transitions.normal') },
                { value: 'favourite', label: t('settings.transitions.favourite') },
                { value: 'banned', label: t('settings.transitions.bannedOne') },
              ]}
            />
          </div>
        ))}
      </div>
      <Button variant="secondary" className="w-full" disabled={empty} onClick={() => setPrefs({ favourite: [], banned: [] })}>
        {t('common.reset')}
      </Button>
      {singles.length > 0 ? (
        <ul className="flex flex-wrap gap-1.5 pt-1" aria-label={t('settings.transitions.single')}>
          {singles.map(({ k, kind }) => (
            <li key={`${kind}-${k}`} className="inline-flex h-8 items-center gap-1 rounded-full border border-border pl-3 pr-1 text-xs">
              {t(kind === 'favourite' ? 'settings.transitions.favouriteEntry' : 'settings.transitions.bannedEntry', { name: transitionLabel(k) })}
              <button type="button" aria-label={t('settings.transitions.removeEntry', { name: transitionLabel(k) })} onClick={() => setPrefs(togglePref(prefs, k, kind))} className="grid size-6 place-items-center rounded-full text-muted-foreground hover:text-foreground">
                <X className="size-3.5" aria-hidden />
              </button>
            </li>
          ))}
        </ul>
      ) : null}
    </div>
  );
}

/** Version, licence and the link to the third-party notices. */
function AboutSection(): React.JSX.Element {
  const { t } = useT();
  const [version, setVersion] = React.useState('');
  React.useEffect(() => {
    let alive = true;
    void window.muninn.appInfo().then((info) => alive && setVersion(info.version)).catch(() => undefined);
    return () => {
      alive = false;
    };
  }, []);
  // The copy shipped with the app first (it matches this build); the repository's web copy when there is none.
  const open = async (name: 'LICENSE' | 'THIRD_PARTY_NOTICES.md', url: string): Promise<void> => {
    const opened = await window.muninn.openLegal(name).catch(() => false);
    if (!opened) {
      window.muninn.openExternal(url);
    }
  };
  const link = (name: 'LICENSE' | 'THIRD_PARTY_NOTICES.md', url: string, label: string): React.JSX.Element => (
    <button type="button" className="underline underline-offset-2 hover:text-foreground" onClick={() => void open(name, url)}>
      {label}
    </button>
  );
  return (
    <div className="space-y-1 border-t border-border pt-4 text-xs text-muted-foreground" data-testid="about">
      <div className="text-sm font-medium text-foreground">{t('settings.about.title')}</div>
      <p>{t('settings.about.version', { version: version || '1.0.0' })}</p>
      <p>{t('settings.about.licence')}</p>
      <p className="flex flex-wrap gap-x-3">
        {link('LICENSE', LICENCE_URL, t('settings.about.licenceLink'))}
        {link('THIRD_PARTY_NOTICES.md', NOTICES_URL, t('settings.about.noticesLink'))}
      </p>
    </div>
  );
}

export function SettingsPanel({ value, onChange, themeName }: { value: Settings; onChange: (s: Settings) => void; themeName?: string | null }): React.JSX.Element {
  const { t } = useT();
  const set = <K extends keyof Settings>(k: K, v: Settings[K]): void => onChange({ ...value, [k]: v });
  return (
    <div className="w-[min(460px,calc(100vw-64px))] space-y-5">
      <div className="space-y-2">
        <div className="text-sm font-medium">{t('settings.pace.title')}</div>
        <div className={themeName ? 'pointer-events-none opacity-45' : undefined} aria-disabled={themeName ? true : undefined}>
        <Segmented
          label={t('settings.pace.styleLabel')}
          value={value.style}
          onChange={(v) => set('style', v)}
          options={[
            { value: 'soft', label: t('settings.pace.calm') },
            { value: 'travel', label: t('settings.pace.normal') },
            { value: 'energetic', label: t('settings.pace.lively') },
          ]}
        />
        </div>
        <p className="text-xs text-muted-foreground">{themeName ? t('settings.pace.decidedByTheme', { name: themeName }) : t(`settings.style.${value.style}`)}</p>
      </div>
      <TimeField label={t('settings.photoTime.label')} fixedDefault={4} value={value.photoSeconds} onChange={(v) => set('photoSeconds', v)} hint={value.photoSeconds === 'auto' ? t('settings.photoTime.autoHint') : null} />
      <TimeField label={t('settings.transitionTime.label')} fixedDefault={1.5} value={value.transitionSeconds} onChange={(v) => set('transitionSeconds', v)} hint={value.transitionSeconds === 0 ? t('settings.transitionTime.zeroHint') : value.transitionSeconds === 'auto' ? t('settings.transitionTime.autoHint') : null} />
      <label className="flex items-center justify-between gap-4">
        <span>
          <span className="block text-sm font-medium">{t('settings.intro.title')}</span>
          <span className="block text-xs text-muted-foreground">{t('settings.intro.hint')}</span>
        </span>
        <Switch checked={value.intro} onCheckedChange={(v) => set('intro', v)} aria-label={t('settings.intro.title')} />
      </label>
      <div className="space-y-2">
        <div className="text-sm font-medium">{t('settings.motion.title')}</div>
        <Segmented
          label={t('settings.motion.title')}
          className="w-full [&>button]:flex-1"
          value={value.motionPhotos}
          onChange={(v) => set('motionPhotos', v)}
          options={[
            { value: 'still', label: t('settings.motion.still') },
            { value: 'motion', label: t('inspector.motion.motion') },
            { value: 'motion-still', label: t('inspector.motion.motionStill') },
          ]}
        />
        <p className="text-xs text-muted-foreground">{t('settings.motion.hint')}</p>
      </div>
      <div className="space-y-2">
        <div className="text-sm font-medium">{t('settings.language.label')}</div>
        <LanguageSelect />
      </div>
      <div className="space-y-2 border-t border-border pt-4">
        <div className="text-sm font-medium">{t('models.title')}</div>
        <ModelsSection />
      </div>
      <AboutSection />
    </div>
  );
}
