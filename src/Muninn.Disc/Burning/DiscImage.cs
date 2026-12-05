using System.Text;

namespace Muninn.Disc.Burning;

/// <summary>What a disc image is, which decides the blank media it can go on.</summary>
public enum DiscImageKind
{
    /// <summary>Blu-ray or UHD (BDMV): BD-R or BD-RE only.</summary>
    BluRay,

    /// <summary>DVD-Video (VIDEO_TS): a recordable DVD only; on a Blu-ray disc DVD players cannot read it.</summary>
    Dvd,

    /// <summary>AVCHD (BDMV on a DVD-sized image): a recordable DVD or a Blu-ray disc.</summary>
    Avchd,
}

/// <summary>Reads the kind of a disc image from the folders at the root of its ISO 9660 file system (read-only, a few sectors).</summary>
public static class DiscImage
{
    private const int Sector = 2048;

    /// <summary>
    /// The kind named by the caller (<c>dvd</c>, <c>avchd</c>, <c>bluray</c>, <c>uhd</c>) or, without one, read from the image: <c>VIDEO_TS</c> at the
    /// root is a DVD; anything else is taken as a Blu-ray, the strictest choice.
    /// </summary>
    public static DiscImageKind Resolve(string iso, string? format = null)
    {
        switch (format?.Trim().ToLowerInvariant())
        {
            case "dvd":
                return DiscImageKind.Dvd;
            case "avchd":
                return DiscImageKind.Avchd;
            case "bluray" or "bd" or "uhd":
                return DiscImageKind.BluRay;
        }

        return RootNames(iso).Contains("VIDEO_TS") ? DiscImageKind.Dvd : DiscImageKind.BluRay;
    }

    /// <summary>The names at the root of the image's ISO 9660 file system, upper case; empty when it has none (UDF only) or cannot be read.</summary>
    public static HashSet<string> RootNames(string iso)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var stream = new FileStream(iso, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var descriptor = new byte[Sector];
            for (var lba = 16; lba < 32; lba++)
            {
                if (!ReadSector(stream, lba, descriptor) || Encoding.ASCII.GetString(descriptor, 1, 5) != "CD001")
                {
                    return names;
                }

                if (descriptor[0] == 255)
                {
                    return names;
                }

                if (descriptor[0] != 1)
                {
                    continue;
                }

                // Primary volume descriptor: the root directory record starts at byte 156.
                var extent = BitConverter.ToUInt32(descriptor, 156 + 2);
                var length = (int)Math.Min(BitConverter.ToUInt32(descriptor, 156 + 10), 64 * 1024);
                var directory = new byte[(length + Sector - 1) / Sector * Sector];
                stream.Position = (long)extent * Sector;
                stream.ReadExactly(directory, 0, directory.Length);
                var pos = 0;
                while (pos < length)
                {
                    var recordLength = directory[pos];
                    if (recordLength == 0)
                    {
                        // records never cross a sector: the rest of this sector is padding
                        pos = ((pos / Sector) + 1) * Sector;
                        continue;
                    }

                    var nameLength = directory[pos + 32];
                    if (pos + 33 + nameLength > directory.Length)
                    {
                        break;
                    }

                    if (nameLength > 1 || (directory[pos + 33] != 0 && directory[pos + 33] != 1))
                    {
                        var name = Encoding.ASCII.GetString(directory, pos + 33, nameLength);
                        var version = name.IndexOf(';');
                        names.Add((version >= 0 ? name[..version] : name).TrimEnd('.'));
                    }

                    pos += recordLength;
                }

                return names;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // not an ISO 9660 image, or cut short: nothing is known about it
        }

        return names;
    }

    private static bool ReadSector(Stream stream, long lba, byte[] buffer)
    {
        if ((lba + 1) * Sector > stream.Length)
        {
            return false;
        }

        stream.Position = lba * Sector;
        stream.ReadExactly(buffer, 0, Sector);
        return true;
    }
}
