/** «Varios móviles»: photos of several devices whose clocks disagree (the server side is `devices.*`, see docs/APP_API.md). */
import { useCallback, useEffect, useMemo, useState } from 'react';
import type { LibFilter } from './library';
import { rpc, type CallHandle } from './rpc';

/** What a scope of photos is: a selection, an album or a filter (the server resolves it the way `library.stage` does). */
export type DevicesScope = { ids: number[] } | { albumId: number } | { filter: LibFilter };

export interface DeviceClockInfo {
  offsetSeconds: number;
  driftSecondsPerDay: number;
  reference: boolean;
  origin: 'auto' | 'manual' | 'none';
}

export interface DeviceSummary {
  key: string;
  name: string;
  items: number;
  photos: number;
  videos: number;
  /** The clock stored in the library for these photos, when someone looked at the hours (the server leaves the field out otherwise). */
  clock?: DeviceClockInfo | null;
}

export interface DevicesList {
  devices: DeviceSummary[];
  multi: boolean;
  total: number;
}

export type AlignStatus = 'reference' | 'aligned' | 'none';

export interface EvidencePair {
  referencePath: string | null;
  otherPath: string | null;
  referenceTaken: number | null;
  otherTaken: number | null;
  deltaSeconds: number;
  similarity: number;
  metres: number | null;
}

export interface DeviceAlignment {
  key: string;
  name: string;
  items: number;
  status: AlignStatus;
  offsetSeconds: number;
  driftSecondsPerDay: number;
  anchorUnix: number;
  confidence: number;
  matches: number;
  snapped: boolean;
  via: string | null;
  /** The name of the device it was lined up through (when it shares no scene with the reference). */
  viaName: string | null;
  stored: boolean;
  evidence: EvidencePair[];
}

export interface MomentMember {
  id: number;
  path: string;
  device: string;
  deviceName: string;
  /** Capture time on the film's clock, Unix seconds of the wall clock. */
  taken: number;
  kept: boolean;
}

export interface MomentGroup {
  kept: number;
  members: MomentMember[];
}

export interface AlignReply {
  reference: string | null;
  embedded: number;
  devices: DeviceAlignment[];
  groups: MomentGroup[];
}

export interface ClockInput {
  key: string;
  offsetSeconds: number;
  driftSecondsPerDay?: number;
  anchorUnix?: number;
  reference?: boolean;
  origin: 'auto' | 'manual' | 'none';
}

const scopeParams = (scope: DevicesScope): Record<string, unknown> => ({ ...scope });

export const listDevices = (scope: DevicesScope): Promise<DevicesList> => rpc<DevicesList>('devices.list', scopeParams(scope)).promise;

/** The server may send a status this app does not know (`few`: more devices than it can line up). Anything that is not `aligned` or `reference` counts as `none`. */
export function normaliseAlignment(reply: AlignReply): AlignReply {
  return { ...reply, devices: reply.devices.map((d) => (d.status === 'aligned' || d.status === 'reference' ? d : { ...d, status: 'none' as const })) };
}

/** The estimate of the clocks. The handle is returned so that closing the dialog can cancel the analysis on the server. */
export function alignDevices(scope: DevicesScope): CallHandle<AlignReply> {
  const call = rpc<AlignReply>('devices.align', scopeParams(scope));
  return { promise: call.promise.then(normaliseAlignment), cancel: call.cancel };
}

export const momentGroups = (scope: DevicesScope, clocks: ClockInput[]): CallHandle<{ groups: MomentGroup[] }> => rpc<{ groups: MomentGroup[] }>('devices.groups', { ...scopeParams(scope), clocks });

export const applyClocks = (scope: DevicesScope, clocks: ClockInput[]): Promise<{ devices: DeviceSummary[]; stored: number }> => rpc<{ devices: DeviceSummary[]; stored: number }>('devices.apply', { ...scopeParams(scope), clocks }).promise;

export const resetClocks = (keys?: string[]): Promise<{ cleared: number }> => rpc<{ cleared: number }>('devices.reset', keys ? { keys } : {}).promise;

// ---- the hour correction as people read it ----

const MINUS = '−';

/** «+2:00», «−0:07», «0:00» (seconds only when the correction is not a whole number of minutes: «+0:07:20»; days when it is more than a day: «+3 d 2:00»). */
export function formatOffset(seconds: number): string {
  const total = Math.round(Math.abs(seconds));
  const d = Math.floor(total / 86400);
  const h = Math.floor((total % 86400) / 3600);
  const m = Math.floor((total % 3600) / 60);
  const s = total % 60;
  const body = `${d > 0 ? `${d} d ` : ''}${h}:${String(m).padStart(2, '0')}${s > 0 ? `:${String(s).padStart(2, '0')}` : ''}`;
  if (total === 0) {
    return body;
  }
  return `${seconds < 0 ? MINUS : '+'}${body}`;
}

