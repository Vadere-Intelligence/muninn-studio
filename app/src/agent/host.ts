// The process that runs the editing rules for the agent server: one JSON request per line on stdin, one JSON answer per line on stdout, in order. It keeps
// nothing between requests (the engine holds the film and its undo steps), so the engine can start it again whenever it is gone. A query that takes long
// tells how far it is in lines with `progress`, before its answer.
import type { History } from '@/lib/edit';
import { restoredHistory, savedHistory } from '@/lib/projectFile';
import { hasSection, putBack, viewOf } from '@/lib/sections';
import type { Project } from '@/lib/types';
import { setLocale } from '@/lib/i18n';
import { QUERIES } from './queries';
import { RuleError } from './rule';
import { applied, ARRANGES, isSameFilm, READS, RULES } from './rules';

interface Request {
  id: number;
  method: string;
  params: Record<string, unknown>;
}

type Method = (params: Record<string, unknown>, progress: (value: unknown) => void) => unknown;

/** The engine has closed the pipe: nobody waits for a long query any more. */
const gone = new AbortController();

function sectionOf(document: Project, section: unknown): string {
  if (typeof section !== 'string' || !hasSection(document, section)) {
    throw new RuleError('no-section');
  }
  return section;
}

const METHODS: Record<string, Method> = {
  hello: (p) => {
    setLocale(p.locale === 'es' ? 'es' : 'en');
    return { rules: Object.keys(RULES) };
  },

  /** One edit of a section, up to where the engine has to fit it (`session.edit`). */
  edit: (p) => {
    const document = p.document as Project;
    const rule = Object.hasOwn(RULES, String(p.rule)) ? RULES[String(p.rule)] : undefined;
    if (!rule) {
      throw new RuleError('unknown-rule', { rule: String(p.rule) });
    }
    return applied(viewOf(document, sectionOf(document, p.section)), rule, (p.args ?? {}) as Record<string, unknown>);
  },

  /** One edit of the sections themselves (`session.editSections`), and which of them the engine has to fit. */
  arrange: (p) => {
    const document = p.document as Project;
    const rule = Object.hasOwn(ARRANGES, String(p.rule)) ? ARRANGES[String(p.rule)] : undefined;
    if (!rule) {
      throw new RuleError('unknown-rule', { rule: String(p.rule) });
    }
    const made = rule(document, (p.args ?? {}) as Record<string, unknown>);
    return isSameFilm(document, made.document) ? { changed: false } : { changed: true, document: made.document, fit: made.fit ?? [] };
  },

  /** Something the rules know, with a film or without it. */
  read: (p) => {
    const read = Object.hasOwn(READS, String(p.name)) ? READS[String(p.name)] : undefined;
    if (!read) {
      throw new RuleError('unknown-rule', { rule: String(p.name) });
    }
    const document = (p.document ?? null) as Project | null;
    return { data: read(document && viewOf(document, sectionOf(document, p.section)), (p.args ?? {}) as Record<string, unknown>) };
  },

  /** The whole film with a section as the engine fitted it, and whether that says anything new. */
  putBack: (p) => {
    const document = p.document as Project;
    const next = putBack(document, sectionOf(document, p.section), p.view as Project);
    return { document: next, changed: !isSameFilm(document, next) };
  },

  /** What the app decides and is not an edit of a film: `queries.ts`. */
  query: (p, progress) => {
    const query = Object.hasOwn(QUERIES, String(p.name)) ? QUERIES[String(p.name)] : undefined;
    if (!query) {
      throw new RuleError('unknown-rule', { rule: String(p.name) });
    }
    return query((p.args ?? {}) as Record<string, unknown>, { progress, signal: gone.signal });
  },
  /** Whether a film says something new after several steps, which may take back what others did. */
  compare: (p) => ({ changed: !isSameFilm(p.before as Project, p.after as Project) }),

  /** The undo steps as the project file keeps them, and back. */
  packHistory: (p) => ({ history: savedHistory(p as unknown as History<Project>) }),
  unpackHistory: (p) => {
    const { past, future } = restoredHistory(p.present as Project, p.history);
    return { past, future };
  },
};

async function answer(line: string): Promise<string> {
  let id: number | null = null;
  try {
    const request = JSON.parse(line) as Request;
    id = request.id;
    const method = Object.hasOwn(METHODS, request.method) ? METHODS[request.method] : undefined;
    if (!method) {
      throw new RuleError('unknown-rule', { rule: String(request.method) });
    }
    return JSON.stringify({ id, result: await method(request.params, (progress) => write(`${JSON.stringify({ id, progress })}\n`)) });
  } catch (e) {
    const error = e instanceof RuleError ? { code: e.code, params: e.params } : { code: 'rules-failed', detail: e instanceof Error ? (e.stack ?? e.message) : String(e) };
    return JSON.stringify({ id, error });
  }
}

// stdout carries only the answers
const write = process.stdout.write.bind(process.stdout);
console.log = console.info = console.debug = console.warn = console.error;

// split at line feeds only: `readline` also breaks at U+2028, which a title may have
// (the pieces of a line are joined once, when it ends: a film with its undo steps comes in thousands of them)
let pieces: string[] = [];
let turn = Promise.resolve();
process.stdin.setEncoding('utf8');
process.stdin.on('data', (chunk: string) => {
  const lines = chunk.split('\n');
  const rest = lines.pop()!;
  for (const line of lines) {
    const whole = pieces.join('') + line;
    pieces = [];
    turn = turn.then(async () => {
      write(`${await answer(whole)}\n`);
    });
  }
  pieces.push(rest);
});
process.stdin.on('end', () => gone.abort());
