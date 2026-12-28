// The editing rules an agent can use. The engine's agent server (`muninn-server --mcp`) runs this very code in a child process (`host.ts`), so each rule of
// the editor exists once: here there is only its name, the check of what the agent sent and the call to the function the editor uses. Nothing in this folder
// may need a window: what it imports must load in plain Node (test/agentRules.test.ts starts it that way).
import { canonical, recordRetouches } from '@/lib/retouchHistory';
import { hasOptions, type ServerStep } from '@/lib/session';
import type { Project } from '@/lib/types';
import { AUDIO_READS, AUDIO_RULES } from './audioRules';
import { LAYER_READS, LAYER_RULES } from './layerRules';
import { LOOK_READS, LOOK_RULES } from './lookRules';
import { MAP_READS, MAP_RULES } from './mapRules';
import { MUSIC_READS, MUSIC_RULES } from './musicRules';
import type { Arrange, Read, Rule } from './rule';
import { SCENE_READS, SCENE_RULES } from './sceneRules';
import { SECTION_RULES } from './sectionRules';
import { SETTINGS_ARRANGES, SETTINGS_READS, SETTINGS_RULES } from './settingsRules';
import { TEXT_READS, TEXT_RULES } from './textRules';
import { VIDEO_READS, VIDEO_RULES } from './videoRules';

export { RuleError, type Rule, type RuleResult } from './rule';

/** Whether two states of a film say the same: a field that is empty and one that is not there do. */
export const isSameFilm = (a: Project, b: Project): boolean => a === b || JSON.stringify(canonical(a)) === JSON.stringify(canonical(b));

/**
 * One edit of a section, up to where the engine has to fit it (`session.edit`). It is one only if the film changes, whatever the rule and the function of the
 * app it calls give back: what is so already is no edit, and leaves no step to undo. What the engine is asked to work out is known only after it.
 */
export function applied(view: Project, rule: Rule, args: Record<string, unknown>): { changed: false } | { changed: true; view: Project; step: ServerStep } {
  const { project, step } = rule(view, args);
  const asksTheEngine = (step.kind === 'update' && hasOptions(step.options)) || step.kind === 'retime';
  return asksTheEngine || !isSameFilm(project, view) ? { changed: true, view: recordRetouches(view, project), step } : { changed: false };
}

export const RULES: Readonly<Record<string, Rule>> = {
  ...MUSIC_RULES,
  ...AUDIO_RULES,
  ...SCENE_RULES,
  ...SETTINGS_RULES,
  ...LOOK_RULES,
  ...VIDEO_RULES,
  ...TEXT_RULES,
  ...MAP_RULES,
  ...LAYER_RULES,
};

/** What the agent can ask the rules without changing anything: the lists that only the app has, and what a film says once read with its functions. */
export const READS: Readonly<Record<string, Read>> = {
  ...MUSIC_READS,
  ...AUDIO_READS,
  ...SCENE_READS,
  ...SETTINGS_READS,
  ...LOOK_READS,
  ...VIDEO_READS,
  ...TEXT_READS,
  ...MAP_READS,
  ...LAYER_READS,
};

/** The rules of the whole film: its sections, and what goes from one to another. */
export const ARRANGES: Readonly<Record<string, Arrange>> = { ...SECTION_RULES, ...SETTINGS_ARRANGES };
