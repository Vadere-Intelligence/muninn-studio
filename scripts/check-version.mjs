// The version lives in five places: app/package.json (the installers' names and the About screen), package.json, renderer/package.json,
// Directory.Build.props (the .NET server) and the name of docs/releases/v<version>.md (the release notes). They must all agree.
// With a tag (node scripts/check-version.mjs v1.0.0 or v1.0.0-rc1) the tag must also be that version, optionally with a -suffix.
import { existsSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const json = (rel) => JSON.parse(readFileSync(path.join(root, rel), 'utf8')).version;
const props = readFileSync(path.join(root, 'Directory.Build.props'), 'utf8').match(/<Version>([^<]+)<\/Version>/)?.[1] ?? '(none)';
const found = {
  'app/package.json': json('app/package.json'),
  'package.json': json('package.json'),
  'renderer/package.json': json('renderer/package.json'),
  'Directory.Build.props': props,
};
const version = found['app/package.json'];
const problems = [];
for (const [where, v] of Object.entries(found)) {
  if (v !== version) {
    problems.push(`${where} says ${v}, app/package.json says ${version}`);
  }
}
if (!existsSync(path.join(root, 'docs', 'releases', `v${version}.md`))) {
  problems.push(`docs/releases/v${version}.md does not exist`);
}
const tag = process.argv[2];
if (tag && tag !== `v${version}` && !tag.startsWith(`v${version}-`)) {
  problems.push(`tag ${tag} does not match version ${version}`);
}
if (problems.length > 0) {
  for (const p of problems) {
    console.error(`::error::${p}`);
  }
  process.exit(1);
}
console.log(`version ${version} agrees in all five places${tag ? ` and with tag ${tag}` : ''}`);
