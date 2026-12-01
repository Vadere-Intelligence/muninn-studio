import { useEffect, useState } from 'react';
import { rpc } from './rpc';

export interface MediaInfo {
  kind: 'photo' | 'video' | 'audio';
  width: number;
  height: number;
  duration: number;
}

const infos = new Map<string, Promise<MediaInfo>>();

export function mediaInfo(path: string): Promise<MediaInfo> {
  let p = infos.get(path);
  if (!p) {
    p = rpc<MediaInfo>('media.info', { path }).promise;
    infos.set(path, p);
    p.catch(() => infos.delete(path));
  }
  return p;
}

export function useMediaInfo(path: string | null): MediaInfo | null {
  const [info, setInfo] = useState<MediaInfo | null>(null);
  useEffect(() => {
    let alive = true;
    setInfo(null);
    if (path) {
      mediaInfo(path)
        .then((i) => alive && setInfo(i))
        .catch(() => undefined);
    }
    return () => {
      alive = false;
    };
  }, [path]);
  return info;
}
