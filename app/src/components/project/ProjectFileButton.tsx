import { FileArchive, FolderOpen, Loader2, Save, X } from 'lucide-react';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { toast } from 'sonner';
import { Tip } from '@/components/ui/tooltip';
import { Button } from '@/components/ui/button';
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { Switch } from '@/components/ui/switch';
import { Progress } from '@/components/ui/progress';
import { formatBytes } from '@/lib/library';
import { isCancelled, rpc, type CallHandle } from '@/lib/rpc';
import type { Project } from '@/lib/types';
import { useT } from '@/lib/i18n';
import { copyFraction, copyName, isPackagePath, type PackageState, packageLines } from '@/lib/projectFile';
import { saveErrorText } from '@/lib/session';

interface Props {
  /** Where the film is saved (null until its first save). */
  path: string | null;
  name: string;
  /** The film as it is now: the size of its photos and videos is shown next to «Incluir las fotos y vídeos». */
  project: Project;
  /** Saves a copy as a `.muninn` (see `Session.saveCopy`); the handle stops it. */
  saveCopy: (target: string, includeMedia: boolean, onProgress?: (done: number, total: number) => void) => CallHandle<unknown>;
  /** What opening the `.muninn` said about its photos and videos: kept in a line here for as long as the film is open (R3-5). */
  packageState?: PackageState | null;
}

/**
 * Where the film is saved and «Guardar una copia…»: a `.muninn` with the undo history, and with the photos and videos inside when they are asked
 * for (to take it to another computer). The editor goes on with its own file.
 */
export function ProjectFileButton({ path, name, project, saveCopy, packageState }: Props): React.JSX.Element {
  const { t } = useT();
  const [includeMedia, setIncludeMedia] = useState(false);
  const [saving, setSaving] = useState(false);
  const [progress, setProgress] = useState<{ done: number; total: number } | null>(null);
  const [mediaBytes, setMediaBytes] = useState<number | null>(null);
  const call = useRef<CallHandle<unknown> | null>(null);

  // the size of the photos and videos, asked for when the switch is turned on (the film can change while the panel is open)
  useEffect(() => {
    if (!includeMedia) {
      return;
    }
    let live = true;
    rpc<{ bytes: number }>('project.mediaSize', { project })
      .promise.then((r) => live && setMediaBytes(r.bytes))
      .catch(() => live && setMediaBytes(null));
    return () => {
      live = false;
    };
  }, [includeMedia, project]);

  const copy = async (): Promise<void> => {
    const target = await window.muninn.pickProjectSavePath(copyName(name, t('editor.projectFile.copyName')), true);
    if (!target) {
      return;
    }
    setSaving(true);
    setProgress(null);
    try {
      const handle = saveCopy(target, includeMedia, (done, total) => setProgress({ done, total }));
      call.current = handle;
      await handle.promise;
      toast(includeMedia ? t('editor.projectFile.savedWithMedia') : t('editor.projectFile.saved'), {
        description: target,
        action: { label: t('editor.projectFile.show'), onClick: () => window.muninn.showInFolder(target) },
      });
    } catch (e) {
      if (isCancelled(e)) {
        toast(t('editor.projectFile.cancelled'));
      } else {
        toast.error(t('editor.projectFile.failed'), { description: saveErrorText(e) });
      }
    } finally {
      call.current = null;
      setSaving(false);
      setProgress(null);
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
            {packageLines(packageState).map((line) => (
              <p key={line.key} role="status" className="rounded-md bg-destructive/10 px-2 py-1.5 text-xs text-destructive" data-testid="project-file-status">
                {t(line.key, line.count === undefined ? undefined : { count: line.count })}
              </p>
            ))}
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
              {includeMedia && mediaBytes !== null ? t('editor.projectFile.includeMediaSize', { size: formatBytes(mediaBytes) }) : t('editor.projectFile.includeMediaHint')}
            </span>
          </span>
        </label>
        {saving && progress && progress.total > 0 ? (
          <div className="space-y-1" data-testid="project-copy-progress">
            <Progress value={copyFraction(progress.done, progress.total)} label={t('editor.projectFile.saving')} />
            <p className="text-xs text-muted-foreground">{t('editor.projectFile.progress', { done: formatBytes(progress.done), total: formatBytes(progress.total) })}</p>
          </div>
        ) : null}
        <div className="flex gap-2">
          <Button className="flex-1" variant="outline" disabled={saving} onClick={() => void copy()}>
            {saving ? <Loader2 className="animate-spin" /> : <Save />}
            {saving ? t('editor.projectFile.saving') : t('editor.projectFile.saveCopy')}
          </Button>
          {saving ? (
            <Button variant="ghost" onClick={() => call.current?.cancel()}>
              <X />
              {t('editor.projectFile.cancel')}
            </Button>
          ) : null}
        </div>
      </PopoverContent>
    </Popover>
  );
}
