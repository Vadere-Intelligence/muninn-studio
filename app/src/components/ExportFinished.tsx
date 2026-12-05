import { Disc3, FolderOpen, Play, Printer } from 'lucide-react';
import * as React from 'react';
import { useEffect, useState } from 'react';
import { toast } from 'sonner';
import { filmSeconds } from '@/components/ExtrasPanel';
import { folderOf, PanelShell, sizeLabel } from '@/components/ExportShell';
import { Button } from '@/components/ui/button';
import { clock } from '@/lib/format';
import { useT } from '@/lib/i18n';
import { fileUrl, rpc } from '@/lib/rpc';
import type { Project } from '@/lib/types';
import { fileName } from '@/lib/disc';
import { Isotype } from '@/components/Brand';

/** A frame from the middle of the film, drawn into the app's cache so the final screen can show it. Null while it is being made (or if it could not be). */
function usePoster(project: Project): string | null {
  const [url, setUrl] = useState<string | null>(null);
  useEffect(() => {
    let alive = true;
    void (async () => {
      try {
        const info = await window.muninn.appInfo();
        const out = `${info.cache}/posters/final-${Date.now()}.jpg`;
        await rpc('export.frame', { project, at: filmSeconds(project) / 2, out }).promise;
        if (alive) {
          setUrl(fileUrl(out));
        }
      } catch {
        // No poster: the screen works without it.
      }
    })();
    return () => {
      alive = false;
    };
    // The poster is made once, when the screen appears.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  return url;
}

/** The brand's isotype that opens once over the poster: the only celebration, quiet, and still when the system asks for less motion. */
function RavenEye(): React.JSX.Element {
  return (
    <span aria-hidden className="pointer-events-none absolute bottom-3 right-3 grid size-12 place-items-center">
      <span className="absolute inset-0 rounded-full border border-accent/60 duration-700 animate-in fade-in-0 zoom-in-50 motion-reduce:animate-none" style={{ animationTimingFunction: 'cubic-bezier(0.22,1,0.36,1)' }} />
      <Isotype size={28} className="duration-300 animate-in fade-in-0 zoom-in-50 motion-reduce:animate-none" />
    </span>
  );
}

/**
 * The last screen of an export: a frame of the film, what was made and where, and what to do next.
 * A film offers «Ver la película»; a disc image goes on to burning.
 */
export function ExportFinished({
  project,
  path,
  seconds,
  extra,
  kind,
  onClose,
  onBurn,
  onPrint,
}: {
  project: Project;
  path: string;
  seconds: number;
  extra?: string[];
  kind: 'film' | 'disc';
  onClose: () => void;
  onBurn?: () => void;
  onPrint?: () => void;
}): React.JSX.Element {
  const { t } = useT();
  const poster = usePoster(project);
  const [bytes, setBytes] = useState<number | null>(null);
  useEffect(() => {
    void window.muninn.fileSize(path).then(setBytes).catch(() => setBytes(null));
  }, [path]);
  const folder = folderOf(path);

  const watch = async (): Promise<void> => {
    const problem = await window.muninn.openPath(path);
    if (problem) {
      toast.error(t('export.finished.openFailed'), { description: problem });
    }
  };

  return (
    <PanelShell
      footer={
        <>
          <Button variant="ghost" onClick={onClose}>
            {t('common.close')}
          </Button>
          <Button variant="secondary" onClick={() => window.muninn.showInFolder(path)}>
            <FolderOpen /> {t('export.finished.openFolder')}
          </Button>
          {kind === 'film' && onBurn ? (
            <Button variant="secondary" onClick={onBurn}>
              <Disc3 /> {t('export.finished.burn')}
            </Button>
          ) : null}
          {kind === 'film' ? (
            <Button variant="primary" onClick={() => void watch()}>
              <Play /> {t('export.finished.watch')}
            </Button>
          ) : onBurn ? (
            <Button variant="primary" onClick={onBurn}>
              <Disc3 /> {t('export.finished.burn')}
            </Button>
          ) : null}
        </>
      }
    >
      <div className="space-y-4">
        <div className="relative mx-auto aspect-video w-[min(100%,440px)] overflow-hidden rounded-xl bg-raised shadow-[0_12px_40px_-16px_rgb(0_0_0/0.55)]" data-testid="export-poster">
          {poster ? <img src={poster} alt={t('export.finished.posterAlt')} className="size-full object-cover duration-200 animate-in fade-in-0 motion-reduce:animate-none" /> : null}
          <RavenEye />
        </div>
        <div className="min-w-0 text-center">
          <p className="truncate text-sm font-medium select-text" title={path}>
            {fileName(path)}
            {bytes !== null && bytes > 0 ? ` · ${sizeLabel(bytes)}` : ''}
            {folder ? ` · ${t('export.finished.inFolder', { folder })}` : ''}
          </p>
          <p className="text-sm text-muted-foreground">{t('export.burn.tookTime', { time: clock(seconds) })}</p>
          {extra?.map((w) => (
            <p key={w} className="mt-1 text-sm text-accent-text">
              {w}
            </p>
          ))}
        </div>
        {onPrint ? (
          <div className="flex justify-center">
            <Button variant="ghost" onClick={onPrint}>
              <Printer /> {t('export.finished.printLabel')}
            </Button>
          </div>
        ) : null}
      </div>
    </PanelShell>
  );
}
