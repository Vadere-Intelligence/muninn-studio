import { describe, expect, it, vi } from 'vitest';

let reply: unknown = null;
let cancelled = 0;
vi.mock('../src/lib/rpc', () => ({ rpc: () => ({ promise: Promise.resolve(reply), cancel: () => void cancelled++ }) }));
import { alignDevices, clockInputs, normaliseAlignment, spanText, type AlignReply, confidenceLevel, formatOffset, needsAlignment, noticeState, parseOffset, shiftOffset, shotTime, type DeviceAlignment, type DeviceSummary } from '../src/lib/devices';

const summary = (key: string, clock: DeviceSummary['clock'] = null): DeviceSummary => ({ key, name: key, items: 10, photos: 10, videos: 0, clock });
const clock = (offsetSeconds = 0): NonNullable<DeviceSummary['clock']> => ({ offsetSeconds, driftSecondsPerDay: 0, reference: false, origin: 'auto' });
const alignment = (key: string, over: Partial<DeviceAlignment> = {}): DeviceAlignment => ({
  key,
  name: key,
  items: 10,
  status: 'aligned',
  offsetSeconds: 7200,
  driftSecondsPerDay: 0,
  anchorUnix: 0,
  confidence: 0.9,
  matches: 12,
  snapped: true,
  via: null,
  viaName: null,
  stored: false,
  evidence: [],
  ...over,
});

describe('the hour correction as people read it', () => {
  it('writes a signed hh:mm and seconds only when they are there', () => {
    expect(formatOffset(7200)).toBe('+2:00');
    expect(formatOffset(-5400)).toBe('−1:30');
    expect(formatOffset(0)).toBe('0:00');
    expect(formatOffset(440)).toBe('+0:07:20');
    expect(formatOffset(-61)).toBe('−0:01:01');
  });

  it('reads what a person types back', () => {
    expect(parseOffset('+2:00')).toBe(7200);
    expect(parseOffset('-1:30')).toBe(-5400);
    expect(parseOffset('−0:07')).toBe(-420);
    expect(parseOffset('3')).toBe(10800);
    expect(parseOffset(' 0:07:20 ')).toBe(440);
    expect(parseOffset('abc')).toBeNull();
    expect(parseOffset('1:75')).toBeNull();
    expect(parseOffset('25:00')).toBeNull();
    expect(parseOffset('')).toBeNull();
  });

  it('formats what it parses', () => {
    for (const v of [0, 60, -60, 3600, -7200, 5400, 440]) {
      expect(parseOffset(formatOffset(v))).toBe(v);
    }
  });

  it('steps by hours and minutes and never beyond a day', () => {
    expect(shiftOffset(7200, -3600)).toBe(3600);
    expect(shiftOffset(0, -60)).toBe(-60);
    expect(shiftOffset(86000, 3600)).toBe(86400 - 60);
    expect(shiftOffset(-86000, -3600)).toBe(-86400 + 60);
  });

  it('calls a match reliable from 0.7', () => {
    expect(confidenceLevel(0.95)).toBe('high');
    expect(confidenceLevel(0.7)).toBe('high');
    expect(confidenceLevel(0.5)).toBe('medium');
  });
});

describe('the notice of the library', () => {
  it('says aligned only when every device was looked at', () => {
    expect(noticeState([summary('a', clock()), summary('b', clock(7200))])).toEqual({ state: 'aligned', pending: 0 });
    expect(noticeState([summary('a', clock()), summary('b')])).toEqual({ state: 'partial', pending: 1 });
    expect(noticeState([summary('a'), summary('b'), summary('c')])).toEqual({ state: 'review', pending: 3 });
  });

  it('reads a device the server sent without a clock (null fields are left out of the reply) as not looked at', () => {
    const bare = { key: 'x', name: 'x', items: 3, photos: 3, videos: 0 } as DeviceSummary;
    expect(noticeState([bare, { ...bare, key: 'y' }])).toEqual({ state: 'review', pending: 2 });
    expect(needsAlignment([bare, { ...bare, key: 'y' }])).toBe(true);
  });

  it('asks for an alignment only for devices nobody looked at', () => {
    expect(needsAlignment([summary('a'), summary('b')])).toBe(true);
    expect(needsAlignment([summary('a', clock()), summary('b')])).toBe(false);
    expect(needsAlignment([summary('a')])).toBe(false);
  });
});

