namespace Muninn.Analysis.Erase.Video;

/// <summary>A run of frames [<see cref="Start"/>, <see cref="End"/>) filled in one go.</summary>
public sealed record VideoChunk(int Start, int End)
{
    public int Length => End - Start;
}

/// <summary>
/// The video is filled in overlapping chunks so that each fits the graphics card; where two chunks overlap their answers are cross-faded so no seam
/// shows. A chunk without any masked frame is skipped (there is nothing to fill in it).
/// </summary>
public static class VideoChunks
{
    /// <summary>Chunks of at most <paramref name="length"/> frames that overlap by <paramref name="overlap"/> frames and together cover [0, <paramref name="total"/>).</summary>
    public static List<VideoChunk> Plan(int total, int length, int overlap)
    {
        var chunks = new List<VideoChunk>();
        if (total <= 0)
        {
            return chunks;
        }

        length = Math.Max(2, length);
        overlap = Math.Clamp(overlap, 0, (length / 2) - 1);
        if (total <= length)
        {
            chunks.Add(new VideoChunk(0, total));
            return chunks;
        }

        var step = length - overlap;
        var start = 0;
        while (true)
        {
            var end = Math.Min(total, start + length);
            if (end >= total)
            {
                // The last chunk is pulled back so it is as long as the others (a short one would have little context).
                start = Math.Max(chunks.Count > 0 ? chunks[^1].Start + 1 : 0, total - length);
                chunks.Add(new VideoChunk(start, total));
                break;
            }

            chunks.Add(new VideoChunk(start, end));
            start += step;
        }

        return chunks;
    }

    /// <summary>
    /// Which chunks answer for <paramref name="frame"/> and with what weight (the weights add up to 1). In an overlap the earlier chunk fades out
    /// and the later one fades in, linearly over the frames both cover.
    /// </summary>
    public static List<(int Chunk, double Weight)> Weights(IReadOnlyList<VideoChunk> chunks, int frame)
    {
        var covering = new List<int>();
        for (var i = 0; i < chunks.Count; i++)
        {
            if (frame >= chunks[i].Start && frame < chunks[i].End)
            {
                covering.Add(i);
            }
        }

        if (covering.Count <= 1)
        {
            return covering.Select(i => (i, 1.0)).ToList();
        }

        // Triangular window per chunk (the first chunk does not fade in, the last does not fade out), normalised.
        var raw = new List<(int, double)>();
        foreach (var i in covering)
        {
            var left = i == 0 ? double.MaxValue : frame - chunks[i].Start + 1.0;
            var right = i == chunks.Count - 1 ? double.MaxValue : chunks[i].End - frame;
            raw.Add((i, Math.Max(1e-3, Math.Min(left, right))));
        }

        var sum = raw.Sum(r => r.Item2);
        return raw.Select(r => (r.Item1, r.Item2 / sum)).ToList();
    }

    /// <summary>True when some frame in the chunk has a mask.</summary>
    public static bool HasMask(VideoChunk chunk, IReadOnlyList<bool> masked)
    {
        for (var i = chunk.Start; i < chunk.End && i < masked.Count; i++)
        {
            if (masked[i])
            {
                return true;
            }
        }

        return false;
    }
}
