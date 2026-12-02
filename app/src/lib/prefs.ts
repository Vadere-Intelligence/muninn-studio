import { useEffect, useState } from 'react';

/** Small preferences of the person (not of the project), kept in this computer's browser storage. */

const WHISPER_KEY = 'muninn.whisperModel';
const listeners = new Set<() => void>();

export function getWhisperModel(): string {
  try {
    return localStorage.getItem(WHISPER_KEY) || 'small';
  } catch {
    return 'small';
  }
}

export function setWhisperModel(model: string): void {
  try {
    localStorage.setItem(WHISPER_KEY, model);
  } catch {
    // private mode: the choice lasts until the window closes
  }
  listeners.forEach((l) => l());
}

/** The Whisper model for subtitles ("small" quick, "medium" better), shared by Ajustes and the subtitles tab. */
export function useWhisperModel(): [string, (model: string) => void] {
  const [model, setModel] = useState(getWhisperModel);
  useEffect(() => {
    const update = (): void => setModel(getWhisperModel());
    listeners.add(update);
    return () => {
      listeners.delete(update);
    };
  }, []);
  return [model, setWhisperModel];
}

/** What to send: the chosen model when it is installed, otherwise the first one that is. */
export function pickWhisperModel(wanted: string, installed: string[]): string {
  return installed.includes(wanted) ? wanted : installed.includes('small') ? 'small' : (installed[0] ?? 'small');
}
