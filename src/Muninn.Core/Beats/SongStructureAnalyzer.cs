using System.Numerics;

namespace Muninn.Core.Beats;

/// <summary>
/// Finds the sections of a song from its samples and its beat analysis, with no model and nothing from the network.
/// The song is cut into bars (the downbeats of the beat analysis); every bar gets a small feature vector (loudness, brightness, band energies, chroma);
/// section changes are the peaks of a novelty curve (a checkerboard kernel over the bar-to-bar self-similarity matrix, plus the step in loudness),
/// so a boundary always lands on a downbeat. Sections that sound alike (their bars match one by one) share a group; the group of repeated, energetic sections
/// is the chorus. See BEAT_ANALYSIS.md for the limits.
/// </summary>
public static class SongStructureAnalyzer
{
    private const int FftSize = 2048;
    private const int Hop = 1024;
    private const int MinBars = 4;

    /// <summary>A section longer than this many bars is split at its best novelty peak.</summary>
    private const int MaxBars = 20;
    private const int SplitMargin = 8;

    /// <summary>
    /// Most bars that are compared with each other: the similarity matrix grows with the square of the bars (a four-hour file at 120 BPM would need about 1 GB),
    /// so a longer song is analysed in groups of whole bars (still cut on downbeats). Songs up to about an hour at 120 BPM are analysed bar by bar as before.
    /// </summary>
    internal const int MaxAnalysedBars = 2048;

    /// <summary>The weakest novelty a long section is split at: below it the song really is one stretch.</summary>
    private const double SplitFloor = 0.12;
    private static readonly double[] BandEdgesHz = { 60, 150, 300, 600, 1200, 2400, 4800, 9600 };

    /// <summary>Same group when the bars of two sections are this alike on average (0..1).</summary>
    private const double SameGroup = 0.72;

    /// <summary>Sections of the song, or one section covering everything when it is too short or too flat to tell.</summary>
    public static SongStructure Analyze(float[] samples, int sampleRate, BeatAnalysis beats)
    {
        var duration = samples.Length / (double)sampleRate;
        if (duration < 1)
        {
            return Single(duration, 0.5);
        }

        var frames = Frames(samples, sampleRate);
        var edges = BarEdges(beats, duration);
        var bars = BarFeatures(frames, edges);
        var n = bars.Count;
        if (n < 2 * MinBars)
        {
            return Single(duration, n == 0 ? 0.5 : MeanEnergy(Energies(bars)));
        }

        var energy = Energies(bars);
        var vectors = Vectors(bars);
        var similarity = Similarity(vectors);
        var boundaries = PickBoundaries(similarity, energy);

        var sections = new List<(int From, int To)>();
        var from = 0;
        foreach (var b in boundaries)
        {
            sections.Add((from, b));
            from = b;
        }

        sections.Add((from, n));
        var groups = Group(sections, similarity, energy);
        var sectionEnergy = sections.Select(s => MeanEnergy(energy.Skip(s.From).Take(s.To - s.From))).ToList();
        var labels = Label(sections.Count, groups, sectionEnergy, sections.Select(x => (x.To - x.From) / (double)n).ToList());

        var result = new List<SongSection>();
        for (var i = 0; i < sections.Count; i++)
        {
            var e = labels[i] == SectionLabels.Chorus ? Math.Max(sectionEnergy[i], 0.8) : sectionEnergy[i];
            var start = i == 0 ? 0 : edges[sections[i].From];
            var end = i == sections.Count - 1 ? duration : edges[sections[i].To];
            result.Add(new SongSection(Math.Round(start, 3), Math.Round(end, 3), Math.Round(e, 3), labels[i], groups[i]));
        }

        return new SongStructure { Duration = Math.Round(duration, 3), Sections = result };
    }

    private static SongStructure Single(double duration, double energy)
    {
        return new SongStructure
        {
            Duration = Math.Round(duration, 3),
            Sections = new List<SongSection> { new(0, Math.Round(duration, 3), Math.Round(energy, 3), SectionLabels.Verse, 0) },
        };
    }

    // ---- frames ----

    private sealed record FrameSet(double[] Time, double[] Rms, double[] Centroid, double[][] Bands, double[][] Chroma);

