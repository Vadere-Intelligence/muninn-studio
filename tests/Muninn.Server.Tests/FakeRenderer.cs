namespace Muninn.Server.Tests;

/// <summary>
/// A program in the place of the renderer, for the tests of who starts it: this computer may have no screen nor graphics card. What it does is a shell script,
/// so these tests need one: <see cref="Needs.Script"/>.
/// </summary>
internal sealed class FakeRenderer : IDisposable
{
    private static readonly string[] Names = { "MUNINN_ELECTRON", "MUNINN_RENDERER_MAIN", "DISPLAY" };

    private readonly Dictionary<string, string?> _before = Names.ToDictionary(n => n, Environment.GetEnvironmentVariable);

    /// <param name="folder">Where the script goes.</param>
    /// <param name="script">What it does with the arguments of the renderer.</param>
    public FakeRenderer(string folder, string script)
    {
        Directory.CreateDirectory(folder);
        var program = Path.Combine(folder, "electron");
        File.WriteAllText(program, "#!/bin/sh\n" + script.ReplaceLineEndings("\n") + "\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var page = Path.Combine(folder, "main.cjs");
        File.WriteAllText(page, string.Empty);
        Environment.SetEnvironmentVariable("MUNINN_ELECTRON", program);
        Environment.SetEnvironmentVariable("MUNINN_RENDERER_MAIN", page);
        // the screen of another computer, which is not looked at
        Environment.SetEnvironmentVariable("DISPLAY", "elsewhere:7");
    }

    /// <summary>Takes any code but the one that has <c>missing_name</c>, which it has not heard of.</summary>
    public static FakeRenderer Compiler(string folder)
    {
        return new FakeRenderer(folder, """
            for last; do :; done
            echo "GL renderer: none"
            if grep -q missing_name "$last"; then
              echo "SHADER_PROBLEM \"ERROR: 0:9: 'missing_name' : undeclared identifier\""
            else
              echo "SHADER_PROBLEM null"
            fi
            """);
    }

    public void Dispose()
    {
        foreach (var (name, value) in _before)
        {
            Environment.SetEnvironmentVariable(name, value);
        }
    }
}
