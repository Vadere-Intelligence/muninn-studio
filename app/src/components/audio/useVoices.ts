import { useEffect, useState } from 'react';
import { rpc } from '@/lib/rpc';
import type { AudioEq } from '@/lib/types';

export interface Voice {
  id: string;
  name: string;
  gender: string;
  license: string;
  credit?: string | null;
}

export interface AudioToolsStatus {
  speech: { available: boolean; voices: Voice[] };
  subtitles: { available: boolean; models: string[]; gpu?: boolean };
  denoise: { neural: boolean };
  presets?: { id: string; label: string; eq?: AudioEq | null }[];
  library: { installed: boolean; count: number };
  formats: string[];
}

let cached: Promise<AudioToolsStatus> | null = null;

/** What the machine can do for sound (voices, Whisper, library). Asked once. */
export function audioTools(): Promise<AudioToolsStatus> {
  if (!cached) {
    cached = rpc<AudioToolsStatus>('audio.tools', {}).promise;
    cached.catch(() => {
      cached = null;
    });
  }
  return cached;
}

export function useAudioTools(): AudioToolsStatus | null {
  const [tools, setTools] = useState<AudioToolsStatus | null>(null);
  useEffect(() => {
    let alive = true;
    void audioTools()
      .then((t) => alive && setTools(t))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, []);
  return tools;
}

export function useVoices(): Voice[] {
  return useAudioTools()?.speech.voices ?? [];
}
