using System.Globalization;
using System.Text.RegularExpressions;
using Muninn.Core.Processing;

namespace Muninn.Disc.Burning;

/// <summary>
/// Parsers for the output of <c>drutil</c> (list, status, info). The text is for people, so the parsers only rely on the labels
/// ("Type:", "Space Free:", "BD-Write:") that have been stable across macOS releases and return null / nothing when a label is missing.
/// </summary>
public static class DrutilParser
{
    public sealed record ListedDrive(int Index, string Name);

    private static readonly Regex Row = new(@"^\s*(\d+)\s+(\S.*?)\s*$", RegexOptions.Compiled);
    private static readonly string[] Buses = { "ATAPI", "USB", "FireWire", "SATA", "SCSI", "PCI", "PCI-Express", "Thunderbolt", "Unknown", "Fibre", "Serial" };
    private static readonly string[] Levels = { "Unsupported", "Supported", "Shipping", "Generic" };

    /// <summary>Parses <c>drutil list</c>: "1  HL-DT-ST BD-RE  BU40N   1.03  USB   Unsupported". Drive numbers start at 1.</summary>
    public static IReadOnlyList<ListedDrive> ParseList(string text)
    {
        var drives = new List<ListedDrive>();
        foreach (var line in text.Split('\n'))
        {
            var m = Row.Match(line);
            if (!m.Success)
            {
                continue;
            }

            var tokens = m.Groups[2].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            // Drop the support level ("Unsupported", "Apple Shipping"), the bus and the firmware revision from the end.
            if (tokens.Count > 1 && Levels.Contains(tokens[^1], StringComparer.OrdinalIgnoreCase))
            {
                tokens.RemoveAt(tokens.Count - 1);
                if (tokens.Count > 1 && tokens[^1] == "Apple")
                {
                    tokens.RemoveAt(tokens.Count - 1);
                }
            }

            if (tokens.Count > 1 && Buses.Contains(tokens[^1], StringComparer.OrdinalIgnoreCase))
            {
                tokens.RemoveAt(tokens.Count - 1);
                if (tokens.Count > 1)
                {
                    tokens.RemoveAt(tokens.Count - 1);
                }
            }

            drives.Add(new ListedDrive(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), string.Join(' ', tokens)));
        }

        return drives;
    }

    /// <summary>True when <c>drutil info</c> lists any Blu-ray write mode ("BD-Write:   -R, -RE, BUFE").</summary>
    public static bool WritesBluRay(string infoText)
    {
        foreach (var line in infoText.Split('\n'))
        {
            var t = line.Trim();
            if (t.StartsWith("BD-Write:", StringComparison.Ordinal))
            {
                var value = t["BD-Write:".Length..].Trim();
                return value.Length > 0 && !value.StartsWith("None", StringComparison.OrdinalIgnoreCase) && value.Contains("-R", StringComparison.Ordinal);
            }
        }

        return false;
    }

    /// <summary>The BSD name of the disc ("/dev/disk4") from <c>drutil status</c>; null without a medium.</summary>
    public static string? BsdName(string statusText)
    {
        var m = Regex.Match(statusText, @"Name:\s*(/dev/\S+)");
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>The medium from <c>drutil status</c>; null when the tray is empty.</summary>
    public static DriveMedia? ParseStatus(string text)
    {
        if (text.Contains("No Media", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var type = Regex.Match(text, @"Type:\s*(.+?)(?:\s{2,}Name:|\s*$)", RegexOptions.Multiline);
        if (!type.Success)
        {
            return null;
        }

        // Double-layer discs are "BD-R DL", "DVD+R DL": the kind is the base type, the real size comes from the free blocks.
        var kind = Regex.Replace(type.Groups[1].Value.Trim(), @"\s+(DL|XL|TL|QL)$", string.Empty);
        var writability = Regex.Match(text, @"Writability:\s*(.*)$", RegexOptions.Multiline).Groups[1].Value.Trim();
        var flags = writability.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var rom = kind.EndsWith("ROM", StringComparison.OrdinalIgnoreCase);
        var state = rom ? "complete" : flags.Contains("blank", StringComparer.OrdinalIgnoreCase) ? "blank" : flags.Contains("appendable", StringComparer.OrdinalIgnoreCase) ? "appendable" : "complete";

        long? free = null;
        var space = Regex.Match(text, @"Space Free:.*?blocks:\s*(\d+)", RegexOptions.Multiline);
        if (space.Success && long.TryParse(space.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var blocks) && blocks > 0)
        {
            free = blocks * 2048;
        }

        if (free is { } real && state != "complete")
        {
            return new DriveMedia(kind, state, real, false);
        }

        long nominal = kind.StartsWith("BD", StringComparison.Ordinal) ? UdevParser.NominalBluRay : kind.StartsWith("DVD", StringComparison.Ordinal) ? UdevParser.NominalDvd : UdevParser.NominalCd;
        return new DriveMedia(kind, state, nominal, true);
    }
}

/// <summary>macOS drive lister: <c>drutil list</c>, then <c>drutil status</c> and <c>drutil info</c> for each drive (read-only queries). The drive's <c>Path</c> is its drutil number ("1").</summary>
public sealed class MacDriveProbe : IDriveProbe
{
    public IReadOnlyList<OpticalDrive> List()
    {
        var drives = new List<OpticalDrive>();
        var list = Run("list");
        if (list is null)
        {
            return drives;
        }

        foreach (var d in DrutilParser.ParseList(list))
        {
            var n = d.Index.ToString(CultureInfo.InvariantCulture);
            var info = Run("-drive", n, "info");
            var status = Run("-drive", n, "status");
            drives.Add(new OpticalDrive(n, d.Name, info is not null && DrutilParser.WritesBluRay(info), status is null ? null : DrutilParser.ParseStatus(status)));
        }

        return drives;
    }

    internal static string? Run(params string[] args)
    {
        try
        {
            var result = ProcessRunner.RunAsync("drutil", args, cancellationToken: new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token).GetAwaiter().GetResult();
            return result.ExitCode == 0 ? result.StdOut : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or OperationCanceledException)
        {
            return null;
        }
    }
}