/** A length of time with spaces between the parts: «1 h 59 min», «3 d 2 h», «45 s» (the same in both languages). */
export function spanText(seconds: number): string {
  const total = Math.max(0, Math.round(seconds));
  const d = Math.floor(total / 86400);
  const h = Math.floor((total % 86400) / 3600);
  const m = Math.floor((total % 3600) / 60);
  const s = total % 60;
  const parts: string[] = [];
  if (d > 0) {
    parts.push(`${d} d`);
  }
  if (h > 0) {
    parts.push(`${h} h`);
  }
  if (m > 0) {
    parts.push(`${m} min`);
  }
  if (s > 0 && d === 0 && h === 0) {
    parts.push(`${s} s`);
  }
  return parts.length === 0 ? '0 s' : parts.join(' ');
}

/** The text a person may type: «+2:00», «-1:30», «2», «0:07». Null when it is not a time shift. */
export function parseOffset(text: string): number | null {
  const m = /^\s*([+\-−])?\s*(\d{1,2})(?::(\d{1,2}))?(?::(\d{1,2}))?\s*$/.exec(text);
  if (!m) {
    return null;
  }
  const hours = Number(m[2]);
  const minutes = m[3] === undefined ? 0 : Number(m[3]);
  const seconds = m[4] === undefined ? 0 : Number(m[4]);
  if (minutes > 59 || seconds > 59 || hours > 23) {
    return null;
  }
  const value = hours * 3600 + minutes * 60 + seconds;
  return m[1] === '-' || m[1] === MINUS ? -value : value;
}

const STEP_LIMIT = 86400 - 60;

/** Moves a correction by whole hours or minutes, never more than a day (less a minute) away from the estimate or from zero, whichever side is wider. */
export function shiftOffset(seconds: number, deltaSeconds: number, estimate = 0): number {
  const lo = Math.min(-STEP_LIMIT, estimate - STEP_LIMIT);
  const hi = Math.max(STEP_LIMIT, estimate + STEP_LIMIT);
  return Math.max(lo, Math.min(hi, seconds + deltaSeconds));
}

export type Confidence = 'high' | 'medium';

export function confidenceLevel(confidence: number): Confidence {
  return confidence >= 0.7 ? 'high' : 'medium';
}

/** What the notice of the library says: every device looked at, some left, or nothing looked at yet. */
export function noticeState(devices: DeviceSummary[]): { state: 'aligned' | 'partial' | 'review'; pending: number } {
  const pending = devices.filter((d) => !d.clock).length;
  if (pending === 0) {
    return { state: 'aligned', pending };
  }
  return { state: pending < devices.length ? 'partial' : 'review', pending };
}

/** True when the clocks of the list were never looked at (so a film made from it should line them up on its own). */
export function needsAlignment(devices: DeviceSummary[]): boolean {
  return devices.length >= 2 && devices.every((d) => !d.clock);
}

/** The time of a shot as «14/07 · 10:32» (day first in both languages): the capture clock is a wall clock written as UTC, so the UTC fields are the hour on the wall. */
export function shotTime(unixSeconds: number): string {
  const d = new Date(unixSeconds * 1000);
  const two = (n: number): string => String(n).padStart(2, '0');
  return `${two(d.getUTCDate())}/${two(d.getUTCMonth() + 1)} \u00b7 ${two(d.getUTCHours())}:${two(d.getUTCMinutes())}`;
}

/** What the dialog sends back for the devices as they are now: the edited ones are `manual`, the rest keep how they were found. */
export function clockInputs(rows: { alignment: DeviceAlignment; offsetSeconds: number }[], reference: string | null): ClockInput[] {
  return rows.map(({ alignment: a, offsetSeconds }) => {
    const edited = offsetSeconds !== a.offsetSeconds;
    const none = a.status !== 'aligned' && a.status !== 'reference';
    const origin: ClockInput['origin'] = edited ? 'manual' : none ? 'none' : 'auto';
    const drift = !edited && a.status === 'aligned' ? a.driftSecondsPerDay : 0;
    return { key: a.key, offsetSeconds, driftSecondsPerDay: drift, anchorUnix: drift === 0 ? 0 : a.anchorUnix, reference: a.key === reference, origin };
  });
}

export interface DevicesNoticeState {
  list: DevicesList | null;
  reload: () => void;
}

/**
 * The devices of what the library is showing. Asked again (after a short pause) when the scope changes; `null` scope asks nothing. An error means no
 * notice, never a broken screen.
 */
export function useDevices(scope: DevicesScope | null, refreshKey: string | number = 0): DevicesNoticeState {
  const [list, setList] = useState<DevicesList | null>(null);
  const [tick, setTick] = useState(0);
  const key = useMemo(() => (scope === null ? '' : JSON.stringify(scope)), [scope]);
  // the list of the previous scope must not describe the new one while it is asked for
  useEffect(() => {
    setList(null);
  }, [key]);
  useEffect(() => {
    if (scope === null) {
      setList(null);
      return;
    }
    let alive = true;
    const id = window.setTimeout(() => {
      void listDevices(scope)
        .then((r) => alive && setList(r))
        .catch(() => alive && setList(null));
    }, 350);
    return () => {
      alive = false;
      window.clearTimeout(id);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key, refreshKey, tick]);
  const reload = useCallback(() => setTick((n) => n + 1), []);
  return { list, reload };
}
