using Muninn.Analysis.Faces;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Pipeline;
using Muninn.Analysis.Quality;
using Muninn.Analysis.Runtime;

namespace Muninn.Analysis.Video.Highlights;

/// <summary>
/// Reads a video once and measures what makes a moment worth keeping, a value per second (see <see cref="HighlightSignals"/>). As in <see cref="VideoAnalyzer"/>,
/// the picture is decoded once for the motion (10 fps at 96x54) and the still pictures (about one per second: sharpness, exposure, faces, aesthetic score),
/// and the sound (loudness bursts and the voice detector) is read at the same time. Every model is optional: a missing one drops its signal instead of failing.
/// </summary>
public sealed class HighlightAnalyzer
{
    public const int MotionFps = VideoAnalyzer.MotionFps;
    public const int SampleWidth = 480;

    /// <summary>Most still pictures taken from one video (long videos are sampled less often than once a second).</summary>
    public const int MaxSamples = 240;

    /// <summary>Residual motion (grey levels on the small copy) that counts as nothing / as a lot.</summary>
    internal const double ActivityFloor = 0.8;
    internal const double ActivityFull = 8.0;

    private readonly OnnxRuntimeFactory _factory;

    public HighlightAnalyzer(OnnxRuntimeFactory? factory = null)
    {
        _factory = factory ?? new OnnxRuntimeFactory(ComputeMode.Auto);
    }

    public Action<string>? Log { get; set; }

    public HighlightSignals Analyze(string path, CancellationToken ct = default)
    {
        var info = MediaMetadata.ReadVideo(path);
        var duration = Math.Max(0, info.Duration);
        var signals = new HighlightSignals { Duration = Math.Round(duration, 3) };
        var seconds = signals.Seconds;
        using var passes = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = passes.Token;

        var motionReader = new MotionReader();
        Task<AudioResult>? audioTask = info.HasAudio ? Task.Run(() => AudioPass(path, seconds, token), token) : null;

        try
        {
            signals.Samples = SamplePass(path, duration, info.Width, info.Height, signals, motionReader, token);
            var motion = motionReader.Result(seconds);
            signals.Activity = motion.Activity;
            signals.Shake = motion.Shake;
            signals.Cuts = motion.Cuts;
            signals.Calm = motion.Calm;
            // A file cut short (an interrupted copy) says it is longer than the picture it holds: only the part that decodes can be chosen from.
            var decoded = motion.Frames / (double)MotionFps;
            var readable = decoded + 0.2 < duration - 1 ? Math.Round(decoded, 3) : signals.Duration;
            AudioResult? audio = null;
            if (audioTask is not null)
            {
                try
                {
                    audio = audioTask.GetAwaiter().GetResult();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // a damaged sound track drops the sound signal, as a missing model does; the picture is still measured
                    Log?.Invoke($"highlights: sound of {Path.GetFileName(path)} not read: {ex.Message}");
                }
            }

            if (audio is not null)
            {
                signals.HasAudio = audio.Audible;
                signals.HasSpeech = audio.HasVad;
                signals.Audio = audio.Interest;
                signals.Speech = audio.Speech;
                signals.SpeechRanges = audio.Ranges;
            }
            else
            {
                signals.HasAudio = false;
                signals.HasSpeech = false;
                signals.Audio = new double[seconds];
                signals.Speech = new double[seconds];
            }

            if (readable < signals.Duration)
            {
                Truncate(signals, readable);
            }
        }
        catch
        {
            passes.Cancel();
            if (audioTask is not null)
            {
                Quiet(audioTask);
            }

            throw;
        }

        return signals;
    }

    /// <summary>Keeps only the first <paramref name="duration"/> seconds of the measures.</summary>
    internal static void Truncate(HighlightSignals s, double duration)
    {
        s.Duration = duration;
        var n = s.Seconds;
        double[] Cut(double[] a) => a.Length <= n ? a : a[..n];
        s.Activity = Cut(s.Activity);
        s.Shake = Cut(s.Shake);
        s.Audio = Cut(s.Audio);
        s.Speech = Cut(s.Speech);
        s.Cuts = s.Cuts.Where(c => c < duration).ToList();
        s.Calm = s.Calm.Where(c => c < duration).ToList();
        s.SpeechRanges = s.SpeechRanges.Where(r => r[0] < duration).Select(r => new[] { r[0], Math.Min(r[1], duration) }).ToList();
        s.Samples = s.Samples.Where(x => x.T < duration).ToList();
    }

    private static void Quiet(Task task)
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

    // ---- motion ----

    internal sealed record MotionResult(double[] Activity, double[] Shake, List<double> Cuts, List<double> Calm, int Frames);

