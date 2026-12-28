using System.Text;

namespace Muninn.Core.Directing;

/// <summary>
/// Reads the code of an imported shader as the compiler does. What is checked is <see cref="Plain"/>, the same text the renderer draws
/// (<c>renderer/src/shaderText.ts</c>), so nothing can be hidden in a comment.
/// </summary>
internal static class ShaderCode
{
    /// <summary>
    /// The code without its comments, read once from start to end as GLSL says: first the lines that go on after a <c>\</c> are joined, then whichever of
    /// <c>//</c> and <c>/*</c> comes first is the comment. A block comment leaves a space and its line breaks. Null when one is never closed.
    /// </summary>
    public static string? Plain(string glsl)
    {
        var text = glsl.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace("\\\n", string.Empty, StringComparison.Ordinal);
        var plain = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var two = i + 1 < text.Length && text[i] == '/' ? text[i + 1] : '\0';
            if (two == '/')
            {
                var end = text.IndexOf('\n', i);
                if (end < 0)
                {
                    break;
                }

                i = end;
                plain.Append('\n');
            }
            else if (two == '*')
            {
                var end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0)
                {
                    return null;
                }

                plain.Append(' ').Append('\n', text.AsSpan(i, end - i).Count('\n'));
                i = end + 1;
            }
            else
            {
                plain.Append(text[i]);
            }
        }

        return plain.ToString();
    }
}
