using Muninn.Analysis.Contract;
using Muninn.Analysis.Faces;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Quality;
using Muninn.Analysis.Runtime;

namespace Muninn.Analysis.Video;

/// <summary>Shot detection, per-shot scoring (sharpness, shake, faces, aesthetic, audio) and best-moment selection.</summary>
public sealed class VideoAnalyzer : IDisposable
{
    public const int MotionFps = 10;
    public const int MotionW = 96;
    public const int MotionH = 54;
    public const int SampleWidth = 640;

    private readonly PhotoAnalyzer _photos;
    private readonly SileroVad? _vad;
    private readonly TagClassifier? _tagger = ModelLocator.HasModel("clip_tags.json") ? new TagClassifier() : null;

    public VideoAnalyzer(PhotoAnalyzer photos, OnnxRuntimeFactory factory)
    {
        _photos = photos;
        // The speech model is optional (the in-app downloader fetches it): without it no speech is marked.
        _vad = ModelLocator.HasModel("silero_vad.onnx") ? new SileroVad(factory) : null;
    }

    /// <summary>Where the per-pass timings of each video go (optional).</summary>
    public Action<string>? Log { get; set; }

    public double TargetSegmentSeconds { get; set; } = 5;

    public int MaxSamples { get; set; } = 600;

    private sealed record Sample(double T, double Sharp, double Exposure, double Aesthetic, int Faces, bool GoodFace, string TopTag);

    /// <param name="ct">Cancels all three passes: their ffmpeg processes are killed and the call ends with <see cref="OperationCanceledException"/>.</param>
    public VideoEntry Analyze(string path, string hash, CancellationToken ct = default)
    {
        var info = MediaMetadata.ReadVideo(path);
        var entry = new VideoEntry
        {
            Id = hash[..12],
            Path = path,
            Hash = hash,
            Width = info.Width,
            Height = info.Height,
            Duration = Math.Round(info.Duration, 3),
            Fps = Math.Round(info.Fps, 3),
            TakenAt = info.CreatedAt,
            TakenAtSource = info.CreatedAtSource,
            Gps = info.Gps,
        };

        var total = System.Diagnostics.Stopwatch.StartNew();
        string Seconds(System.Diagnostics.Stopwatch w) => w.Elapsed.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

        // The picture is decoded once for 1. motion: shots + shake, on its own thread, and 2. quality samples, on this one; 3. audio: energy + speech
        // reads the file on its own, side by side. One pass failing (or the caller cancelling) stops the others; none outlives this call, so the voice detector is never used after it
        // is disposed.
        using var passes = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = passes.Token;
        var motionReader = new MotionReader();
        var swAudio = System.Diagnostics.Stopwatch.StartNew();
        var audioTask = info.HasAudio
            ? Task.Run(() =>
            {
                var loudness = new HalfSecondLoudness(SileroVad.SampleRate);
                var listener = _vad?.Listen();
                Ffmpeg.ReadAudioBlocks(path, SileroVad.SampleRate, block =>
                {
                    loudness.Add(block);
                    listener?.Add(block);
                }, ct: token);
                var energy = loudness.Values.ToArray();
                var speech = listener?.Speech() ?? new List<TimeRange>();
                swAudio.Stop();
                return (energy, speech);
            }, token)
            : null;

        var swSamples = System.Diagnostics.Stopwatch.StartNew();
        var fps = Math.Min(2.0, MaxSamples / Math.Max(info.Duration, 1));
        List<Sample> samples;
        try
        {
            samples = SamplePass(path, fps, info.Duration, entry, motionReader, token);
        }
        catch
        {
            passes.Cancel();
            if (audioTask is not null)
            {
                WaitQuietly(audioTask);
            }

            throw;
        }

        swSamples.Stop();
        entry.MeanAesthetic = samples.Count > 0 ? Math.Round(samples.Average(s => s.Aesthetic), 2) : 0;
        entry.FacesSeen = samples.Sum(s => s.Faces);

        var motion = motionReader.Result();
        var shots = DetectShots(motion.histDiffs, MotionFps, info.Duration);
        entry.Shots = shots.Select(s => new ShotDto { Start = Math.Round(s.start, 2), End = Math.Round(s.end, 2) }).ToList();

        double[] rms = Array.Empty<double>();
        if (audioTask != null)
        {
            var (energy, speech) = audioTask.GetAwaiter().GetResult();
            rms = energy;
            entry.HasSpeech = speech;
        }

        entry.Segments = BuildSegments(shots, samples, motion.jerk, rms, entry.HasSpeech, info.Duration);
        Log?.Invoke($"  video {System.IO.Path.GetFileName(path)} ({info.Duration:0.#} s, {info.Width}x{info.Height}): {Seconds(total)} s in all (picture {Seconds(swSamples)} for {samples.Count}, audio {Seconds(swAudio)})");
        return entry;
    }