    /// <summary>Compares each small frame with the one before.</summary>
    private sealed class MotionReader
    {
        private readonly List<double> _residual = new() { 0 };
        private readonly List<double> _jerk = new() { 0 };
        private readonly List<double> _hist = new() { 0 };
        private byte[]? _prev;
        private float[]? _prevGray;
        private (int dx, int dy) _lastShift;

        public void OnFrame(int index, byte[] buf)
        {
            var gray = new float[VideoAnalyzer.MotionW * VideoAnalyzer.MotionH];
            for (int p = 0, q = 0; p < gray.Length; p++, q += 3)
            {
                gray[p] = (0.299f * buf[q]) + (0.587f * buf[q + 1]) + (0.114f * buf[q + 2]);
            }

            if (_prev is not null && _prevGray is not null)
            {
                var shift = VideoAnalyzer.EstimateShift(_prevGray, gray);
                _residual.Add(Residual(_prevGray, gray, shift.dx, shift.dy));
                var ddx = shift.dx - _lastShift.dx;
                var ddy = shift.dy - _lastShift.dy;
                _jerk.Add(Math.Sqrt((ddx * ddx) + (ddy * ddy)) / VideoAnalyzer.MotionW);
                _hist.Add(VideoAnalyzer.HistDiff(_prev, buf));
                _lastShift = shift;
            }

            _prev = buf;
            _prevGray = gray;
        }

        public MotionResult Result(int seconds) => Summarise(_residual, _jerk, _hist, seconds);
    }

    /// <summary>Mean absolute difference of the central part of two frames after the camera movement (<paramref name="dx"/>, <paramref name="dy"/>) is taken out.</summary>
    internal static double Residual(float[] prev, float[] cur, int dx, int dy)
    {
        const int margin = 8;
        const int w = VideoAnalyzer.MotionW;
        const int h = VideoAnalyzer.MotionH;
        double sad = 0;
        var count = 0;
        for (var y = margin; y < h - margin; y++)
        {
            for (var x = margin; x < w - margin; x++)
            {
                sad += Math.Abs(cur[(y * w) + x] - prev[((y + dy) * w) + x + dx]);
                count++;
            }
        }

        return count == 0 ? 0 : sad / count;
    }

    /// <summary>From the per-frame series (10 per second) to the per-second signals. Public so the tests can feed synthetic series.</summary>
    internal static MotionResult Summarise(IReadOnlyList<double> residual, IReadOnlyList<double> jerk, IReadOnlyList<double> hist, int seconds)
    {
        var activity = new double[seconds];
        var shake = new double[seconds];
        for (var s = 0; s < seconds; s++)
        {
            double r = 0;
            double j = 0;
            var n = 0;
            for (var f = s * MotionFps; f < (s + 1) * MotionFps && f < residual.Count; f++)
            {
                // the frame after a cut differs completely: it says nothing about how much happens in the shot
                if (hist[f] > 0.30)
                {
                    continue;
                }

                r += residual[f];
                j += jerk[f];
                n++;
            }

            if (n > 0)
            {
                activity[s] = Math.Round(Math.Clamp(((r / n) - ActivityFloor) / (ActivityFull - ActivityFloor), 0, 1), 3);
                shake[s] = Math.Round(Math.Clamp(j / n / ShakeMeter.FullShake, 0, 1), 3);
            }
        }

        var cuts = VideoAnalyzer.DetectShots(hist, MotionFps, seconds).Skip(1).Select(s => Math.Round(s.start, 2)).ToList();

        // Calm moments: local minima of the smoothed motion energy (picture change plus shake) that are also in the calmer part of the video.
        var count = residual.Count;
        var energy = new double[count];
        for (var i = 0; i < count; i++)
        {
            energy[i] = residual[i] + (40 * jerk[i]);
        }

        var smooth = new double[count];
        for (var i = 0; i < count; i++)
        {
            double sum = 0;
            var n = 0;
            for (var k = Math.Max(0, i - 2); k <= Math.Min(count - 1, i + 2); k++)
            {
                sum += energy[k];
                n++;
            }

            smooth[i] = sum / n;
        }

        var calm = new List<double>();
        if (count > 0)
        {
            var sorted = smooth.OrderBy(x => x).ToArray();
            var limit = sorted[(int)(sorted.Length * 0.35)];
            var last = double.MinValue;
            for (var i = 1; i < count - 1; i++)
            {
                var low = true;
                for (var k = Math.Max(0, i - 5); k <= Math.Min(count - 1, i + 5) && low; k++)
                {
                    low = smooth[i] <= smooth[k];
                }

                var t = i / (double)MotionFps;
                if (low && smooth[i] <= limit && t - last >= 0.5)
                {
                    calm.Add(Math.Round(t, 2));
                    last = t;
                }
            }
        }

        return new MotionResult(activity, shake, cuts, calm, count);
    }

