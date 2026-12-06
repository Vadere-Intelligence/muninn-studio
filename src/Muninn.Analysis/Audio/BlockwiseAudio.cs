namespace Muninn.Analysis.Audio;

/// <summary>
/// Runs a three-way split over a recording of any length with a memory use that does not grow with it: the raw float32 file is read in blocks of
/// <see cref="BlockSeconds"/> that overlap by <see cref="OverlapSeconds"/>, each block goes through the splitter and the results are written straight to
/// three WAV files, the overlaps cross-faded linearly (the two parts always add up to the input, so the faded sum still does).
/// </summary>
public static class BlockwiseAudio
{
    /// <summary>Length of one block, in seconds.</summary>
    public const double BlockSeconds = 40;

    /// <summary>How much consecutive blocks share, in seconds: the edge of a block has less context for the steady level, so it is faded out over this stretch.</summary>
    public const double OverlapSeconds = 4;

    /// <summary>Splits one block (planar samples) into voices, music and noise, same length as the block.</summary>
    public delegate (float[][] Voices, float[][] Music, float[][] Noise) BlockProcessor(float[][] block, CancellationToken ct);

    /// <summary>Mean and standard deviation of the mono mix of a raw float32 stereo file, read in pieces (the reference normalises with these).</summary>
    public static (double Mean, double Std) MixStatistics(string rawPath, int channels, CancellationToken ct)
    {
        var frames = WavFile.RawFrames(rawPath, channels);
        const int piece = 1 << 18;
        double sum = 0;
        for (long at = 0; at < frames; at += piece)
        {
            ct.ThrowIfCancellationRequested();
            var chunk = WavFile.ReadRawFloat(rawPath, channels, at, (int)Math.Min(piece, frames - at));
            for (var i = 0; i < chunk[0].Length; i++)
            {
                sum += Mono(chunk, i);
            }
        }

        var mean = frames > 0 ? sum / frames : 0;
        double variance = 0;
        for (long at = 0; at < frames; at += piece)
        {
            ct.ThrowIfCancellationRequested();
            var chunk = WavFile.ReadRawFloat(rawPath, channels, at, (int)Math.Min(piece, frames - at));
            for (var i = 0; i < chunk[0].Length; i++)
            {
                var d = Mono(chunk, i) - mean;
                variance += d * d;
            }
        }

        return (mean, Math.Sqrt(variance / Math.Max(1, frames - 1)));
    }

    private static double Mono(float[][] chunk, int i)
    {
        return chunk.Length >= 2 ? (chunk[0][i] + chunk[1][i]) * 0.5 : chunk[0][i];
    }

    /// <summary>
    /// Processes <paramref name="rawPath"/> block by block and writes the three results. Returns the number of blocks and frames written.
    /// <paramref name="onBlock"/> is told how many blocks were processed (of how many) after each one.
    /// </summary>
    public static (int Blocks, long Frames) Run(
        string rawPath,
        int channels,
        int sampleRate,
        string voicesPath,
        string musicPath,
        string noisePath,
        BlockProcessor process,
        double blockSeconds,
        double overlapSeconds,
        Action<int, int>? onBlock,
        CancellationToken ct)
    {
        var total = WavFile.RawFrames(rawPath, channels);
        var blockFrames = (int)Math.Round(blockSeconds * sampleRate);
        var overlap = (int)Math.Round(overlapSeconds * sampleRate);
        if (blockFrames <= 2 * overlap)
        {
            throw new ArgumentException("The block must be longer than twice the overlap.");
        }

        var stride = blockFrames - overlap;
        var expected = total <= blockFrames ? 1 : (int)Math.Ceiling((total - overlap) / (double)stride);
        using var writers = new[]
        {
            new Wav16Writer(voicesPath, channels, sampleRate),
            new Wav16Writer(musicPath, channels, sampleRate),
            new Wav16Writer(noisePath, channels, sampleRate),
        }.AsDisposable();
        var tail = new float[3][][];
        var blocks = 0;
        long written = 0;
        for (long start = 0; ; start += stride)
        {
            ct.ThrowIfCancellationRequested();
            var length = (int)Math.Min(blockFrames, total - start);
            var last = start + length >= total;
            var block = WavFile.ReadRawFloat(rawPath, channels, start, length);
            var (voices, music, noise) = process(block, ct);
            var results = new[] { voices, music, noise };
            var head = start == 0 ? 0 : overlap;
            var keepTail = last ? 0 : overlap;
            for (var s = 0; s < 3; s++)
            {
                if (head > 0)
                {
                    for (var c = 0; c < channels; c++)
                    {
                        for (var i = 0; i < overlap; i++)
                        {
                            var w = (i + 0.5f) / overlap;
                            results[s][c][i] = (tail[s][c][i] * (1 - w)) + (results[s][c][i] * w);
                        }
                    }
                }

                var count = length - keepTail;
                writers.Items[s].Write(results[s], 0, count);
                if (keepTail > 0)
                {
                    tail[s] = new float[channels][];
                    for (var c = 0; c < channels; c++)
                    {
                        tail[s][c] = results[s][c].AsSpan(length - keepTail, keepTail).ToArray();
                    }
                }
            }

            written += length - keepTail;
            blocks++;
            onBlock?.Invoke(blocks, Math.Max(expected, blocks));
            if (last)
            {
                break;
            }
        }

        return (blocks, written);
    }

    private sealed class Disposables : IDisposable
    {
        public Disposables(Wav16Writer[] items)
        {
            Items = items;
        }

        public Wav16Writer[] Items { get; }

        public void Dispose()
        {
            foreach (var item in Items)
            {
                item.Dispose();
            }
        }
    }

    private static Disposables AsDisposable(this Wav16Writer[] items)
    {
        return new Disposables(items);
    }
}
