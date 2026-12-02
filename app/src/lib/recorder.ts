import { useCallback, useEffect, useRef, useState } from 'react';

export type RecorderState = 'idle' | 'counting' | 'recording' | 'saving';

export interface RecorderOptions {
  /** Called when the recording really starts (after the countdown). Returns the film time it starts at. */
  onStart: () => number;
  /** Called when the recording stops (before it is saved, so the preview can stop). */
  onStop: () => void;
  /** Called with the saved WebM path, the film time where the recording began and its length. */
  onSaved: (file: string, start: number, seconds: number) => void | Promise<void>;
  countdownSeconds?: number;
}

interface Live {
  stream: MediaStream;
  context: AudioContext;
  recorder?: MediaRecorder;
  chunks: Blob[];
  startedAt: number;
  filmStart: number;
  timer?: ReturnType<typeof setInterval>;
  raf?: number;
  cancelled: boolean;
  /** Ends the countdown early (cancel, unmount). */
  wake?: () => void;
}

/** Stops everything one recording holds: the microphone (and the system's mic indicator), the level meter, the timers. */
function freeLive(l: Live): void {
  if (l.timer) {
    clearInterval(l.timer);
  }
  if (l.raf) {
    cancelAnimationFrame(l.raf);
  }
  l.stream.getTracks().forEach((t) => t.stop());
  void l.context.close().catch(() => undefined);
  l.wake?.();
}

export function micErrorText(error: unknown): string {
  const name = error instanceof DOMException ? error.name : '';
  if (name === 'NotAllowedError' || name === 'SecurityError') {
    return 'Muninn no puede usar el micrófono. Permítelo en los ajustes de sonido del sistema.';
  }
  if (name === 'NotFoundError' || name === 'OverconstrainedError') {
    return 'No encuentro ningún micrófono. Conecta uno y vuelve a probar.';
  }
  if (name === 'NotReadableError') {
    return 'Otra aplicación está usando el micrófono.';
  }
  return 'No se ha podido empezar a grabar.';
}

/** Microphone recording with a countdown and a live level (0..1). The level is read from `levelRef` to avoid re-rendering at 60 fps. */
export function useRecorder(options: RecorderOptions): {
  state: RecorderState;
  count: number;
  seconds: number;
  error: string | null;
  levelRef: React.RefObject<number>;
  start: () => Promise<void>;
  stop: () => void;
  cancel: () => void;
} {
  const [state, setState] = useState<RecorderState>('idle');
  const [count, setCount] = useState(0);
  const [seconds, setSeconds] = useState(0);
  const [error, setError] = useState<string | null>(null);
  const levelRef = useRef(0);
  const opts = useRef(options);
  opts.current = options;
  const live = useRef<Live | null>(null);
  /** Set at once on the first press: a second press while the microphone is being opened must not open another one. */
  const starting = useRef(false);
  const mounted = useRef(true);

  const release = useCallback(() => {
    const l = live.current;
    live.current = null;
    if (!l) {
      return;
    }
    freeLive(l);
    levelRef.current = 0;
  }, []);

  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
      release();
    };
  }, [release]);

  const start = useCallback(async () => {
    if (live.current || starting.current) {
      return;
    }
    starting.current = true;
    setError(null);
    let stream: MediaStream;
    try {
      stream = await navigator.mediaDevices.getUserMedia({ audio: { echoCancellation: true, noiseSuppression: false, autoGainControl: false } });
    } catch (e) {
      starting.current = false;
      setState('idle');
      setError(micErrorText(e));
      return;
    }
    starting.current = false;
    if (!mounted.current || live.current) {
      // The panel closed (or another recording started) while the microphone was opening: give it back at once.
      stream.getTracks().forEach((t) => t.stop());
      return;
    }
    try {
      const context = new AudioContext();
      const analyser = context.createAnalyser();
      analyser.fftSize = 1024;
      context.createMediaStreamSource(stream).connect(analyser);
      const data = new Float32Array(analyser.fftSize);
      const l: Live = { stream, context, chunks: [], startedAt: 0, filmStart: 0, cancelled: false };
      live.current = l;
      const tick = (): void => {
        analyser.getFloatTimeDomainData(data);
        let sum = 0;
        for (const v of data) {
          sum += v * v;
        }
        // A voice sits around -30..-12 dBFS: map -60..0 dB to 0..1 so the bar moves with normal speech.
        const db = 20 * Math.log10(Math.sqrt(sum / data.length) + 1e-6);
        levelRef.current = Math.min(1, Math.max(0, (db + 60) / 60));
        l.raf = requestAnimationFrame(tick);
      };
      tick();

      const total = options.countdownSeconds ?? 3;
      setState('counting');
      let left = total;
      setCount(left);
      await new Promise<void>((resolve) => {
        if (left <= 0) {
          resolve();
          return;
        }
        l.wake = resolve;
        l.timer = setInterval(() => {
          left -= 1;
          setCount(left);
          if (left <= 0) {
            clearInterval(l.timer);
            resolve();
          }
        }, 800);
      });
      if (l.cancelled || live.current !== l) {
        // Cancelled during the countdown: whatever this attempt opened is freed (release() already did it if it was the current one).
        if (live.current !== l) {
          freeLive(l);
        }
        return;
      }

      const recorder = new MediaRecorder(stream, { mimeType: MediaRecorder.isTypeSupported('audio/webm;codecs=opus') ? 'audio/webm;codecs=opus' : undefined });
      l.recorder = recorder;
      recorder.ondataavailable = (e) => {
        if (e.data.size > 0) {
          l.chunks.push(e.data);
        }
      };
      recorder.onstop = () => {
        const seconds = (performance.now() - l.startedAt) / 1000;
        const chunks = l.chunks;
        const filmStart = l.filmStart;
        const cancelled = l.cancelled;
        release();
        if (cancelled || chunks.length === 0) {
          setState('idle');
          return;
        }
        setState('saving');
        void new Blob(chunks, { type: 'audio/webm' })
          .arrayBuffer()
          .then((bytes) => window.muninn.saveRecording(bytes))
          .then((file) => opts.current.onSaved(file, filmStart, seconds))
          .catch(() => setError('No se ha podido guardar la grabación.'))
          .finally(() => setState('idle'));
      };
      recorder.onerror = () => {
        l.cancelled = true;
        release();
        setState('idle');
        setError('La grabación se ha cortado. Vuelve a probar.');
      };
      l.startedAt = performance.now();
      l.filmStart = opts.current.onStart();
      recorder.start(250);
      setSeconds(0);
      l.timer = setInterval(() => setSeconds((performance.now() - l.startedAt) / 1000), 200);
      setState('recording');
    } catch (e) {
      release();
      stream.getTracks().forEach((t) => t.stop());
      setState('idle');
      setError(micErrorText(e));
    }
  }, [release, options.countdownSeconds]);

  const stop = useCallback(() => {
    const l = live.current;
    if (l?.recorder && l.recorder.state !== 'inactive') {
      opts.current.onStop();
      l.recorder.stop();
    }
  }, []);

  const cancel = useCallback(() => {
    const l = live.current;
    if (!l) {
      return;
    }
    l.cancelled = true;
    if (l.recorder && l.recorder.state !== 'inactive') {
      opts.current.onStop();
      l.recorder.stop();
    } else {
      release();
      setState('idle');
    }
  }, [release]);

  return { state, count, seconds, error, levelRef, start, stop, cancel };
}
