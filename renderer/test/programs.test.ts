import { describe, expect, it, vi } from 'vitest';
import { programsOf } from '../src/programs.js';

/** A driver that finishes compiling when told to; `status` counts the questions that make the page wait. */
function fakeGl({ parallel = true, broken = '' } = {}) {
  const state = { linked: 0, finished: false, waits: 0 };
  const gl = {
    canvas: new EventTarget(),
    VERTEX_SHADER: 1, FRAGMENT_SHADER: 2, COMPILE_STATUS: 3, LINK_STATUS: 4,
    getExtension: () => (parallel ? { COMPLETION_STATUS_KHR: 5 } : null),
    isContextLost: () => false,
    createProgram: () => ({}),
    createShader: () => ({ source: '' }),
    shaderSource: (s: { source: string }, source: string) => void (s.source = source),
    compileShader: () => undefined,
    attachShader: () => undefined,
    linkProgram: () => void state.linked++,
    deleteShader: () => undefined,
    deleteProgram: () => undefined,
    getShaderParameter: (s: { source: string }) => s.source !== broken,
    getShaderInfoLog: () => 'syntax error',
    getProgramInfoLog: () => '',
    getProgramParameter: (_p: unknown, what: number) => {
      if (what === 5) {
        return state.finished;
      }
      state.waits++;
      return broken === '';
    },
  };
  return { gl: gl as unknown as WebGL2RenderingContext, state };
}

describe('the compiled shaders belong to the context', () => {
  it('a second renderer on the same context compiles nothing', () => {
    const { gl, state } = fakeGl();
    const first = programsOf(gl).get('v', 'f', 'layer');
    expect(programsOf(gl).get('v', 'f', 'layer')).toBe(first);
    expect(state).toMatchObject({ linked: 1, waits: 1 });
  });

  it('says whether one can be drawn with, without compiling it nor waiting for it', () => {
    const { gl, state } = fakeGl();
    const programs = programsOf(gl);
    expect(programs.compiled('v', 'f')).toBe(false);
    expect(state.linked).toBe(0);
    programs.start('v', 'f');
    expect(programs.compiled('v', 'f')).toBe(false);
    state.finished = true;
    expect(programs.compiled('v', 'f')).toBe(true);
    expect(state.waits).toBe(0);
    // a driver that cannot say it: only once it has been used
    const slow = programsOf(fakeGl({ parallel: false }).gl);
    slow.start('v', 'f');
    expect(slow.compiled('v', 'f')).toBe(false);
    slow.get('v', 'f', 'layer');
    expect(slow.compiled('v', 'f')).toBe(true);
  });

  it('another context has its own', () => {
    const a = fakeGl();
    const b = fakeGl();
    expect(programsOf(a.gl).get('v', 'f', 'layer')).not.toBe(programsOf(b.gl).get('v', 'f', 'layer'));
  });

  it('a context that was lost compiles them again when the browser gives it back, also what was asked of it while it was lost', () => {
    const { gl, state } = fakeGl();
    const programs = programsOf(gl);
    const first = programs.get('v', 'f', 'layer');
    programs.targetFormats.add(true);
    gl.canvas.dispatchEvent(new Event('webglcontextlost'));
    const meanwhile = programsOf(gl).get('v', 'f', 'layer');
    expect(meanwhile).not.toBe(first);
    gl.canvas.dispatchEvent(new Event('webglcontextrestored'));
    expect(programsOf(gl).get('v', 'f', 'layer')).not.toBe(meanwhile);
    expect(programsOf(gl).targetFormats.size).toBe(0);
    expect(state.linked).toBe(3);
  });

  it('warming up waits without asking the question that stops the page, and then there is nothing to wait for', async () => {
    vi.useFakeTimers();
    try {
      const { gl, state } = fakeGl();
      const waiting = programsOf(gl).warm([['v', 'f1'], ['v', 'f2']]);
      expect(waiting).not.toBeNull();
      let ready = false;
      void waiting?.then(() => (ready = true));
      await vi.advanceTimersByTimeAsync(100);
      expect(ready).toBe(false);
      expect(state.waits).toBe(0);
      state.finished = true;
      await vi.advanceTimersByTimeAsync(20);
      expect(ready).toBe(true);
      expect(programsOf(gl).warm([['v', 'f1']])).toBeNull();
      expect(state.linked).toBe(2);
    } finally {
      vi.useRealTimers();
    }
  });

  it('a driver that cannot say when it finishes is not waited for', () => {
    expect(programsOf(fakeGl({ parallel: false }).gl).warm([['v', 'f']])).toBeNull();
  });

  it('a shader that does not compile says which and why', () => {
    expect(() => programsOf(fakeGl({ broken: 'bad' }).gl).get('v', 'bad', 'effect x')).toThrow('Shader compile error in effect x: syntax error');
  });
});
