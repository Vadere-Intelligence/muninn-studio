// Whether «Ajustes de Muninn» is open and on which section: any screen can open it (the gear in the header, Ctrl+, or a hint that points to
// the extras).
import { useSyncExternalStore } from 'react';

export type SettingsSection = 'general' | 'extras' | 'about';

let state: { open: boolean; section: SettingsSection } = { open: false, section: 'general' };
const listeners = new Set<() => void>();

function emit(): void {
  listeners.forEach((l) => l());
}

export function openAppSettings(section: SettingsSection = 'general'): void {
  state = { open: true, section };
  emit();
}

export function closeAppSettings(): void {
  state = { ...state, open: false };
  emit();
}

export function setAppSettingsSection(section: SettingsSection): void {
  state = { ...state, section };
  emit();
}

export function useAppSettings(): { open: boolean; section: SettingsSection } {
  return useSyncExternalStore(
    (l) => {
      listeners.add(l);
      return () => {
        listeners.delete(l);
      };
    },
    () => state,
  );
}
