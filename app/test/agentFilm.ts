// What the tests of the agent's rules share.
import type { Project } from '../src/lib/types';
import { RULES, RuleError } from '../src/agent/rules';
import type { RuleResult } from '../src/agent/rule';

export { clip, clipOf, project } from './testFilm';

export const run = (rule: string, p: Project, args: Record<string, unknown>): RuleResult => RULES[rule]!(p, args);

/** The code of the refusal, or what came back when there was none. */
export function refusal(call: () => unknown): string {
  try {
    call();
  } catch (e) {
    if (e instanceof RuleError) {
      return e.code;
    }
    throw e;
  }
  return 'accepted';
}