    private static void WaitQuietly(Task task)
    {
        try
        {
            task.Wait();
        }
        catch (Exception)
        {
            // the first failure is the one reported
        }
    }

    /// <summary>Compares each small frame with the one before: how much the picture changes and how the camera moves.</summary>
    private sealed class MotionReader
    {
        private readonly List<double> _diffs = new() { 0 };
        private readonly List<(int dx, int dy)> _translations = new() { (0, 0) };
        private byte[]? _prev;
        private float[]? _prevGray;

        public void OnFrame(int index, byte[] buf)
        {
            var gray = new float[MotionW * MotionH];
            for (int p = 0, q = 0; p < gray.Length; p++, q += 3)
            {
                gray[p] = 0.299f * buf[q] + 0.587f * buf[q + 1] + 0.114f * buf[q + 2];
            }

            if (_prev != null && _prevGray != null)
            {
                _diffs.Add(HistDiff(_prev, buf));
                _translations.Add(EstimateShift(_prevGray, gray));
            }

            _prev = buf;
            _prevGray = gray;
        }

        public (List<double> histDiffs, List<double> jerk) Result()
        {
            // jerk = magnitude of change of translation between consecutive frame pairs, as a fraction of frame width
            var jerk = new List<double> { 0 };
            for (var i = 1; i < _translations.Count; i++)
            {
                var dx = _translations[i].dx - _translations[i - 1].dx;
                var dy = _translations[i].dy - _translations[i - 1].dy;
                jerk.Add(Math.Sqrt(dx * dx + dy * dy) / MotionW);
            }

            return (_diffs, jerk);
        }
    }

    internal static double HistDiff(byte[] a, byte[] b)
    {
        const int bins = 16;
        var ha = new double[3 * bins];
        var hb = new double[3 * bins];
        var n = a.Length / 3;
        for (var i = 0; i < a.Length; i += 3)
        {
            for (var c = 0; c < 3; c++)
            {
                ha[c * bins + (a[i + c] >> 4)]++;
                hb[c * bins + (b[i + c] >> 4)]++;
            }
        }

        double d = 0;
        for (var i = 0; i < ha.Length; i++)
        {
            d += Math.Abs(ha[i] - hb[i]);
        }

        return d / (2.0 * n * 3);
    }

    /// <summary>Global translation by block matching on the central region (+/- 6 px).</summary>
    internal static (int dx, int dy) EstimateShift(float[] prev, float[] cur)
    {
        const int range = 6;
        const int margin = 8;
        var best = double.MaxValue;
        var bdx = 0;
        var bdy = 0;
        for (var dy = -range; dy <= range; dy++)
        {
            for (var dx = -range; dx <= range; dx++)
            {
                double sad = 0;
                var cnt = 0;
                for (var y = margin; y < MotionH - margin; y += 2)
                {
                    for (var x = margin; x < MotionW - margin; x += 2)
                    {
                        sad += Math.Abs(cur[y * MotionW + x] - prev[(y + dy) * MotionW + x + dx]);
                        cnt++;
                    }
                }

                sad /= cnt;
                // slight preference for zero motion to avoid noise-driven jitter on flat scenes
                sad += (Math.Abs(dx) + Math.Abs(dy)) * 0.05;
                if (sad < best)
                {
                    best = sad;
                    bdx = dx;
                    bdy = dy;
                }
            }
        }

        return (bdx, bdy);
    }

    public static List<(double start, double end)> DetectShots(IReadOnlyList<double> diffs, double fps, double duration, double minShot = 1.0)
    {
        var cuts = new List<double>();
        for (var i = 1; i < diffs.Count; i++)
        {
            var lo = Math.Max(1, i - 8);
            var window = diffs.Skip(lo).Take(i - lo).OrderBy(x => x).ToList();
            var median = window.Count > 0 ? window[window.Count / 2] : 0;
            if (diffs[i] > 0.30 && diffs[i] > 3.0 * median + 0.05)
            {
                var t = i / fps;
                if (cuts.Count == 0 || t - cuts[^1] >= minShot)
                {
                    cuts.Add(t);
                }
            }
        }

        var shots = new List<(double, double)>();
        var s = 0.0;
        foreach (var c in cuts)
        {
            shots.Add((s, c));
            s = c;
        }

        shots.Add((s, duration));
        // absorb a too-short last shot
        if (shots.Count > 1 && shots[^1].Item2 - shots[^1].Item1 < minShot)
        {
            var last = shots[^1];
            shots.RemoveAt(shots.Count - 1);
            shots[^1] = (shots[^1].Item1, last.Item2);
        }

        return shots;
    }

