import { Info, Languages, Settings, Sparkles } from 'lucide-react';
import { Tabs } from 'radix-ui';
import * as React from 'react';
import { useEffect, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { Segmented } from '@/components/ui/segmented';
import { Switch } from '@/components/ui/switch';
import { Tip } from '@/components/ui/tooltip';
import { LanguageSelect } from '@/components/LanguageSelect';
import { ModelsSection } from '@/components/ModelsPanel';
import { LICENCE_URL, NOTICES_URL } from '@/lib/about';
import { closeAppSettings, openAppSettings, setAppSettingsSection, useAppSettings, type SettingsSection } from '@/lib/appSettings';
import { useT } from '@/lib/i18n';
import { setThemeChoice, useThemeChoice, type ThemeChoice } from '@/lib/theme';
import { cn } from '@/lib/utils';
import type { DesktopIntegrationStatus, GraphicsInfo } from '../../shared/api';

/** The gear of every screen's header: opens «Ajustes de Muninn». */
export function AppSettingsButton(): React.JSX.Element {
  const { t } = useT();
  return (
    <Tip label={t('settings.app.open')}>
      <Button variant="ghost" size="icon" aria-label={t('settings.app.open')} onClick={() => openAppSettings()} data-testid="app-settings-button">
        <Settings />
      </Button>
    </Tip>
  );
}

/** Version, licence and the third-party notices (where the licences of the extras are listed). */
export function AboutSection(): React.JSX.Element {
  const { t } = useT();
  const [version, setVersion] = useState('');
  useEffect(() => {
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
  return (
    <div className="space-y-3 text-sm" data-testid="about">
      <p>{t('settings.about.version', { version: version || '1.0.0' })}</p>
      <p className="text-muted-foreground">{t('settings.about.licence')}</p>
      <div className="flex flex-wrap gap-2">
        <Button variant="secondary" onClick={() => void open('LICENSE', LICENCE_URL)}>
          {t('settings.about.licenceLink')}
        </Button>
        <Button variant="secondary" onClick={() => void open('THIRD_PARTY_NOTICES.md', NOTICES_URL)}>
          {t('settings.about.noticesLink')}
        </Button>
      </div>
      <p className="text-xs text-muted-foreground">{t('settings.about.noticesHint')}</p>
    </div>
  );
}

function Field({ label, hint, children }: { label: string; hint?: string; children: React.ReactNode }): React.JSX.Element {
  return (
    <div className="space-y-2">
      <div className="text-sm font-medium">{label}</div>
      {children}
      {hint ? <p className="text-xs text-muted-foreground">{hint}</p> : null}
    </div>
  );
}

/** Linux AppImage only: Muninn in the applications menu and the search (the launcher under ~/.local/share). Hidden everywhere else. */
function LauncherField(): React.JSX.Element | null {
  const { t } = useT();
  const [status, setStatus] = useState<DesktopIntegrationStatus | null>(null);
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    let live = true;
    void window.muninn.launcher
      .status()
      .then((s) => live && setStatus(s))
      .catch(() => undefined);
    return () => {
      live = false;
    };
  }, []);
  if (!status?.available) {
    return null;
  }
  const change = async (on: boolean): Promise<void> => {
    setBusy(true);
    try {
      setStatus(await window.muninn.launcher.set(on));
    } finally {
      setBusy(false);
    }
  };
  return (
    <label className="flex items-center justify-between gap-4" data-testid="launcher-field">
      <span>
        <span className="block text-sm font-medium">{t('settings.app.launcher')}</span>
        <span className="block text-xs text-muted-foreground" data-testid="launcher-hint">
          {status.foreign ? t('settings.app.launcherForeign') : t('settings.app.launcherHint')}
        </span>
      </span>
      <Switch checked={status.installed} disabled={busy || status.foreign === true} onCheckedChange={(on) => void change(on)} aria-label={t('settings.app.launcher')} />
    </label>
  );
}

const WINDOWING = { wayland: 'Wayland', xwayland: 'XWayland', x11: 'X11' } as const;

/** Whether the graphics card draws Muninn, which one and through what; a short advice when it does not. */
export function GraphicsField(): React.JSX.Element | null {
  const { t } = useT();
  const [info, setInfo] = useState<GraphicsInfo | null>(null);
  useEffect(() => {
    let live = true;
    void window.muninn
      .graphics()
      .then((g) => live && setInfo(g))
      .catch(() => undefined);
    return () => {
      live = false;
    };
  }, []);
  if (!info) {
    return null;
  }
  const state =
    info.accelerated === null
      ? t('settings.app.graphicsUnknown')
      : info.accelerated
        ? t('settings.app.graphicsGpu', { card: info.card ?? t('settings.app.graphicsUnknownCard') })
        : info.card
          ? t('settings.app.graphicsSoftwareCard', { card: info.card })
          : t('settings.app.graphicsSoftware');
  const advice = info.accelerated !== false ? undefined : t(info.windowing ? 'settings.app.graphicsAdviceLinux' : 'settings.app.graphicsAdvice');
  return (
    <Field label={t('settings.app.graphics')} hint={advice}>
      <p className="text-sm text-muted-foreground" data-testid="graphics-state">
        {info.windowing ? `${state} · ${WINDOWING[info.windowing]}` : state}
      </p>
    </Field>
  );
}

const SECTIONS: { id: SettingsSection; icon: React.ReactNode }[] = [
  { id: 'general', icon: <Languages /> },
  { id: 'extras', icon: <Sparkles /> },
  { id: 'about', icon: <Info /> },
];

/**
 * «Ajustes de Muninn»: the app's own settings, the same from every screen (language and look, the extras, about). What shapes one film
 * stays with the film.
 */
export function AppSettings(): React.JSX.Element {
  const { t } = useT();
  const { open, section } = useAppSettings();
  const theme = useThemeChoice();
  // Ctrl+, (Cmd+, on a Mac) opens it from anywhere, as in most apps.
  useEffect(() => {
    const onKey = (e: KeyboardEvent): void => {
      if ((e.ctrlKey || e.metaKey) && !e.altKey && !e.shiftKey && e.key === ',') {
        e.preventDefault();
        openAppSettings();
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, []);
  const label = (id: SettingsSection): string => t(`settings.app.section.${id}`);
  return (
    <Dialog open={open} onOpenChange={(o) => (o ? undefined : closeAppSettings())}>
      <DialogContent title={t('settings.app.title')} className="flex h-[min(720px,calc(100vh-48px))] w-[min(880px,calc(100vw-48px))] flex-col" bodyClassName="flex min-h-0 flex-1 flex-col" data-testid="app-settings">
        <Tabs.Root value={section} onValueChange={(v) => setAppSettingsSection(v as SettingsSection)} orientation="vertical" className="flex min-h-0 flex-1 flex-col gap-4 sm:flex-row sm:gap-6">
          <Tabs.List aria-label={t('settings.app.title')} className="flex shrink-0 gap-1 sm:w-48 sm:flex-col">
            {SECTIONS.map((s) => (
              <Tabs.Trigger key={s.id} value={s.id} className={cn('flex h-10 items-center gap-2.5 rounded-lg px-3 text-left text-sm font-medium text-muted-foreground transition-colors hover:text-foreground data-[state=active]:bg-raised data-[state=active]:text-foreground [&_svg]:size-4')}>
                {s.icon} {label(s.id)}
              </Tabs.Trigger>
            ))}
          </Tabs.List>
          <div className="-mr-3 min-h-0 flex-1 overflow-y-auto pr-3">
            <Tabs.Content value="general" className="space-y-6 outline-none">
              <Field label={t('settings.language.label')}>
                <LanguageSelect />
              </Field>
              <Field label={t('settings.app.theme')}>
                <Segmented<ThemeChoice>
                  label={t('settings.app.theme')}
                  value={theme}
                  onChange={setThemeChoice}
                  options={[
                    { value: 'light', label: t('settings.app.themeLight') },
                    { value: 'dark', label: t('settings.app.themeDark') },
                    { value: 'system', label: t('settings.app.themeSystem') },
                  ]}
                />
              </Field>
              <LauncherField />
              <GraphicsField />
            </Tabs.Content>
            <Tabs.Content value="extras" className="outline-none">
              <ModelsSection />
            </Tabs.Content>
            <Tabs.Content value="about" className="outline-none">
              <AboutSection />
            </Tabs.Content>
          </div>
        </Tabs.Root>
      </DialogContent>
    </Dialog>
  );
}
