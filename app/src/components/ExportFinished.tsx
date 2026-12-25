import { Disc3, FolderOpen, Play, Printer } from 'lucide-react';
import * as React from 'react';
import { useEffect, useState } from 'react';
import { toast } from 'sonner';
import { filmSeconds } from '@/components/ExtrasPanel';
import { durationWords, folderOf, PanelShell, sizeLabel } from '@/components/ExportShell';
import { Button } from '@/components/ui/button';
import { Skeleton } from '@/components/ui/skeleton';
import { useT } from '@/lib/i18n';
import { thumbnail } from '@/lib/media';
import { fileUrl, rpc, type CallHandle } from '@/lib/rpc';
import { filledViews } from '@/lib/sections';
import type { Project } from '@/lib/types';
import { fileName } from '@/lib/disc';
import { Isotype } from '@/components/Brand';

/**
 * A picture of the film for the final screen: at once the thumbnail of the scene in the middle (the editor already made it), then a frame
 * from the middle of the film drawn into the app's cache. Null only while neither is there.
 */
function usePoster(whole: Project): { url: string | null; failed: boolean } {
  // a film with sections is shown by its first one
  const project = filledViews(whole)[0] ?? whole;
  const [url, setUrl] = useState<string | null>(null);
  const [failed, setFailed] = useState(false);
  useEffect(() => {
    let alive = true;
    let real = false;
    let call: CallHandle<unknown> | null = null;
    const clips = project.films[0]?.tracks.visual ?? [];
    const middle = clips[Math.floor(clips.length / 2)];
    if (middle?.source) {
      void thumbnail(middle.source, 480)
        .then((p) => {
          if (alive && !real) {
            setUrl(fileUrl(p));
          }
        })
        .catch(() => undefined);
    }
    void (async () => {
      try {
        const info = await window.muninn.appInfo();
        const out = `${info.cache}/posters/final-${Date.now()}.jpg`;
        if (!alive) {
          return;
        }
        call = rpc('export.frame', { project, at: filmSeconds(project) / 2, out, background: true });
        await call.promise;
        if (alive) {
          real = true;
          setUrl(fileUrl(out));
        }
      } catch {
        // The thumbnail (or the empty frame) stays: the screen works without it.
        if (alive) {
          setFailed(true);
        }
      }
    })();
    return () => {
      alive = false;
      // the server draws one film at a time: a picture nobody sees any more made the next export fail («Ya se está creando un vídeo»)
      call?.cancel();
    };
    // The poster is made once, when the screen appears.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  return { url, failed };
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
 * The last screen of an export: a picture, what was made and where, and what to do next (the ✕ closes).
 * A film offers «Ver la película» and «Hacer un disco»; a disc copy goes on to burning; a GIF, a photo or the sound offer «Abrir».
 */
export function ExportFinished({
  project,
  path,
  seconds,
  extra,
  kind,
  onDisc,
  onBurn,
  onPrint,
  onAnother,
}: {
  project: Project;
  path: string;
  seconds: number;
  extra?: string[];
  /** `film`: a video; `disc`: a disc copy waiting to be burned; `file`: a GIF, a photo or a sound file; `folder`: a folder of pictures. */
  kind: 'film' | 'disc' | 'file' | 'folder';
  /** «Hacer un disco» (a film). */
  onDisc?: () => void;
  /** «Grabar» (a disc copy). */
  onBurn?: () => void;
  /** «Hacer la carátula y la etiqueta» (a disc copy). */
  onPrint?: () => void;
  /** «Hacer otra cosa»: back to the places the film can go. */
  onAnother?: () => void;
}): React.JSX.Element {
  const { t } = useT();
  const poster = usePoster(project);
  // The saved file itself is never shown: the page may only read the app's own folders, so every kind shows the film's poster.
  const picture = poster.url;
  const [bytes, setBytes] = useState<number | null>(null);
  useEffect(() => {
    if (kind === 'folder') {
      return;
    }
    void window.muninn.fileSize(path).then(setBytes).catch(() => setBytes(null));
  }, [path, kind]);
  const folder = folderOf(path);

  const open = async (): Promise<void> => {
    const problem = await window.muninn.openPath(path);
    if (problem) {
      toast.error(t('export.finished.openFailed'), { description: problem });
    }
  };

  return (
    <PanelShell
      footer={
        <>
          {onAnother ? (
            <Button variant="ghost" className="mr-auto" onClick={onAnother}>
              {t('music.extras.another')}
            </Button>
          ) : null}
          <Button variant={kind === 'folder' ? 'primary' : 'secondary'} onClick={() => window.muninn.showInFolder(path)}>
            <FolderOpen /> {t('export.finished.openFolder')}
          </Button>
          {kind === 'film' && onDisc ? (
            <Button variant="secondary" onClick={onDisc}>
              <Disc3 /> {t('export.finished.makeDisc')}
            </Button>
          ) : null}
          {kind === 'film' ? (
            <Button variant="primary" onClick={() => void open()}>
              <Play /> {t('export.finished.watch')}
            </Button>
          ) : kind === 'file' ? (
            <Button variant="primary" onClick={() => void open()}>
              <Play /> {t('export.finished.open')}
            </Button>
          ) : kind === 'disc' && onBurn ? (
            <Button variant="primary" onClick={onBurn}>
              <Disc3 /> {t('export.finished.burn')}
            </Button>
          ) : null}
        </>
      }
    >
      <div className="space-y-4">
        <div className="relative mx-auto aspect-video w-[min(100%,440px)] overflow-hidden rounded-xl bg-raised shadow-[0_12px_40px_-16px_rgb(0_0_0/0.55)]" data-testid="export-poster">
          {picture ? <img src={picture} alt={t('export.finished.posterAlt')} className="size-full object-cover duration-200 animate-in fade-in-0 motion-reduce:animate-none" /> : poster.failed ? null : <Skeleton className="size-full rounded-none" />}
          <RavenEye />
        </div>
        <div className="min-w-0 text-center">
          <p className="truncate text-sm font-medium select-text" title={path}>
            {fileName(path)}
            {bytes !== null && bytes > 0 ? ` · ${sizeLabel(bytes)}` : ''}
            {folder ? ` · ${t('export.finished.inFolder', { folder })}` : ''}
          </p>
          <p className="text-sm text-muted-foreground">{t('export.burn.tookTime', { time: durationWords(seconds) })}</p>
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
