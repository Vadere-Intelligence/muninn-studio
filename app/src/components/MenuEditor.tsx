import { ChevronDown, ImagePlus, Music2, Sparkles, X } from 'lucide-react';
import * as React from 'react';
import { useEffect, useMemo, useState } from 'react';
import { MenuSimulator } from '@/components/MenuSimulator';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { Select } from '@/components/ui/select';
import { Skeleton } from '@/components/ui/skeleton';
import { Switch } from '@/components/ui/switch';
import { cleanMenu, fileName, loadThemes, type MenuCustomization, type MenuPage, type MenuPreviewReply, type MenuTheme } from '@/lib/disc';
import { songTitle } from '@/lib/format';
import { useT } from '@/lib/i18n';
import { errorMessage, rpc, type CallHandle } from '@/lib/rpc';
import { cn } from '@/lib/utils';

const NO_SONG = 'none';
const OTHER_SONG = '__other';

/** A little drawing of the template made of its own colours: no pictures to load, so the row appears at once. */
function TemplateCard({ theme, selected, onPick }: { theme: MenuTheme; selected: boolean; onPick: () => void }): React.JSX.Element {
  const { t } = useT();
  const c = theme.colors;
  const ref = React.useRef<HTMLButtonElement>(null);
  // The row scrolls: a template chosen for you (the film's theme) has to be in view when the step opens.
  React.useEffect(() => {
    if (selected) {
      ref.current?.scrollIntoView?.({ inline: 'nearest', block: 'nearest' });
    }
  }, [selected]);
  const align = theme.layout === 'center' || theme.layout === 'cards' ? 'items-center' : theme.layout === 'right' ? 'items-end' : 'items-start';
  return (
    <button
      ref={ref}
      type="button"
      role="radio"
      aria-checked={selected}
      aria-label={t('export.menu.templateLabel', { name: theme.name, description: theme.description })}
      onClick={onPick}
      className={cn('group flex w-[176px] shrink-0 items-center gap-3 rounded-xl p-1.5 text-left transition-colors', selected ? 'bg-raised shadow-[0_0_0_1.5px_var(--accent)]' : 'hover:bg-raised/60')}
    >
      <div className="relative h-[41px] w-[72px] shrink-0 overflow-hidden rounded-md">
      <div className="absolute left-0 top-0 aspect-video w-[132px] origin-top-left scale-[0.545] overflow-hidden rounded-lg" style={{ background: `linear-gradient(150deg, ${c.top}, ${c.bottom})` }}>
        {theme.decor === 'cinema' ? (
          <>
            <span className="absolute inset-x-0 top-0 h-[10%] bg-black" />
            <span className="absolute inset-x-0 bottom-0 h-[10%] bg-black" />
          </>
        ) : null}
        {theme.decor === 'frame' ? <span className="absolute inset-[9%] rounded-[2px] border" style={{ borderColor: c.accent }} /> : null}
        {theme.decor === 'sunset' ? <span className="absolute right-[12%] top-[14%] size-[34%] rounded-full" style={{ background: `radial-gradient(${c.accent}, transparent 70%)` }} /> : null}
        {theme.decor === 'snow' ? <span className="absolute inset-0 opacity-70" style={{ backgroundImage: 'radial-gradient(circle, #fff 0 1px, transparent 1.5px)', backgroundSize: '14px 11px' }} /> : null}
        {theme.decor === 'bokeh' ? <span className="absolute -right-2 top-2 size-8 rounded-full opacity-40 blur-[2px]" style={{ background: c.accent }} /> : null}
        <div className={cn('absolute inset-0 flex flex-col justify-center gap-[5px] px-[14%]', align)}>
          <span className="h-[5px] w-[46%] rounded-full" style={{ background: c.text }} />
          <span className="h-[3px] w-[28%] rounded-full opacity-60" style={{ background: c.muted }} />
          {theme.layout === 'cards' ? (
            <span className="mt-1 flex gap-1">
              <span className="h-3.5 w-6 rounded-[2px] bg-white/70" />
              <span className="h-3.5 w-6 rounded-[2px] bg-white/70" />
            </span>
          ) : (
            <span className={cn('mt-1 flex flex-col gap-[4px]', align)}>
              {[0, 1, 2].map((i) => (
                <span key={i} className="flex items-center gap-1">
                  {i === 0 ? <span className="size-[5px] rotate-45" style={{ background: c.highlight }} /> : null}
                  <span className="h-[3px] rounded-full opacity-80" style={{ width: 26 - i * 4, background: c.text }} />
                </span>
              ))}
            </span>
          )}
        </div>
      </div>
      </div>
      <div className="min-w-0 truncate pr-1 text-sm font-medium">{theme.name}</div>
    </button>
  );
}