    private List<Sample> SamplePass(string path, double fps, double duration, VideoEntry entry, MotionReader motion, CancellationToken ct)
    {
        var width = SampleWidth;
        var height = entry.Height > 0 && entry.Width > 0 ? (int)Math.Round(width * (double)entry.Height / entry.Width / 2) * 2 : 360;
        var samples = new List<Sample>();
        var pending = new List<(int index, byte[] buf)>();
        const int chunk = 32;

        // Per-frame work (sharpness, faces, CLIP preprocessing) runs on all cores for a chunk of frames at a time; the GPU model then encodes
        // the chunk and the tensors are dropped, so memory stays at one chunk instead of every sampled frame of the video.
        void Process()
        {
            if (pending.Count == 0)
            {
                return;
            }

            var prepared = new (PhotoAnalyzer.Prepared prep, double t)[pending.Count];
            Parallel.For(0, pending.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, k =>
            {
                var (i, buf) = pending[k];
                var img = new RgbImage(width, height, buf);
                var q = QualityAnalyzer.Analyze(img);
                var faces = _photos.Faces.Detect(img);
                var clipInput = new float[3 * ClipService.Size * ClipService.Size];
                ClipService.Preprocess(img, clipInput);
                var raw = new PhotoRaw
                {
                    Sharpness = q.Sharpness,
                    ExposureScore = q.ExposureScore,
                    Faces = faces.Select(f => new RawFace { X = f.X, Y = f.Y, W = f.W, H = f.H, Score = f.Score, CutOff = FaceService.IsCutOff(f) }).ToList(),
                };
                prepared[k] = (new PhotoAnalyzer.Prepared { Path = path, Raw = raw, ClipInput = clipInput }, i / fps);
            });
            pending.Clear();

            const int batch = 16;
            for (var i = 0; i < prepared.Length; i += batch)
            {
                var part = prepared.Skip(i).Take(batch).ToList();
                _photos.Encode(part.Select(c => c.prep).ToList());
                foreach (var (prep, t) in part)
                {
                    var r = prep.Raw;
                    samples.Add(new Sample(t, r.Sharpness, r.ExposureScore, r.Aesthetic, r.Faces.Count,
                        r.Faces.Any(f => f.Score >= 0.8f && !f.CutOff), _tagger?.Classify(r.Embedding, 1, 0).FirstOrDefault()?.Label ?? string.Empty));
                }
            }
        }

        var small = new Ffmpeg.FrameSeries(MotionFps, MotionW, MotionH, motion.OnFrame);
        var stills = new Ffmpeg.FrameSeries(fps, width, height, (i, buf) =>
        {
            pending.Add((i, buf));
            if (pending.Count >= chunk)
            {
                ct.ThrowIfCancellationRequested();
                Process();
            }
        }, () =>
        {
            pending.Clear();
            samples.Clear();
        });
        Ffmpeg.ReadTwoSeries(path, small, stills, (double)entry.Width * entry.Height * duration, ct);
        ct.ThrowIfCancellationRequested();
        Process();

        var topTags = samples.Where(s => s.TopTag != string.Empty && !Selection.IsExcludeTag(s.TopTag))
            .GroupBy(s => s.TopTag).OrderByDescending(g => g.Count()).Take(3).Select(g => g.Key).ToList();
        entry.Tags = topTags;
        return samples;
    }

    public static double[] RmsPerHalfSecond(float[] audio, int sampleRate)
    {
        var loudness = new HalfSecondLoudness(sampleRate);
        loudness.Add(audio);
        return loudness.Values.ToArray();
    }

    /// <summary>RMS of every whole half second of a sound that arrives in blocks of any length.</summary>
    internal sealed class HalfSecondLoudness
    {
        private readonly int _step;
        private double _sum;
        private int _count;

        public HalfSecondLoudness(int sampleRate)
        {
            _step = sampleRate / 2;
        }

