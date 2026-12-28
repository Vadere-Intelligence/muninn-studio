using System.Security.Cryptography;
using System.Text;

namespace Muninn.Server.Mcp;

/// <summary>
/// Permissions for clients that cannot ask the person themselves. The first call does nothing and gives a code; the same call with the code does it. A code
/// serves once, for a while, and only for exactly the same thing. It proves that the agent was told to show the summary, not that a person read it.
/// </summary>
public sealed class Confirmations
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);

    private readonly string _folder;
    private readonly TimeProvider _time;

    public Confirmations(string stateDir, TimeProvider? time = null)
    {
        _folder = StateFiles.PrivateFolder(Path.Combine(stateDir, "confirmations"));
        _time = time ?? TimeProvider.System;
    }

    private sealed record Pending(string Binding, DateTimeOffset Expires);

    /// <summary>A new code for what <paramref name="binding"/> stands for. Only its hash is kept.</summary>
    public string Issue(string binding)
    {
        foreach (var file in Directory.EnumerateFiles(_folder).Where(f => _time.GetUtcNow() - File.GetLastWriteTimeUtc(f) > Lifetime * 2).ToList())
        {
            File.Delete(file);
        }

        var code = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        StateFiles.Write(FileOf(code), new Pending(binding, _time.GetUtcNow() + Lifetime));
        return code;
    }

    /// <summary>Whether the code is good for this. Whatever the answer, the code is spent.</summary>
    public bool Use(string code, string binding)
    {
        var file = FileOf(code);
        var mine = $"{file}.{Guid.NewGuid():N}";
        try
        {
            // two calls at once: only one of them can move it
            File.Move(file, mine);
        }
        catch (IOException)
        {
            return false;
        }

        var pending = StateFiles.Read<Pending>(mine);
        File.Delete(mine);
        return pending is not null && pending.Expires > _time.GetUtcNow() && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(pending.Binding), Encoding.UTF8.GetBytes(binding));
    }

    private string FileOf(string code)
    {
        return Path.Combine(_folder, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(code))) + ".json");
    }
}
