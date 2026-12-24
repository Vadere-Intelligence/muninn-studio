// @vitest-environment node
import { createServer, type Server } from 'node:http';
import type { AddressInfo } from 'node:net';
import { afterAll, beforeAll, describe, expect, it, vi } from 'vitest';
// @ts-expect-error a build script without types
import { fetchWithRetries } from '../../scripts/dist-common.mjs';

/** The downloads of the installers: a busy server is asked again, a file that is not there is not. */
describe('fetchWithRetries', () => {
  const requests: Record<string, number> = {};
  let server: Server;
  let base = '';

  beforeAll(async () => {
    vi.spyOn(console, 'log').mockImplementation(() => undefined);
    server = createServer((req, res) => {
      const url = req.url ?? '';
      requests[url] = (requests[url] ?? 0) + 1;
      if (url === '/busy' && requests[url] < 3) {
        res.writeHead(429).end();
      } else if (url === '/cut' && requests[url] < 2) {
        req.socket.destroy();
      } else if (url === '/missing') {
        res.writeHead(404).end();
      } else if (url === '/down') {
        res.writeHead(503).end();
      } else {
        res.end('contents');
      }
    });
    await new Promise<void>((resolve) => server.listen(0, '127.0.0.1', resolve));
    base = `http://127.0.0.1:${(server.address() as AddressInfo).port}`;
  });

  afterAll(() => {
    server.closeAllConnections();
    server.close();
    vi.restoreAllMocks();
  });

  it.each([
    ['/busy', 3],
    ['/cut', 2],
  ])('tries %s again until it answers', async (url, expected) => {
    expect(String(await fetchWithRetries(base + url, [1, 1, 1]))).toBe('contents');
    expect(requests[url]).toBe(expected);
  });

  it('fails at once when the file does not exist', async () => {
    await expect(fetchWithRetries(base + '/missing', [1, 1, 1])).rejects.toThrow('HTTP 404');
    expect(requests['/missing']).toBe(1);
  });

  it('gives up after the last wait and says why', async () => {
    await expect(fetchWithRetries(base + '/down', [1, 1, 1])).rejects.toThrow('HTTP 503');
    expect(requests['/down']).toBe(4);
  });
});
