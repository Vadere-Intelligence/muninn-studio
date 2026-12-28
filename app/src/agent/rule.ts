// What a rule of the agent is, apart from the list of them (`rules.ts`), so that the rules of an area can be in a file of their own.
import type { SectionsEdit, ServerStep } from '@/lib/session';
import type { Project } from '@/lib/types';

/** What the agent asked for cannot be done: `code` is the key of the sentence the engine has for it (`mcp.error.<code>`). */
export class RuleError extends Error {
  constructor(
    readonly code: string,
    readonly params: Record<string, string | number> = {},
  ) {
    super(code);
  }
}

/** An edit of one section (a project of a single film), and what the engine has to do with it afterwards: the same step the editor passes to `session.edit`. */
export interface RuleResult {
  project: Project;
  step: ServerStep;
}

export type Rule = (project: Project, args: Record<string, unknown>) => RuleResult;

/** An answer about a section, or about the app when no film is given. It changes nothing. */
export type Read = (project: Project | null, args: Record<string, unknown>) => unknown;

/** An edit of the sections of the whole film; the same document when nothing changes. */
export type Arrange = (document: Project, args: Record<string, unknown>) => Pick<SectionsEdit, 'document' | 'fit'>;