        public List<double> Values { get; } = new();

        public void Add(ReadOnlySpan<float> block)
        {
            foreach (var v in block)
            {
                _sum += v * v;
                if (++_count == _step)
                {
                    Values.Add(Math.Sqrt(_sum / _step));
                    _sum = 0;
                    _count = 0;
                }
            }
        }
    }

    private static List<VideoSegment> BuildSegments(
        List<(double start, double end)> shots, List<Sample> samples, List<double> jerk, double[] rms,
        List<TimeRange> speech, double duration)
    {
        if (samples.Count == 0)
        {
            return new List<VideoSegment>();
        }

        var rmsMax = rms.Length > 0 ? Math.Max(rms.Max(), 1e-6) : 1;
        double Shake(double t0, double t1)
        {
            var a = Math.Max(0, (int)(t0 * MotionFps));
            var b = Math.Min(jerk.Count - 1, (int)(t1 * MotionFps));
            if (b <= a)
            {
                return 0;
            }

            return jerk.Skip(a).Take(b - a + 1).Average();
        }

        double SampleScore(Sample s)
        {
            var aes = Math.Clamp((s.Aesthetic - 3.5) / 3.5, 0, 1);
            return 0.35 * aes + 0.25 * s.Sharp + 0.15 * s.Exposure + 0.15 * (s.GoodFace ? 1 : 0);
        }

        double SpeechOverlap(double a, double b)
        {
            double o = 0;
            foreach (var r in speech)
            {
                o += Math.Max(0, Math.Min(b, r.End) - Math.Max(a, r.Start));
            }

            return o / Math.Max(b - a, 1e-6);
        }

        double Energy(double a, double b)
        {
            if (rms.Length == 0)
            {
                return 0;
            }

            var i0 = Math.Clamp((int)(a * 2), 0, rms.Length - 1);
            var i1 = Math.Clamp((int)(b * 2), i0, rms.Length - 1);
            return rms.Skip(i0).Take(i1 - i0 + 1).Average() / rmsMax;
        }

        var segments = new List<VideoSegment>();
        foreach (var (start, end) in shots)
        {
            var len = end - start;
            if (len < 0.8)
            {
                continue;
            }

            var window = Math.Min(len, 5.0);
            VideoSegment? best = null;
            double bestScore = double.MinValue;
            Sample[] bestSamples = Array.Empty<Sample>();
            for (var t = start; t + window <= end + 1e-6; t += 0.5)
            {
                var inside = samples.Where(s => s.T >= t - 0.01 && s.T < t + window).ToArray();
                if (inside.Length == 0)
                {
                    continue;
                }

                var baseScore = inside.Average(SampleScore);
                var shake = Shake(t, t + window);
                var shakeNorm = Math.Clamp(shake / 0.03, 0, 1);
                var speechFrac = SpeechOverlap(t, t + window);
                var energy = Energy(t, t + window);
                var score = baseScore * (1 - 0.5 * shakeNorm) + 0.10 * Math.Min(1, energy * 2) + 0.10 * speechFrac;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestSamples = inside;
                    var reasons = new List<string>();
                    if (inside.Average(s => s.Sharp) >= 0.6)
                    {
                        reasons.Add("sharp");
                    }
                    else if (inside.Average(s => s.Sharp) < 0.35)
                    {
                        reasons.Add("soft focus");
                    }

                    if (inside.Any(s => s.GoodFace))
                    {
                        reasons.Add("faces visible");
                    }

                    reasons.Add(shakeNorm < 0.25 ? "stable" : shakeNorm > 0.6 ? "shaky" : "slight shake");
                    if (inside.Average(s => Math.Clamp((s.Aesthetic - 3.5) / 3.5, 0, 1)) >= 0.5)
                    {
                        reasons.Add("good aesthetic");
                    }

                    if (speechFrac > 0.3)
                    {
                        reasons.Add("speech");
                    }

                    if (energy > 0.6)
                    {
                        reasons.Add("lively audio");
                    }

                    best = new VideoSegment
                    {
                        Start = Math.Round(t, 2),
                        End = Math.Round(t + window, 2),
                        Score = Math.Round(Math.Clamp(score, 0, 1), 3),
                        Reasons = reasons,
                    };
                }
            }

            if (best != null)
            {
                segments.Add(best);
            }
        }

        return segments.OrderByDescending(s => s.Score).ToList();
    }

    public void Dispose() => _vad?.Dispose();
}
