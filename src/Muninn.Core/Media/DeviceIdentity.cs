using System.Globalization;

namespace Muninn.Core.Media;

/// <summary>
/// The device a photo or video came from. <see cref="Key"/> is what clocks, libraries and projects are matched by; <see cref="Name"/> is what a person reads.
/// </summary>
/// <param name="FromFolder">No camera tags: the folder the file lives in stands for the device (a phone's import folder, a shared folder).</param>
public sealed record DeviceId(string Key, string Name, bool FromFolder = false);

/// <summary>
/// Who took a picture, from what the file says about its camera (EXIF Make, Model and body serial; QuickTime and Android video tags) and, when it
/// says nothing, from the folder it sits in. Pure text work: the files are read by <c>MediaMetadata</c> in the analysis project.
/// </summary>
public static class DeviceIdentity
{
    private static readonly string[] CompanySuffixes = { " corporation", " corp.", " corp", " company", " co., ltd.", " co.,ltd.", " co. ltd", " co.", " ltd.", " ltd", " inc.", " inc", " electronics" };

    /// <summary>The device a camera's own tags describe, or null when there is no make and model.</summary>
    public static DeviceId? FromTags(string? make, string? model, string? serial = null)
    {
        var maker = CleanMaker(make);
        var type = Clean(model);
        if (maker.Length == 0 && type.Length == 0)
        {
            return null;
        }

        // «Apple» + «iPhone 14» and «NIKON CORPORATION» + «NIKON D750»: the make is not repeated in the name
        var name = type.Length == 0 ? maker : maker.Length == 0 || type.StartsWith(maker, StringComparison.OrdinalIgnoreCase) ? type : maker + " " + type;
        var key = (maker + "|" + type).ToLowerInvariant();
        var body = CleanSerial(serial);
        if (body is not null)
        {
            key += "|" + body.ToLowerInvariant();
            name += " · …" + (body.Length > 4 ? body[^4..] : body);
        }

        return new DeviceId(key, name);
    }

    /// <summary>The folder a file lives in as its device (a link is followed, so a staged folder of links keeps the folders the files came from).</summary>
    public static DeviceId FromFolder(string path)
    {
        var real = path;
        try
        {
            if (File.ResolveLinkTarget(path, true)?.FullName is { } target)
            {
                real = target;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // an unreadable link keeps the folder of the link
        }

        var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(real)) ?? "";
        var name = System.IO.Path.GetFileName(folder);
        return new DeviceId("folder:" + folder.ToLowerInvariant(), name.Length == 0 ? folder : name, true);
    }

    private static string Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "";
        }

        // EXIF text is padded with NULs and spaces
        return string.Join(' ', text.Replace('\0', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    private static string CleanMaker(string? make)
    {
        var text = Clean(make);
        foreach (var suffix in CompanySuffixes)
        {
            if (text.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                text = text[..^suffix.Length].TrimEnd(',', ' ');
                break;
            }
        }

        // «SAMSUNG» and «NIKON» are written in capitals by the firmware and Samsung phones write «samsung»; «OnePlus» and «iPhone» keep their own
        var plain = text.All(c => !char.IsLetter(c) || char.IsUpper(c)) || text.All(c => !char.IsLetter(c) || char.IsLower(c));
        return text.Length > 0 && plain ? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text.ToLowerInvariant()) : text;
    }

    /// <summary>A body serial number when it really tells two bodies apart (not empty, not zeros, not a placeholder).</summary>
    private static string? CleanSerial(string? serial)
    {
        var text = Clean(serial);
        if (text.Length < 4 || text.All(c => c == '0') || text.All(c => c == text[0]) || text.Equals("unknown", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return text;
    }
}