    private static FrameSet Frames(float[] samples, int sampleRate)
    {
        var count = Math.Max(0, ((samples.Length - FftSize) / Hop) + 1);
        var time = new double[count];
        var rms = new double[count];
        var centroid = new double[count];
        var bands = new double[count][];
        var chroma = new double[count][];
        var window = new double[FftSize];
        for (var i = 0; i < FftSize; i++)
        {
            window[i] = 0.5 - (0.5 * Math.Cos(2 * Math.PI * i / (FftSize - 1)));
        }

        var buffer = new Complex[FftSize];
        var binHz = (double)sampleRate / FftSize;
        var nyquist = sampleRate / 2.0;
        var bandOf = new int[(FftSize / 2) + 1];
        var pitchClass = new int[(FftSize / 2) + 1];
        for (var k = 0; k < bandOf.Length; k++)
        {
            var hz = k * binHz;
            bandOf[k] = -1;
            for (var b = 0; b < BandEdgesHz.Length - 1; b++)
            {
                if (hz >= BandEdgesHz[b] && hz < BandEdgesHz[b + 1] && hz < nyquist)
                {
                    bandOf[k] = b;
                }
            }

            pitchClass[k] = hz is >= 60 and <= 4000 ? (((int)Math.Round((12 * Math.Log2(hz / 440.0)) + 69) % 12) + 12) % 12 : -1;
        }

        for (var f = 0; f < count; f++)
        {
            var offset = f * Hop;
            double sq = 0;
            for (var i = 0; i < FftSize; i++)
            {
                var s = samples[offset + i];
                sq += s * s;
                buffer[i] = new Complex(s * window[i], 0);
            }

            Fft(buffer);
            var band = new double[BandEdgesHz.Length - 1];
            var pc = new double[12];
            double mag = 0, weighted = 0;
            for (var k = 1; k <= FftSize / 2; k++)
            {
                var m = buffer[k].Magnitude;
                mag += m;
                weighted += m * k * binHz;
                if (bandOf[k] >= 0)
                {
                    band[bandOf[k]] += m;
                }

                if (pitchClass[k] >= 0)
                {
                    pc[pitchClass[k]] += m;
                }
            }

            for (var b = 0; b < band.Length; b++)
            {
                band[b] = Math.Log(1 + band[b]);
            }

            time[f] = (offset + (FftSize / 2.0)) / sampleRate;
            rms[f] = Math.Sqrt(sq / FftSize);
            centroid[f] = mag > 1e-9 ? weighted / mag : 0;
            bands[f] = band;
            chroma[f] = pc;
        }

        return new FrameSet(time, rms, centroid, bands, chroma);
    }

    private static void Fft(Complex[] a)
    {
        var n = a.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
            {
                j ^= bit;
            }

            j ^= bit;
            if (i < j)
            {
                (a[i], a[j]) = (a[j], a[i]);
            }
        }

