// What the engine on this computer can do (`server.info.capabilities`), asked once, so a screen can switch off a control and say why.
import { useEffect, useState } from 'react';
import { t } from './i18n';
import { rpc } from './rpc';

export interface ServerCapabilities {
  /** The bundled ffmpeg can stabilise video (vid.stab; missing in the macOS build). */
  stabilize: boolean;
  hdr: boolean;
  voiceDenoise: boolean;
}

let asked: Promise<ServerCapabilities | null> | null = null;

function capabilities(): Promise<ServerCapabilities | null> {
  if (!asked) {
    asked = rpc<{ capabilities?: Partial<ServerCapabilities> }>('server.info', {})
      .promise.then((r) => ({ stabilize: r.capabilities?.stabilize !== false, hdr: r.capabilities?.hdr !== false, voiceDenoise: r.capabilities?.voiceDenoise !== false }))
      .catch(() => {
        // Asked again next time: the engine may have been starting.
        asked = null;
        return null;
      });
  }
  return asked;
}

/** The capabilities once the engine has answered; null while it has not (nothing is switched off until it is known). */
export function useServerCapabilities(): ServerCapabilities | null {
  const [caps, setCaps] = useState<ServerCapabilities | null>(null);
  useEffect(() => {
    let alive = true;
    void capabilities().then((c) => {
      if (alive) {
        setCaps(c);
      }
    });
    return () => {
      alive = false;
    };
  }, []);
  return caps;
}

/**
 * The warnings of a finished export as a person reads them. The engine's sentence about stabilising names its tools (ffmpeg, vid.stab):
 * it becomes what it means for the film.
 */
export function plainWarnings(warnings: readonly string[] | undefined): string[] {
  return [...new Set((warnings ?? []).map((w) => (/vid\.stab/i.test(w) ? t('export.finished.notStabilised') : w)))];
}
