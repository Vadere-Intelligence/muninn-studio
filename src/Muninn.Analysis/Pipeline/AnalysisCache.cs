using System.Security.Cryptography;
using System.Text.Json;
using Muninn.Analysis.Contract;

namespace Muninn.Analysis.Pipeline;

public sealed class RawFace
{
    public float X { get; set; }

    public float Y { get; set; }

    public float W { get; set; }

    public float H { get; set; }

    public float Score { get; set; }

    public float[] Landmarks { get; set; } = Array.Empty<float>();

    /// <summary>SFace 128-d unit vector.</summary>
    public float[] Embedding { get; set; } = Array.Empty<float>();

    public double EyeOpenness { get; set; }

    public bool EyesClosed { get; set; }

    public bool CutOff { get; set; }
}

/// <summary>Everything computed from a single photo file; cached by content hash so groups/people can be recomputed cheaply.</summary>
public sealed class PhotoRaw
{
    public int Schema { get; set; }

    public string Hash { get; set; } = "";

    public int Width { get; set; }

    public int Height { get; set; }

    public DateTimeOffset? TakenAt { get; set; }

    public string TakenAtSource { get; set; } = TakenAtSources.Mtime;

    public Gps? Gps { get; set; }

    /// <summary>From a Google Takeout sidecar: starred in Google Photos, the person's own description, the names of the people tagged.</summary>
    public bool Favourite { get; set; }

    public string? Description { get; set; }

    public List<string> People { get; set; } = new();

    public double Sharpness { get; set; }

    public double SharpnessRaw { get; set; }

    /// <summary>The decoder found the file truncated or damaged.</summary>
    public bool Damaged { get; set; }

    public double ExposureScore { get; set; }

    public double MeanLuma { get; set; }

    public double ClippedDark { get; set; }

    public double ClippedBright { get; set; }

    public double Noise { get; set; }

    public double Aesthetic { get; set; }

    public ulong PHash { get; set; }

    public ulong DHash { get; set; }

    /// <summary>CLIP ViT-L/14 unit vector.</summary>
    public float[] Embedding { get; set; } = Array.Empty<float>();

    public List<RawFace> Faces { get; set; } = new();

    public FocusRegionDto Focus { get; set; } = new();
}

public sealed class AnalysisCache
{
    /// <summary>Bump when the analysis changes in a way that invalidates cached results.</summary>
    public const int Schema = 8;

    private readonly string _dir;

    public AnalysisCache(string? directory = null)
    {
        _dir = directory ?? DefaultDirectory();
        Directory.CreateDirectory(_dir);
    }

    public static string DefaultDirectory()
    {
        return Muninn.Core.Platforms.PlatformPaths.AnalysisCache();
    }

    public string Directory_ => _dir;

    public static string HashFile(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    /// <summary>Videos up to this size are hashed whole, like photos.</summary>
    public const long WholeVideoBytes = 64L << 20;

    private const int VideoBlocks = 16;
    private const int VideoBlockBytes = 1 << 20;

    /// <summary>
    /// What identifies a video in the caches. A big one is not read whole (that is the time of copying it): its size and sixteen blocks of one megabyte
    /// spread from its beginning to its end. A file changed in place, with the same size and only between those blocks, would pass for the old one; the
    /// date in <see cref="FileHashIndex"/> does not help there, as this value is what the caches are named after.
    /// </summary>
    public static string HashVideo(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.RandomAccess);
        var length = fs.Length;
        if (length <= WholeVideoBytes)
        {
            return HashFile(path);
        }

        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(System.Text.Encoding.ASCII.GetBytes($"muninn-video-1|{length.ToString(System.Globalization.CultureInfo.InvariantCulture)}|"));
        var block = new byte[VideoBlockBytes];
        for (var i = 0; i < VideoBlocks; i++)
        {
            fs.Position = (long)((length - VideoBlockBytes) * (i / (double)(VideoBlocks - 1)));
            fs.ReadExactly(block);
            sha.AppendData(block);
        }

        return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
    }

    /// <summary>The whole analysis of a photo, or null.</summary>
    public PhotoRaw? TryGetPhoto(string hash) => ReadPhoto(hash, ".photo.json");

    /// <summary>What the framing of a photo needs (faces, subject): from its whole analysis when there is one, otherwise from the short one of a photo added by hand.</summary>
    public PhotoRaw? TryGetFraming(string hash) => TryGetPhoto(hash) ?? ReadPhoto(hash, ".framing.json");

    private PhotoRaw? ReadPhoto(string hash, string suffix)
    {
        var path = Path.Combine(_dir, hash + suffix);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var raw = JsonSerializer.Deserialize<PhotoRaw>(File.ReadAllBytes(path), AnalysisJson.Compact);
            return raw is { } r && r.Schema == Schema ? r : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // damaged, or held for a moment by a scanner on Windows: a cache miss, never a failed analysis
            return null;
        }
    }

    public void PutPhoto(PhotoRaw raw) => WritePhoto(raw, ".photo.json");

    /// <summary>Keeps an analysis made without CLIP apart, so nothing takes it for a whole one.</summary>
    public void PutFraming(PhotoRaw raw) => WritePhoto(raw, ".framing.json");

    private void WritePhoto(PhotoRaw raw, string suffix)
    {
        raw.Schema = Schema;
        var path = Path.Combine(_dir, raw.Hash + suffix);
        var tmp = $"{path}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        File.WriteAllBytes(tmp, JsonSerializer.SerializeToUtf8Bytes(raw, AnalysisJson.Compact));
        File.Move(tmp, path, true);
    }

    public VideoEntry? TryGetVideo(string hash)
    {
        var path = Path.Combine(_dir, hash + ".video.json");
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var wrapper = JsonSerializer.Deserialize<VideoCacheEntry>(File.ReadAllBytes(path), AnalysisJson.Compact);
            return wrapper is { Schema: Schema } w ? w.Video : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // damaged, or held for a moment by a scanner on Windows: a cache miss, never a failed analysis
            return null;
        }
    }

    public void PutVideo(VideoEntry video)
    {
        var path = Path.Combine(_dir, video.Hash + ".video.json");
        var tmp = $"{path}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        File.WriteAllBytes(tmp, JsonSerializer.SerializeToUtf8Bytes(new VideoCacheEntry { Schema = Schema, Video = video }, AnalysisJson.Compact));
        File.Move(tmp, path, true);
    }

    private sealed class VideoCacheEntry
    {
        public int Schema { get; set; }

        public VideoEntry Video { get; set; } = new();
    }
}
