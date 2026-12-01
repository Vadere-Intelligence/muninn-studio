def sub(path, old, new, count=1):
    s = open(path).read()
    if old not in s:
        raise SystemExit(f"NOT FOUND in {path}: {old[:60]}")
    s = s.replace(old, new, count)
    open(path, 'w').write(s)

p = 'app/src/screens/Start.tsx'
sub(p, "import { ThemeToggle } from '@/components/ThemeToggle';", "import { ThemePicker } from '@/components/ThemePicker';\nimport { ThemeToggle } from '@/components/ThemeToggle';")
sub(p, "import type { Theme } from '@/lib/theme';", "import type { Theme } from '@/lib/theme';\nimport { useThemes } from '@/lib/themes';")
sub(p, "  const [settings, setSettings] = useState<Settings>(DEFAULT_SETTINGS);", "  const [settings, setSettings] = useState<Settings>(DEFAULT_SETTINGS);\n  const themes = useThemes();")
sub(p, """    onCreate({
      mediaFolder: folder,
      songs,
      style: settings.style,""", """    const theme = themes.find((t) => t.id === settings.theme) ?? null;
    onCreate({
      mediaFolder: folder,
      songs,
      style: theme?.style ?? settings.style,
      theme: theme?.id ?? null,""")
sub(p, """        <div className="flex items-center justify-between gap-4">
          <Popover>""", """        {themes.length > 0 ? (
          <section aria-label="Estilo de la película" className="min-w-0">
            <div className="mb-1 flex items-baseline gap-3">
              <h2 className="font-display text-lg font-semibold tracking-tight">Elige un estilo</h2>
              <span className="text-sm text-muted-foreground">{themes.find((t) => t.id === settings.theme)?.blurb ?? 'Opcional. Cambia el ritmo, los rótulos y los colores.'}</span>
            </div>
            <ThemePicker themes={themes} value={settings.theme} onChange={(id) => setSettings((s) => ({ ...s, theme: id }))} />
          </section>
        ) : null}

        <div className="flex items-center justify-between gap-4">
          <Popover>""")
sub(p, "className=\"group relative block aspect-video max-h-[46vh] w-full", "className=\"group relative block aspect-video max-h-[38vh] w-full")
p = 'app/src/components/SettingsPanel.tsx'
sub(p, "  intro: boolean;\n  seed: number;\n}", "  intro: boolean;\n  seed: number;\n  /** Film theme id (Viaje, Boda...), or null to let Muninn choose. */\n  theme: string | null;\n}")
sub(p, "intro: true, seed: 1 };", "intro: true, seed: 1, theme: null };")
