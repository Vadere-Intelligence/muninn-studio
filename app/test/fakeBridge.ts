import { vi } from 'vitest';

const NESTED = ['launcher', 'library', 'models', 'power', 'store', 'recent'];

/** Every function of the bridge the test says nothing about: a listener (`on…`) that is never called, or a call that is never answered. */
function silent(answers: Record<string, unknown>): object {
  return new Proxy(answers, {
    get: (target, key) => {
      if (typeof key !== 'string' || key in target) {
        return target[key as string];
      }
      if (NESTED.includes(key)) {
        return silent({});
      }
      return key.startsWith('on') ? () => () => undefined : () => new Promise(() => undefined);
    },
  });
}

/** `window.muninn` for a test that mounts real components (happy-dom): what the test gives it, and silence for the rest. */
export function fakeBridge(answers: Record<string, unknown>): void {
  vi.stubGlobal('muninn', silent({ debugHooks: false, photoParts: false, cancel: () => undefined, ...answers }));
  vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', true);
}
