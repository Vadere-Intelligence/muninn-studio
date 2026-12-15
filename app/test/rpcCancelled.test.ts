import { readFileSync } from 'node:fs';
import path from 'node:path';
import { describe, expect, it } from 'vitest';
import { CANCELLED_CODE, cancelledReply, packRpcError, throwIfCancelled } from '../shared/rpcError';
import { errorMessage, isCancelled } from '../src/lib/rpc';

describe('a cancelled call', () => {
  it('crosses as an answer and reaches the page as the same error as before', async () => {
    const reply: unknown = structuredClone(cancelledReply(packRpcError({ message: 'Cancelado', code: CANCELLED_CODE, data: { code: 'cancelled' } })));
    const error = await Promise.resolve(reply).then(throwIfCancelled).then(() => null, (e: unknown) => e);
    expect(error).toBeInstanceOf(Error);
    expect(isCancelled(error)).toBe(true);
    expect(errorMessage(error)).toBe('Cancelado');
  });

  it('leaves every other answer as it is', () => {
    for (const reply of [null, undefined, 3, 'x', [], { project: {} }]) {
      expect(throwIfCancelled(reply)).toBe(reply);
    }
  });

  it('is the only one that is not thrown in the main process, where Electron writes what is thrown', () => {
    const main = readFileSync(path.join(__dirname, '..', 'electron', 'main.ts'), 'utf8');
    expect(main).toMatch(/if \(err\.code === CANCELLED_CODE\) \{[^}]*return cancelledReply\(packed\);\s*\}\s*throw new Error\(packed\);/);
    expect(readFileSync(path.join(__dirname, '..', 'electron', 'preload.ts'), 'utf8')).toContain("invoke('rpc:call', method, params, callId).then(throwIfCancelled)");
  });
});
