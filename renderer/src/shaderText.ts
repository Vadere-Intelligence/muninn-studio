/**
 * The code of an imported shader without its comments, read once from start to end as GLSL says: first the lines that go on after a `\` are joined, then whichever of
 * `//` and `/*` comes first is the comment. A block comment leaves a space and its line breaks. Null when one is never closed.
 *
 * This is the text that is drawn, and the engine checks the same one (`ShaderCode.Plain` in Muninn.Core, with the cases of `tests/fixtures/shader-text.json`):
 * whatever is in a comment for the check is in none for the graphics card.
 */
export function withoutComments(glsl: string): string | null {
  const text = glsl.replace(/\r\n?/g, '\n').replaceAll('\\\n', '');
  let plain = '';
  for (let i = 0; i < text.length; i++) {
    const two = text.slice(i, i + 2);
    if (two === '//') {
      const end = text.indexOf('\n', i);
      if (end < 0) {
        break;
      }
      plain += '\n';
      i = end;
    } else if (two === '/*') {
      const end = text.indexOf('*/', i + 2);
      if (end < 0) {
        return null;
      }
      plain += ' ' + '\n'.repeat(text.slice(i, end).split('\n').length - 1);
      i = end + 1;
    } else {
      plain += text[i];
    }
  }
  return plain;
}