    // ---- sound ----

    private sealed record AudioResult(bool Audible, bool HasVad, double[] Interest, double[] Speech, List<double[]> Ranges);

    private AudioResult AudioPass(string path, int seconds, CancellationToken ct)
    {
        var rate = SileroVad.SampleRate;
        using var detector = ModelLocator.HasModel("silero_vad.onnx") ? new SileroVad(_factory) : null;
        var listener = detector?.Listen();
        var meter = new SoundMeter(rate, seconds);
        Ffmpeg.ReadAudioBlocks(path, rate, block =>
        {
            meter.Add(block);
            listener?.Add(block);
        }, ct: ct);
        var (interest, audible) = meter.Interest();
        var speech = new double[seconds];
        var ranges = new List<double[]>();
        var vad = false;
        if (audible && listener is not null)
        {
            foreach (var r in listener.Speech())
            {
                ranges.Add(new[] { r.Start, r.End });
            }

            vad = true;
            for (var s = 0; s < seconds; s++)
            {
                double o = 0;
                foreach (var r in ranges)
                {
                    o += Math.Max(0, Math.Min(s + 1, r[1]) - Math.Max(s, r[0]));
                }

                speech[s] = Math.Round(Math.Clamp(o, 0, 1), 3);
            }
        }

        return new AudioResult(audible, vad, interest, speech, ranges);
    }

    /// <summary>
    /// Audio interest per second, 0..1: half is the burst over the surrounding level (a shout, a laugh, a clap, the moment a song kicks in), 0.3 how loud the
    /// second is compared with the loudest of the clip and 0.2 loud, noise-like sound (high zero-crossing rate: applause, cheering, wind and crowds).
    /// Also says whether there is any audible sound at all.
    /// </summary>
    internal static (double[] Interest, bool Audible) Interest(float[] audio, int rate, int seconds)
    {
        var meter = new SoundMeter(rate, seconds);
        meter.Add(audio);
        return meter.Interest();
    }

    /// <summary>Loudness and zero crossings of every second of a sound that arrives in blocks of any length.</summary>
    private sealed class SoundMeter
    {
        private readonly int _rate;
        private readonly double[] _db;
        private readonly double[] _zcr;
        private int _second;
        private int _count;
        private int _crossings;
        private double _sum;
        private float _last;

        public SoundMeter(int rate, int seconds)
        {
            _rate = rate;
            _db = new double[seconds];
            _zcr = new double[seconds];
            Array.Fill(_db, -90);
        }

        public void Add(ReadOnlySpan<float> block)
        {
            foreach (var v in block)
            {
                if (_second >= _db.Length)
                {
                    return;
                }

                _sum += v * v;
                if (_count > 0 && (v >= 0) != (_last >= 0))
                {
                    _crossings++;
                }

                _last = v;
                if (++_count == _rate)
                {
                    Close();
                }
            }
        }

        public (double[] Interest, bool Audible) Interest()
        {
            // the last second counts when a quarter of it is there
            if (_second < _db.Length && _count >= _rate / 4 && _count > 0)
            {
                Close();
            }

            return Score(_db, _zcr);
        }

        private void Close()
        {
            _db[_second] = 20 * Math.Log10(Math.Sqrt(_sum / _count) + 1e-6);
            _zcr[_second] = _crossings / (double)_count;
            _second++;
            _count = 0;
            _crossings = 0;
            _sum = 0;
        }
    }

    private static (double[] Interest, bool Audible) Score(double[] db, double[] zcr)
    {
        var seconds = db.Length;
        var sorted = db.OrderBy(x => x).ToArray();
        if (sorted.Length == 0 || sorted[(int)(sorted.Length * 0.95)] < -55)
        {
            return (new double[seconds], false);
        }

        var low = sorted[(int)(sorted.Length * 0.10)];
        var high = sorted[(int)(sorted.Length * 0.95)];
        var interest = new double[seconds];
        for (var s = 0; s < seconds; s++)
        {
            var window = new List<double>();
            for (var k = Math.Max(0, s - 8); k <= Math.Min(seconds - 1, s + 8); k++)
            {
                window.Add(db[k]);
            }

            window.Sort();
            var median = window[window.Count / 2];
            var burst = Math.Clamp((db[s] - median) / 10, 0, 1);
            var level = Math.Clamp((db[s] - low) / Math.Max(6, high - low), 0, 1);
            var noisy = Math.Clamp((zcr[s] - 0.10) / 0.15, 0, 1) * level;
            interest[s] = Math.Round((0.5 * burst) + (0.3 * level) + (0.2 * noisy), 3);
        }

        return (interest, true);
    }