function Field({ label, children, hint }: { label: string; children: React.ReactNode; hint?: string }): React.JSX.Element {
  return (
    <label className="block space-y-1.5">
      <span className="text-xs font-medium text-muted-foreground">{label}</span>
      {children}
      {hint ? <span className="block text-xs text-muted-foreground">{hint}</span> : null}
    </label>
  );
}

/** Menu step of a disc: template row, a live preview that behaves like the disc's remote, and the details behind «Personalizar». */
export function MenuEditor({
  films,
  title,
  value,
  onChange,
  format,
  songs,
  songTitles,
  filmNames,
}: {
  films: unknown[];
  title: string;
  value: MenuCustomization;
  onChange: (value: MenuCustomization) => void;
  format: 'bd' | 'uhd' | 'dvd';
  songs: string[];
  /** File -> the song's title: the menu music is chosen by title, never by file name. */
  songTitles?: Record<string, string>;
  filmNames: string[];
}): React.JSX.Element {
  const { t } = useT();
  const [themes, setThemes] = useState<MenuTheme[]>([]);
  const [preview, setPreview] = useState<MenuPreviewReply | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);
  const [open, setOpen] = useState(false);
  const [focused, setFocused] = useState<{ page: MenuPage; id: string } | null>(null);

  useEffect(() => {
    void loadThemes(() => rpc<{ themes: MenuTheme[] }>('disc.themes', {}).promise)
      .then(setThemes)
      .catch((e) => setError(errorMessage(e)));
  }, []);

  const request = useMemo(() => JSON.stringify({ films, title, menu: cleanMenu({ ...value, animated: false }) }), [films, title, value]);
  useEffect(() => {
    let alive = true;
    setLoading(true);
    let call: CallHandle<unknown> | null = null;
    const timer = window.setTimeout(() => {
      const params = JSON.parse(request) as unknown;
      const drawing = rpc<MenuPreviewReply>('disc.menuPreview', params);
      call = drawing;
      drawing.promise
        .then((r) => {
          if (alive) {
            setPreview(r);
            setError(null);
          }
        })
        .catch((e) => alive && setError(errorMessage(e)))
        .finally(() => alive && setLoading(false));
    }, 280);
    return () => {
      alive = false;
      window.clearTimeout(timer);
      call?.cancel();
    };
  }, [request]);

  const set = (patch: Partial<MenuCustomization>): void => onChange({ ...value, ...patch });
  const setLabel = (key: string, text: string): void => onChange({ ...value, labels: { ...(value.labels ?? {}), [key]: text } });
  const canMove = format === 'bd';
  const chapterButton = focused?.page.buttons.find((b) => b.id === focused.id && b.role === 'chapter');

  const pickBackground = async (): Promise<void> => {
    const file = await window.muninn.pickFile('image');
    if (file) {
      set({ backgroundImage: file });
    }
  };
  const pickMusic = async (): Promise<void> => {
    const file = await window.muninn.pickFile('audio');
    if (file) {
      set({ musicFile: file });
    }
  };
  const pickChapterImage = async (): Promise<void> => {
    const file = await window.muninn.pickFile('image');
    if (file && chapterButton?.contentRef) {
      set({ chapterImages: { ...(value.chapterImages ?? {}), [chapterButton.contentRef]: file } });
    }
  };

  const labels = value.labels ?? {};
  // The preview keeps its whole height in view (with its page buttons and the keys below it): its width follows the room there is, and
  // only the «Personalizar» column scrolls, so a change is always seen as it is made.
  const previewWidth = 'min(100cqw, calc((100cqh - 104px) * 16 / 9))';
  return (
    <div className="flex min-h-0 flex-1 flex-col gap-4">
      <div role="radiogroup" aria-label={t('export.menu.templatesLabel')} className="-mx-1 flex shrink-0 gap-1.5 overflow-x-auto px-1 pb-1 pt-0.5">
        {themes.map((th) => (
          <TemplateCard key={th.id} theme={th} selected={th.id === value.template} onPick={() => set({ template: th.id })} />
        ))}
        {themes.length === 0
          ? [0, 1, 2, 3, 4, 5].map((i) => <Skeleton key={i} className="h-[53px] w-[176px] shrink-0 rounded-xl" />)
          : null}
      </div>

      <div className="grid min-h-0 flex-1 grid-rows-[minmax(0,1fr)] gap-6 lg:grid-cols-[minmax(0,1fr)_290px]">
        <div className={cn('min-h-[280px] w-full min-w-0 transition-opacity [container-type:size]', loading ? 'opacity-70 delay-300' : 'opacity-100')} aria-busy={loading}>
          <div className="mx-auto" style={{ width: previewWidth }}>
            {preview ? (
              <MenuSimulator pages={preview.pages} theme={preview.theme} filmNames={filmNames} onFocus={(page, id) => setFocused({ page, id })} />
            ) : (
              <div className="relative grid aspect-video place-items-center overflow-hidden rounded-xl bg-raised text-sm text-muted-foreground" role="status">
                {error ? null : <Skeleton className="absolute inset-0 rounded-none" />}
                {error ? <span className="px-6 text-center text-destructive">{error}</span> : <span className="relative">{t('export.menu.drawing')}</span>}
              </div>
            )}
            {preview && preview.problems.length > 0 ? <p className="mt-2 text-xs text-destructive">{preview.problems.join(' · ')}</p> : null}
            {error && preview ? <p className="mt-2 text-xs text-destructive">{error}</p> : null}
          </div>
        </div>

        <div className="-mr-2 min-h-0 w-full space-y-3 overflow-y-auto pr-2 lg:w-[298px]" data-testid="menu-customise-column">
          <Button variant="secondary" className="w-full justify-between" aria-expanded={open} onClick={() => setOpen((o) => !o)}>
            <span className="flex items-center gap-2">
              <Sparkles /> {t('export.menu.customise')}
            </span>
            <ChevronDown className={cn('transition-transform', open ? 'rotate-180' : '')} />
          </Button>
          {open ? (
            <div className="space-y-4 rounded-xl border border-border p-3.5">
              <Field label={t('export.menu.fieldTitle')} hint={(value.title?.trim() || title).length > 30 ? t('export.menu.titleLong') : undefined}>
                <Input className="w-full" value={value.title ?? ''} placeholder={title} onChange={(e) => set({ title: e.target.value })} />
              </Field>
              <Field label={t('export.menu.fieldSubtitle')}>
                <Input className="w-full" value={value.subtitle ?? ''} placeholder={preview?.summary ?? ''} onChange={(e) => set({ subtitle: e.target.value })} />
              </Field>
              {films.length > 1 ? (
                <Field label={t('export.menu.fieldPlayAll')}>
                  <Input className="w-full" value={labels.play_all ?? ''} placeholder={t('export.menu.defaultPlayAll')} onChange={(e) => setLabel('play_all', e.target.value)} />
                </Field>
              ) : null}
              <Field label={t('export.menu.fieldChapters')}>
                <Input className="w-full" value={labels.chapters ?? ''} placeholder={t('export.menu.defaultChapters')} onChange={(e) => setLabel('chapters', e.target.value)} />
              </Field>
              <Field label={t('export.menu.fieldAudio')} hint={t('export.menu.fieldAudioHint')}>
                <Input className="w-full" value={labels.audio ?? ''} placeholder={t('export.menu.defaultAudio')} onChange={(e) => setLabel('audio', e.target.value)} />
              </Field>
              <div className="space-y-1.5">
                <div className="text-xs font-medium text-muted-foreground">{t('export.menu.backgroundPhoto')}</div>
                <div className="flex items-center gap-2">
                  <Button variant="secondary" onClick={() => void pickBackground()}>
                    <ImagePlus /> {value.backgroundImage ? t('export.menu.change') : t('export.menu.choosePhoto')}
                  </Button>
                  {value.backgroundImage ? (
                    <>
                      <span className="min-w-0 flex-1 truncate text-xs text-muted-foreground">{fileName(value.backgroundImage)}</span>
                      <button type="button" aria-label={t('export.menu.removeBackground')} onClick={() => set({ backgroundImage: null })} className="grid size-6 place-items-center rounded text-muted-foreground hover:text-destructive">
                        <X className="size-3.5" />
                      </button>
                    </>
                  ) : null}
                </div>
              </div>
              <div className="space-y-2">
                <div className="flex items-center justify-between gap-3">
                  <div>
                    <div className="text-sm font-medium">{t('export.menu.movingBackground')}</div>
                    <div className="text-xs text-muted-foreground">{canMove ? t('export.menu.movingBackgroundHint') : t('export.menu.movingBackgroundOnlyBd')}</div>
                  </div>
                  <Switch checked={!!value.animated && canMove} disabled={!canMove} aria-label={t('export.menu.movingBackground')} onCheckedChange={(v) => set({ animated: v })} />
                </div>
                {value.animated && canMove ? (
                  <div className="space-y-1.5">
                    <div className="flex items-center gap-1.5 text-xs font-medium text-muted-foreground">
                      <Music2 className="size-3.5" /> {t('export.menu.music')}
                    </div>
                    <Select<string>
                      label={t('export.menu.music')}
                      className="w-full"
                      value={songs.includes(value.musicFile ?? '') ? (value.musicFile as string) : value.musicFile ? OTHER_SONG : NO_SONG}
                      onChange={(v) => (v === OTHER_SONG ? void pickMusic() : set({ musicFile: v === NO_SONG ? null : v }))}
                      options={[
                        { value: NO_SONG, label: t('export.menu.noMusic') },
                        ...songs.map((song) => ({ value: song, label: songTitles?.[song] ?? songTitle(song) })),
                        { value: OTHER_SONG, label: value.musicFile && !songs.includes(value.musicFile) ? songTitle(value.musicFile) : t('export.menu.otherSong') },
                      ]}
                    />
                  </div>
                ) : null}
              </div>
              <div className="space-y-1.5 border-t border-border pt-3">
                <div className="text-xs font-medium text-muted-foreground">{t('export.menu.chapterImage')}</div>
                {chapterButton ? (
                  <div className="flex items-center gap-2">
                    <Button variant="secondary" onClick={() => void pickChapterImage()}>
                      <ImagePlus /> {t('export.menu.changeChapter', { name: chapterButton.label.replace(/^\d+\.\s*/, '') })}
                    </Button>
                    {value.chapterImages?.[chapterButton.contentRef ?? ''] ? (
                      <button type="button" aria-label={t('export.menu.restoreImage')} onClick={() => set({ chapterImages: Object.fromEntries(Object.entries(value.chapterImages ?? {}).filter(([k]) => k !== chapterButton.contentRef)) })} className="grid size-6 place-items-center rounded text-muted-foreground hover:text-destructive">
                        <X className="size-3.5" />
                      </button>
                    ) : null}
                  </div>
                ) : (
                  <p className="text-xs text-muted-foreground">{t('export.menu.chapterPageHint')}</p>
                )}
              </div>
            </div>
          ) : (
            <p className="text-xs text-muted-foreground">{t('export.menu.tryKeys')}</p>
          )}
        </div>
      </div>
    </div>
  );
}
