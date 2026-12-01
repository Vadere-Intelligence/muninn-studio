using System.Text.Json;

namespace Muninn.Disc;

/// <summary>
/// Reads the report <c>bluray/openbdauth/uhd_patch.py</c> writes just before the ISO is made: BD-ROM version of every control file, ffprobe of every
/// stream (HEVC Main 10, 3840x2160 for the films), read rate of the transport stream.
/// </summary>
public static class UhdVerification
{
    public static List<string> Read(string reportPath, Action<string> log)
    {
        var problems = new List<string>();
        if (!File.Exists(reportPath))
        {
            problems.Add("the UHD structure report was not written (uhd_patch.py did not run)");
            return problems;
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(reportPath));
        foreach (var line in doc.RootElement.GetProperty("info").EnumerateArray())
        {
            log("  [uhd] " + line.GetString());
        }

        foreach (var problem in doc.RootElement.GetProperty("problems").EnumerateArray())
        {
            problems.Add("UHD check: " + problem.GetString());
        }

        return problems;
    }
}