    // ---- still pictures ----

    private List<FrameSample> SamplePass(string path, double duration, int width, int height, HighlightSignals signals, MotionReader motion, CancellationToken ct)
    {
        var stride = duration < 30 ? 0.5 : Math.Max(1.0, duration / MaxSamples);
        var fps = 1 / stride;
        var w = SampleWidth;
        var h = width > 0 && height > 0 ? Math.Max(2, (int)Math.Round(w * (double)height / width / 2) * 2) : 270;
        PhotoAnalyzer? photos = null;
        FaceService? faceOnly = null;
        try
        {
            if (ModelFeatures.Get(ModelFeatures.Photos).Available)
            {
                photos = new PhotoAnalyzer(_factory);
            }
            else if (FaceService.ModelsInstalled)
            {
                faceOnly = new FaceService(_factory);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log?.Invoke($"highlights: models not loaded ({ex.Message}); the video is scored without them");
            photos?.Dispose();
            photos = null;
        }

        var faces = photos?.Faces ?? faceOnly;
        signals.HasAesthetic = photos is not null;
        signals.HasFaces = faces is not null;
        var samples = new List<FrameSample>();
        var pending = new List<(int Index, byte[] Buffer)>();

        void Process()
        {
            if (pending.Count == 0)
            {
                return;
            }

            var prepared = new (PhotoAnalyzer.Prepared? Prep, FrameSample Sample)[pending.Count];
            Parallel.For(0, pending.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, k =>
            {
                var (i, buf) = pending[k];
                var img = new RgbImage(w, h, buf);
                var q = QualityAnalyzer.Analyze(img);
                var sample = new FrameSample { T = Math.Round(i * stride, 3), Sharp = q.Sharpness, Exposure = q.ExposureScore };
                var found = faces?.Detect(img) ?? new List<DetectedFace>();
                sample.Face = FaceValue(found);
                PhotoAnalyzer.Prepared? prep = null;
                if (photos is not null)
                {
                    var input = new float[3 * ClipService.Size * ClipService.Size];
                    ClipService.Preprocess(img, input);
                    prep = new PhotoAnalyzer.Prepared { Path = path, Raw = new PhotoRaw(), ClipInput = input };
                }

                prepared[k] = (prep, sample);
            });
            pending.Clear();

            const int batch = 16;
            for (var i = 0; i < prepared.Length; i += batch)
            {
                var part = prepared.Skip(i).Take(batch).ToList();
                if (photos is not null)
                {
                    photos.Encode(part.Select(p => p.Prep!).ToList());
                }

                foreach (var (prep, sample) in part)
                {
                    sample.Aesthetic = prep is null ? 0.5 : Math.Round(Math.Clamp((prep.Raw.Aesthetic - 3.5) / 3.5, 0, 1), 3);
                    samples.Add(sample);
                }
            }
        }

        try
        {
            var small = new Ffmpeg.FrameSeries(MotionFps, VideoAnalyzer.MotionW, VideoAnalyzer.MotionH, motion.OnFrame);
            var stills = new Ffmpeg.FrameSeries(fps, w, h, (i, buf) =>
            {
                pending.Add((i, buf));
                if (pending.Count >= 32)
                {
                    ct.ThrowIfCancellationRequested();
                    Process();
                }
            }, () =>
            {
                pending.Clear();
                samples.Clear();
            });
            Ffmpeg.ReadTwoSeries(path, small, stills, (double)width * height * duration, ct);
            ct.ThrowIfCancellationRequested();
            Process();
        }
        finally
        {
            photos?.Dispose();
            faceOnly?.Dispose();
        }

        return samples.OrderBy(s => s.T).ToList();
    }

    /// <summary>0 without a clear face; the bigger the biggest face, the nearer to 1 (a face a fifth of the frame wide is already a portrait).</summary>
    internal static double FaceValue(IReadOnlyList<DetectedFace> found)
    {
        var best = 0.0;
        foreach (var f in found)
        {
            if (f.Score < 0.8f || FaceService.IsCutOff(f))
            {
                continue;
            }

            var size = Math.Sqrt(Math.Max(0, f.W * f.H));
            best = Math.Max(best, 0.45 + (0.55 * Math.Clamp(size / 0.2, 0, 1)));
        }

        return Math.Round(best, 3);
    }
}
