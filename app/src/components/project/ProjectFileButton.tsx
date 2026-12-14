import { FileArchive, FolderOpen, Loader2, Save } from 'lucide-react';
import * as React from 'react';
import { useState } from 'react';
import { toast } from 'sonner';
import { Tip } from '@/components/ui/tooltip';
import { Button } from '@/components/ui/button';
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { Switch } from '@/components/ui/switch';
import { useT } from '@/lib/i18n';
import { copyName, isPackagePath } from '@/lib/projectFile';
import { saveErrorText } from '@/lib/session';

interface Props {
  /** Where the film is saved (null until its first save). */
  path: string | null;
  name: string;
  /** Saves a copy as a `.muninn` (see `Session.saveCopy`). */
  saveCopy: (target: string, includeMedia: boolean) => Promise<void>;
}

/**
 * Where the film is saved and «Guardar una copia…»: a `.muninn` with the undo history, and with the photos and videos inside when they are asked
 * for (to take it to another computer). The editor goes on with its own file.
 */
export function ProjectFileButton({ path, name, saveCopy }: Props): React.JSX.Element {
  const { t } = useT();
  const [includeMedia, setIncludeMedia] = useState(false);
  const [saving, setSaving] = useState(false);

  const copy = async (): Promise<void> => {
    const target = await window.muninn.pickProjectSavePath(copyName(name, t('editor.projectFile.copyName')), true);
    if (!target) {
      return;
    }
    setSaving(true);
    try {
      await saveCopy(target, includeMedia);
      toast(includeMedia ? t('editor.projectFile.savedWithMedia') : t('editor.projectFile.saved'), {
        description: target,
        action: { label: t('editor.projectFile.show'), onClick: () => window.muninn.showInFolder(target) },
      });
    } catch (e) {
      toast.error(t('editor.projectFile.failed'), { description: saveErrorText(e) });
    } finally {
      setSaving(false);
    }
  };

  return (
    <Popover>
      <Tip label={t('editor.projectFile.button')}>
        <PopoverTrigger asChild>
          <Button variant="ghost" size="icon" aria-label={t('editor.projectFile.button')}>
            <FileArchive />
          </Button>
        </PopoverTrigger>
      </Tip>
      <PopoverContent align="start" className="w-[380px] space-y-3 p-4" aria-label={t('editor.projectFile.title')}>
        <h2 className="text-sm font-semibold">{t('editor.projectFile.title')}</h2>
        {path ? (
          <>
            <p className="text-xs text-muted-foreground">{isPackagePath(path) ? t('editor.projectFile.package') : t('editor.projectFile.legacy')}</p>
            <div className="flex items-start gap-2">
              <code className="min-w-0 flex-1 select-text break-all rounded bg-raised px-2 py-1 text-xs">{path}</code>
              <Tip label={t('editor.projectFile.show')}>
                <Button variant="ghost" size="icon" aria-label={t('editor.projectFile.show')} onClick={() => window.muninn.showInFolder(path)}>
                  <FolderOpen />
                </Button>
              </Tip>
            </div>
          </>
        ) : (
          <p className="text-xs text-muted-foreground">{t('editor.projectFile.notYet')}</p>
        )}
        <label className="flex items-start gap-3 text-sm">
          <Switch checked={includeMedia} onCheckedChange={setIncludeMedia} aria-describedby="project-file-media-hint" />
          <span>
            {t('editor.projectFile.includeMedia')}
            <span id="project-file-media-hint" className="block text-xs text-muted-foreground">
              {t('editor.projectFile.includeMediaHint')}
            </span>
          </span>
        </label>
        <Button className="w-full" variant="outline" disabled={saving} onClick={() => void copy()}>
          {saving ? <Loader2 className="animate-spin" /> : <Save />}
          {saving ? t('editor.projectFile.saving') : t('editor.projectFile.saveCopy')}
        </Button>
      </PopoverContent>
    </Popover>
  );
}
