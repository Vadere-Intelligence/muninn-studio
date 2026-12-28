// Builds only the editing rules of the agent server: `node app/scripts/build-agent-rules.mjs [output file]`.
import { buildAgentRules } from './build.mjs';

console.log(await buildAgentRules(process.argv[2]));