describe('what the dialog sends back', () => {
  it('marks an edited device as manual, a found one as auto and one nothing proved as none', () => {
    const sent = clockInputs(
      [
        { alignment: alignment('ref', { status: 'reference', offsetSeconds: 0 }), offsetSeconds: 0 },
        { alignment: alignment('found'), offsetSeconds: 7200 },
        { alignment: alignment('typed'), offsetSeconds: 7260 },
        { alignment: alignment('lost', { status: 'none', offsetSeconds: 0, confidence: 0 }), offsetSeconds: 0 },
      ],
      'ref',
    );
    expect(sent.map((c) => c.origin)).toEqual(['auto', 'auto', 'manual', 'none']);
    expect(sent.map((c) => c.offsetSeconds)).toEqual([0, 7200, 7260, 0]);
    expect(sent[0]!.reference).toBe(true);
    expect(sent[1]!.reference).toBe(false);
  });

  it('keeps an estimated drift, and drops it when the person typed another correction', () => {
    const drifting = alignment('d', { driftSecondsPerDay: 240, anchorUnix: 1_700_000_000, snapped: false, offsetSeconds: 60 });
    const [kept] = clockInputs([{ alignment: drifting, offsetSeconds: 60 }], null);
    expect(kept).toMatchObject({ driftSecondsPerDay: 240, anchorUnix: 1_700_000_000, origin: 'auto' });
    const [typed] = clockInputs([{ alignment: drifting, offsetSeconds: 120 }], null);
    expect(typed).toMatchObject({ driftSecondsPerDay: 0, anchorUnix: 0, origin: 'manual' });
  });
});

describe('times of shots', () => {
  it('reads the wall clock fields of the capture clock, day first', () => {
    expect(shotTime(Date.UTC(2026, 6, 14, 10, 32) / 1000)).toBe('14/07 \u00b7 10:32');
    expect(shotTime(Date.UTC(2026, 11, 3, 0, 5) / 1000)).toBe('03/12 \u00b7 00:05');
  });
});

describe('offsets of more than a day', () => {
  it('prints days and keeps seconds and sign', () => {
    expect(formatOffset(3 * 86400 + 7200)).toBe('+3 d 2:00');
    expect(formatOffset(-(86400 + 90))).toBe('−1 d 0:01:30');
    expect(formatOffset(86400 - 60)).toBe('+23:59');
  });

  it('steps from the estimate instead of jumping to ±23:59', () => {
    const estimate = 3 * 86400 + 7200;
    expect(shiftOffset(estimate, 60, estimate)).toBe(estimate + 60);
    expect(shiftOffset(estimate, -3600, estimate)).toBe(estimate - 3600);
    expect(shiftOffset(estimate, 86400 * 2, estimate)).toBe(estimate + 86400 - 60);
    expect(shiftOffset(-estimate, -60, -estimate)).toBe(-estimate - 60);
    // without an estimate nothing changes
    expect(shiftOffset(86000, 3600)).toBe(86400 - 60);
  });
});

describe('spanText', () => {
  it('puts spaces between the parts and adds days', () => {
    expect(spanText(7140 + 60)).toBe('2 h');
    expect(spanText(3600 + 59 * 60)).toBe('1 h 59 min');
    expect(spanText(45)).toBe('45 s');
    expect(spanText(3 * 86400 + 7200)).toBe('3 d 2 h');
    expect(spanText(0)).toBe('0 s');
  });
});

describe('the status contract', () => {
  const base = (): AlignReply => ({ reference: 'a', embedded: 4, groups: [], devices: [alignment('a', { status: 'reference', offsetSeconds: 0 }), alignment('i', { status: 'few' as never, offsetSeconds: 0 }), alignment('b')] });

  it('treats a status the app does not know (the ninth device) as none, never as aligned', async () => {
    const out = normaliseAlignment(base());
    expect(out.devices.map((d) => d.status)).toEqual(['reference', 'none', 'aligned']);
    reply = base();
    const call = alignDevices({ ids: [1] });
    expect((await call.promise).devices[1]!.status).toBe('none');
    const inputs = clockInputs(out.devices.map((a) => ({ alignment: a, offsetSeconds: a.offsetSeconds })), 'a');
    expect(inputs.find((i) => i.key === 'i')!.origin).toBe('none');
  });

  it('hands back the handle so the dialog can cancel the analysis', () => {
    reply = base();
    cancelled = 0;
    alignDevices({ ids: [1] }).cancel();
    expect(cancelled).toBe(1);
  });
});