        for (var len = 2; len <= n; len <<= 1)
        {
            var step = Complex.FromPolarCoordinates(1, -2 * Math.PI / len);
            for (var i = 0; i < n; i += len)
            {
                var w = Complex.One;
                for (var k = 0; k < len / 2; k++)
                {
                    var u = a[i + k];
                    var v = a[i + k + (len / 2)] * w;
                    a[i + k] = u + v;
                    a[i + k + (len / 2)] = u - v;
                    w *= step;
                }
            }
        }
    }

    // ---- bars ----

    /// <summary>
    /// Bar boundaries in seconds: 0, the downbeats (a regular grid when there are too few) and the end of the audio. Bars shorter than half a bar are merged, and a song
    /// of more than <see cref="MaxAnalysedBars"/> bars keeps every second (third...) downbeat so it has at most that many.
    /// </summary>
    internal static List<double> BarEdges(BeatAnalysis beats, double duration)
    {
        var barLength = beats.Bpm > 0 ? 240.0 / beats.Bpm : 2.4;
        var downs = beats.EffectiveDownbeats().Where(d => d > 0 && d < duration).OrderBy(d => d).ToList();
        var edges = new List<double> { 0 };
        if (downs.Count < 3)
        {
            for (var t = barLength; t < duration; t += barLength)
            {
                edges.Add(t);
            }
        }
        else
        {
            edges.AddRange(downs);
        }

        var merged = new List<double> { 0 };
        foreach (var e in edges.Skip(1))
        {
            if (e - merged[^1] >= 0.5 * barLength && duration - e >= 0.5 * barLength)
            {
                merged.Add(e);
            }
        }

        merged.Add(duration);
        if (merged.Count - 1 <= MaxAnalysedBars)
        {
            return merged;
        }

        var step = (int)Math.Ceiling((merged.Count - 1) / (double)MaxAnalysedBars);
        var thinned = new List<double> { 0 };
        for (var i = step; i < merged.Count - 1; i += step)
        {
            thinned.Add(merged[i]);
        }

        thinned.Add(duration);
        return thinned;
    }

    private sealed record Bar(double Loud, double Centroid, double[] Bands, double[] Chroma);

    private static List<Bar> BarFeatures(FrameSet frames, List<double> edges)
    {
        var bars = new List<Bar>();
        var cursor = 0;
        for (var i = 0; i < edges.Count - 1; i++)
        {
            var rms = 0.0;
            var centroid = 0.0;
            var band = new double[BandEdgesHz.Length - 1];
            var chroma = new double[12];
            var count = 0;
            while (cursor < frames.Time.Length && frames.Time[cursor] < edges[i + 1])
            {
                if (frames.Time[cursor] >= edges[i])
                {
                    rms += frames.Rms[cursor] * frames.Rms[cursor];
                    centroid += frames.Centroid[cursor];
                    for (var b = 0; b < band.Length; b++)
                    {
                        band[b] += frames.Bands[cursor][b];
                    }

                    var total = frames.Chroma[cursor].Sum();
                    for (var c = 0; c < 12; c++)
                    {
                        chroma[c] += total > 1e-9 ? frames.Chroma[cursor][c] / total : 0;
                    }

                    count++;
                }

                cursor++;
            }

            if (count == 0)
            {
                bars.Add(bars.Count > 0 ? bars[^1] : new Bar(-90, 0, band, chroma));
                continue;
            }

            for (var b = 0; b < band.Length; b++)
            {
                band[b] /= count;
            }

            for (var c = 0; c < 12; c++)
            {
                chroma[c] /= count;
            }

            bars.Add(new Bar(20 * Math.Log10(Math.Max(Math.Sqrt(rms / count), 1e-6)), centroid / count, band, chroma));
        }

        return bars;
    }

    /// <summary>Energy of every bar, 0..1 relative to the song: mostly loudness, a little brightness. A song as even as a tone gives 0.5 everywhere.</summary>
    private static double[] Energies(List<Bar> bars)
    {
        static double[] Normalised(double[] values, double minimumSpread)
        {
            var sorted = values.OrderBy(v => v).ToArray();
            var low = sorted[(int)(0.05 * (sorted.Length - 1))];
            var high = sorted[(int)Math.Ceiling(0.95 * (sorted.Length - 1))];
            if (high - low < minimumSpread)
            {
                return values.Select(_ => 0.5).ToArray();
            }

            return values.Select(v => Math.Clamp((v - low) / (high - low), 0, 1)).ToArray();
        }

        var loud = Normalised(bars.Select(b => b.Loud).ToArray(), 2.5);
        var bright = Normalised(bars.Select(b => b.Centroid).ToArray(), 150);
        return Enumerable.Range(0, bars.Count).Select(i => (0.8 * loud[i]) + (0.2 * bright[i])).ToArray();
    }

    private static double MeanEnergy(IEnumerable<double> values)
    {
        var list = values.ToList();
        return list.Count == 0 ? 0.5 : list.Average();
    }

    // ---- similarity and novelty ----

    private static double[][] Vectors(List<Bar> bars)
    {
        var dims = 1 + bars[0].Bands.Length + 12;
        var raw = bars.Select(b => new[] { b.Loud }.Concat(b.Bands).Concat(b.Chroma).ToArray()).ToArray();
        var weight = new double[dims];
        weight[0] = 1.5;
        for (var d = 1; d < dims; d++)
        {
            weight[d] = d <= bars[0].Bands.Length ? 1.0 : 0.8;
        }

        var result = bars.Select(_ => new double[dims]).ToArray();
        for (var d = 0; d < dims; d++)
        {
            var mean = raw.Average(r => r[d]);
            var sd = Math.Sqrt(raw.Average(r => (r[d] - mean) * (r[d] - mean)));
            for (var i = 0; i < raw.Length; i++)
            {
                result[i][d] = sd < 1e-9 ? 0 : weight[d] * (raw[i][d] - mean) / sd;
            }
        }

        return result;
    }

    /// <summary>Bar-to-bar similarity in 0..1 (1 = the same sound): a Gaussian of the distance between the feature vectors.</summary>
    private static double[,] Similarity(double[][] vectors)
    {
        var n = vectors.Length;
        var distance = new double[n, n];
        var all = new List<double>();
        for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                double s = 0;
                for (var d = 0; d < vectors[i].Length; d++)
                {
                    var diff = vectors[i][d] - vectors[j][d];
                    s += diff * diff;
                }

                distance[i, j] = s;
                distance[j, i] = s;
                all.Add(s);
            }
        }

        all.Sort();
        var sigma = all.Count == 0 ? 1.0 : Math.Max(1e-6, all[all.Count / 2]);

        // in place: one n x n matrix instead of two
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
            {
                distance[i, j] = i == j ? 1.0 : Math.Exp(-distance[i, j] / (2 * sigma));
            }
        }

        return distance;
    }

    /// <summary>Bar numbers (1..n-1) where a new section starts: peaks of the novelty curve, strongest first, at least <see cref="MinBars"/> bars apart and from both ends.</summary>
    private static List<int> PickBoundaries(double[,] s, double[] energy)
    {
        var n = energy.Length;
        var novelty = new double[n + 1];
        for (var b = 1; b < n; b++)
        {
            var l = Math.Min(4, Math.Min(b, n - b));
            double within = 0, cross = 0;
            var withinCount = 0;
            var crossCount = 0;
            for (var i = b - l; i < b + l; i++)
            {
                for (var j = b - l; j < b + l; j++)
                {
                    if (i == j)
                    {
                        continue;
                    }

                    if ((i < b) == (j < b))
                    {
                        within += s[i, j];
                        withinCount++;
                    }
                    else
                    {
                        cross += s[i, j];
                        crossCount++;
                    }
                }
            }

            var foote = (withinCount > 0 ? within / withinCount : 0) - (crossCount > 0 ? cross / crossCount : 0);
            var before = MeanEnergy(energy.Skip(b - l).Take(l));
            var after = MeanEnergy(energy.Skip(b).Take(l));
            novelty[b] = Math.Max(0, foote) + (1.2 * Math.Abs(after - before));
        }

        var values = novelty.Skip(1).Take(n - 1).ToArray();
        var mean = values.Average();
        var sd = Math.Sqrt(values.Average(v => (v - mean) * (v - mean)));
        var threshold = Math.Max(0.25, mean + (0.5 * sd));
        var candidates = new List<int>();
        for (var b = MinBars; b <= n - MinBars; b++)
        {
            var isPeak = true;
            for (var k = Math.Max(1, b - 2); k <= Math.Min(n - 1, b + 2); k++)
            {
                if (novelty[k] > novelty[b] || (novelty[k] == novelty[b] && k < b))
                {
                    isPeak = false;
                    break;
                }
            }

            if (isPeak && novelty[b] >= threshold)
            {
                candidates.Add(b);
            }
        }

        var accepted = new List<int>();
        foreach (var b in candidates.OrderByDescending(c => novelty[c]).ThenBy(c => c))
        {
            if (accepted.All(a => Math.Abs(a - b) >= MinBars))
            {
                accepted.Add(b);
            }
        }

        accepted.Sort();

        // Real songs rarely keep one section for more than a couple of phrases: a section longer than MaxBars is split at its strongest novelty peak
        // (even a weak one, at least SplitMargin bars from both ends) so a long calm stretch with a small change in it is not one block.
        while (true)
        {
            var edges = new List<int> { 0 };
            edges.AddRange(accepted);
            edges.Add(n);
            var split = -1;
            var splitNovelty = 0.0;
            for (var i = 0; i < edges.Count - 1; i++)
            {
                if (edges[i + 1] - edges[i] <= MaxBars)
                {
                    continue;
                }

                for (var b = edges[i] + SplitMargin; b <= edges[i + 1] - SplitMargin; b++)
                {
                    var isPeak = true;
                    for (var k = Math.Max(1, b - 2); k <= Math.Min(n - 1, b + 2); k++)
                    {
                        if (novelty[k] > novelty[b] || (novelty[k] == novelty[b] && k < b))
                        {
                            isPeak = false;
                            break;
                        }
                    }

                    if (isPeak && novelty[b] > Math.Max(splitNovelty, SplitFloor))
                    {
                        splitNovelty = novelty[b];
                        split = b;
                    }
                }
            }

            if (split < 0)
            {
                break;
            }

            accepted.Add(split);
            accepted.Sort();
        }

        return accepted;
    }

    // ---- grouping and labels ----

    /// <summary>Group number of every section: sections whose bars match one by one (from the start of each) share a group.</summary>
    private static int[] Group(List<(int From, int To)> sections, double[,] s, double[] energy)
    {
        var groups = new int[sections.Count];
        var representatives = new List<int>();
        for (var i = 0; i < sections.Count; i++)
        {
            groups[i] = -1;
            for (var g = 0; g < representatives.Count && groups[i] < 0; g++)
            {
                var r = representatives[g];
                if (Alike(sections[i], sections[r], s, energy))
                {
                    groups[i] = g;
                }
            }

            if (groups[i] < 0)
            {
                groups[i] = representatives.Count;
                representatives.Add(i);
            }
        }

        return groups;
    }

    private static bool Alike((int From, int To) a, (int From, int To) b, double[,] s, double[] energy)
    {
        var la = a.To - a.From;
        var lb = b.To - b.From;
        var shared = Math.Min(la, lb);
        if (shared < 2 || Math.Max(la, lb) > 2.5 * shared)
        {
            return false;
        }

        double sum = 0;
        for (var k = 0; k < shared; k++)
        {
            sum += s[a.From + k, b.From + k];
        }

        var ea = MeanEnergy(energy.Skip(a.From).Take(la));
        var eb = MeanEnergy(energy.Skip(b.From).Take(lb));
        return sum / shared >= SameGroup && Math.Abs(ea - eb) <= 0.3;
    }

    private static string[] Label(int count, int[] groups, List<double> energy, List<double> share)
    {
        var labels = Enumerable.Repeat(SectionLabels.Verse, count).ToArray();
        var members = groups.Select((g, i) => (g, i)).GroupBy(x => x.g).ToDictionary(x => x.Key, x => x.Select(y => y.i).ToList());

        // Chorus: the repeated group with the most energy (at least a bit above the middle of the song).
        var best = -1;
        var bestEnergy = 0.55;
        foreach (var (group, list) in members)
        {
            if (list.Count < 2)
            {
                continue;
            }

            var mean = list.Average(i => energy[i]);
            if (mean > bestEnergy)
            {
                bestEnergy = mean;
                best = group;
            }
        }

        if (best >= 0)
        {
            foreach (var i in members[best])
            {
                labels[i] = SectionLabels.Chorus;
            }
        }

        if (count > 1)
        {
            if (labels[0] != SectionLabels.Chorus && share[0] <= 0.45 && (energy[0] < 0.6 || energy[0] <= energy[1]))
            {
                labels[0] = SectionLabels.Intro;
            }

            if (labels[^1] != SectionLabels.Chorus && share[^1] <= 0.45 && (energy[^1] < 0.5 || energy[^1] <= energy[^2]))
            {
                labels[^1] = SectionLabels.Outro;
            }
        }

        var firstChorus = Array.IndexOf(labels, SectionLabels.Chorus);
        if (firstChorus >= 0)
        {
            for (var i = firstChorus + 1; i < count - 1; i++)
            {
                if (labels[i] == SectionLabels.Verse && members[groups[i]].Count == 1 && Array.IndexOf(labels, SectionLabels.Chorus, i + 1) >= 0)
                {
                    labels[i] = SectionLabels.Bridge;
                }
            }
        }

        return labels;
    }
}
