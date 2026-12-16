// The compiled shaders of one WebGL context. They belong to the context, not to the renderer drawing with it: a preview that starts over after every
// edit (a new `FrameRenderer` on the same context) must not compile them again, which stopped the page for a good part of a second each time.

interface Entry {
  program: WebGLProgram;
  shaders: [WebGLShader, WebGLShader];
  /** Its link was checked (asking before the driver has finished stops the page until it has). */
  ready: boolean;
}

/** How often `warm` asks whether the driver has finished. */
const POLL_MS = 8;
/** A driver that never says it has finished (a lost context) does not hold the preview for ever: the first use then waits for it as before. */
const WARM_LIMIT_MS = 10000;

export class ContextPrograms {
  readonly uniforms = new Map<WebGLProgram, Map<string, WebGLUniformLocation | null>>();
  /** The kinds of render target (true = 16 bits per channel) already known to work on this context. */
  readonly targetFormats = new Set<boolean>();
  private readonly entries = new Map<string, Entry>();
  private readonly parallel: { COMPLETION_STATUS_KHR: number } | null;

  constructor(private readonly gl: WebGL2RenderingContext) {
    this.parallel = gl.getExtension('KHR_parallel_shader_compile') as { COMPLETION_STATUS_KHR: number } | null;
  }

  /** Hands the shader to the driver and comes back at once; `get` takes it from there. */
  start(vs: string, fs: string): Entry {
    const key = `${vs}\0${fs}`;
    const known = this.entries.get(key);
    if (known) {
      return known;
    }
    const gl = this.gl;
    const program = gl.createProgram();
    if (!program) {
      throw new Error('Cannot create a program');
    }
    const shader = (type: number, source: string): WebGLShader => {
      const made = gl.createShader(type);
      if (!made) {
        gl.deleteProgram(program);
        throw new Error('Cannot create a shader');
      }
      gl.shaderSource(made, source);
      gl.compileShader(made);
      gl.attachShader(program, made);
      return made;
    };
    const entry: Entry = { program, shaders: [shader(gl.VERTEX_SHADER, vs), shader(gl.FRAGMENT_SHADER, fs)], ready: false };
    gl.linkProgram(program);
    this.entries.set(key, entry);
    return entry;
  }

  /** Whether a program can be drawn with right now without stopping the page. Does not start compiling it. */
  compiled(vs: string, fs: string): boolean {
    const entry = this.entries.get(`${vs}\0${fs}`);
    return !!entry && (entry.ready || (!!this.parallel && this.gl.getProgramParameter(entry.program, this.parallel.COMPLETION_STATUS_KHR) === true));
  }

  /** The program, compiled once per context. Throws with the driver's words when it does not compile (and forgets it). */
  get(vs: string, fs: string, label: string): WebGLProgram {
    const entry = this.start(vs, fs);
    if (entry.ready) {
      return entry.program;
    }
    const gl = this.gl;
    if (!gl.getProgramParameter(entry.program, gl.LINK_STATUS)) {
      const broken = entry.shaders.find((s) => !gl.getShaderParameter(s, gl.COMPILE_STATUS));
      const log = (broken ? gl.getShaderInfoLog(broken) : gl.getProgramInfoLog(entry.program)) ?? '';
      this.entries.delete(`${vs}\0${fs}`);
      entry.shaders.forEach((s) => gl.deleteShader(s));
      gl.deleteProgram(entry.program);
      throw new Error(`${broken ? 'Shader compile' : 'Program link'} error in ${label}: ${log}`);
    }
    entry.shaders.forEach((s) => gl.deleteShader(s));
    entry.ready = true;
    return entry.program;
  }

  /**
   * Compiles several programs without stopping the page; null when there is nothing to wait for. `limitMs` is for what cannot wait for ever: giving up
   * early only moves the wait to the first use, which stops the page.
   */
  warm(sources: readonly (readonly [string, string])[], limitMs = WARM_LIMIT_MS): Promise<void> | null {
    const entries = sources.map(([vs, fs]) => this.start(vs, fs));
    const parallel = this.parallel;
    if (!parallel || entries.every((e) => e.ready)) {
      return null;
    }
    const gl = this.gl;
    const finished = (): boolean => gl.isContextLost() || entries.every((e) => e.ready || gl.getProgramParameter(e.program, parallel.COMPLETION_STATUS_KHR) === true);
    if (finished()) {
      return null;
    }
    return new Promise((resolve) => {
      const began = performance.now();
      const ask = (): void => {
        if (finished() || performance.now() - began > limitMs) {
          resolve();
        } else {
          setTimeout(ask, POLL_MS);
        }
      };
      setTimeout(ask, POLL_MS);
    });
  }
}

const contexts = new WeakMap<WebGL2RenderingContext, ContextPrograms>();

const watched = new WeakSet<WebGL2RenderingContext>();

/** A context that is lost takes its shaders with it, and the browser can give the same context back later: what was known of it is forgotten. */
function forgetWhenLost(gl: WebGL2RenderingContext): void {
  if (watched.has(gl)) {
    return;
  }
  watched.add(gl);
  const forget = (): void => void contexts.delete(gl);
  // on the way back too: what was asked of it while it was lost is no good either
  gl.canvas.addEventListener('webglcontextlost', forget);
  gl.canvas.addEventListener('webglcontextrestored', forget);
}

/** The shaders compiled on a context so far. */
export function programsOf(gl: WebGL2RenderingContext): ContextPrograms {
  let programs = contexts.get(gl);
  if (!programs) {
    forgetWhenLost(gl);
    programs = new ContextPrograms(gl);
    contexts.set(gl, programs);
  }
  return programs;
}
