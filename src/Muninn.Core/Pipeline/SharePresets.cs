using System.Globalization;
using System.Text;

namespace Muninn.Core.Pipeline;

/// <summary>One warning of a share plan: a stable <see cref="Code"/> the app turns into a sentence, plus the numbers it needs.</summary>
public sealed record ShareWarning(string Code, IReadOnlyDictionary<string, string> Values);

/// <summary>
/// What a one-click export (WhatsApp, Telegram, a TV's USB stick) will do for one film: size, frame rate and the exact last-step encode.
/// The renderer still draws the film as it always does (at a high quality, in the work folder); the final ffmpeg step then encodes that picture to these limits,
/// so the size ceiling is a promise of the rate control (two-pass ABR or capped VBR), not a guess.
/// </summary>
public sealed record SharePlan(
    string Preset,
    int Width,
    int Height,
    double Fps,
    int VideoKbps,
    int MaxrateKbps,
    int Crf,
    bool TwoPass,
    int AudioKbps,
    int AudioRate,
    string? Level,
    bool ForbidPyramid,
    long LimitBytes,
    long TargetBytes,
    double Seconds,
    bool Blocked,
    IReadOnlyList<ShareWarning> Warnings)
{
    /// <summary>Quality of the picture the renderer hands over to the last step (high: it is only an intermediate).</summary>
    public const int RendererCrf = 15;

    /// <summary>The picture size as the renderer takes it (<c>WIDTHxHEIGHT</c>).</summary>
    public string Resolution => $"{Width.ToString(CultureInfo.InvariantCulture)}x{Height.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>Upper bound of the finished file, from the rates (sound and a little container overhead included).</summary>
    public long EstimatedBytes => (long)Math.Ceiling(Seconds * ((TwoPass ? VideoKbps : MaxrateKbps) + AudioKbps) * 1000 / 8 * 1.02);

    /// <summary>The video encoding arguments: <paramref name="pass"/> 0 = single pass, 1 or 2 = the pass of a two-pass encode (needs <paramref name="passLog"/>).</summary>
    public List<string> VideoArgs(int pass = 0, string? passLog = null)
    {
        var args = new List<string> { "-c:v", "libx264", "-preset", "medium", "-profile:v", "high", "-pix_fmt", "yuv420p" };
        if (TwoPass)
        {
            args.AddRange(new[] { "-b:v", Kbps(VideoKbps), "-maxrate", Kbps(MaxrateKbps), "-bufsize", Kbps(MaxrateKbps * 2) });
        }
        else
        {
            args.AddRange(new[] { "-crf", Crf.ToString(CultureInfo.InvariantCulture), "-maxrate", Kbps(MaxrateKbps), "-bufsize", Kbps(MaxrateKbps * 2) });
        }

        if (Level is not null)
        {
            args.AddRange(new[] { "-level:v", Level });
        }

        if (ForbidPyramid)
        {
            // Plain B-frames only (no pyramid), four references and a key frame every two seconds: what the weakest decoders accept.
            var keyint = Math.Max(1, (int)Math.Round(Fps * 2)).ToString(CultureInfo.InvariantCulture);
            args.AddRange(new[] { "-x264-params", $"bframes=2:b-pyramid=none:ref=4:keyint={keyint}:min-keyint=1", "-tag:v", "avc1" });
        }

        args.AddRange(new[] { "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-color_range", "tv" });
        if (pass > 0)
        {
            args.AddRange(new[] { "-pass", pass.ToString(CultureInfo.InvariantCulture), "-passlogfile", passLog ?? throw new ArgumentException("A two-pass encode needs a pass log.", nameof(passLog)) });
        }

        return args;
    }

    /// <summary>The sound arguments: AAC stereo.</summary>
    public List<string> AudioArgs()
    {
        return new List<string> { "-c:a", "aac", "-b:a", Kbps(AudioKbps), "-ac", "2", "-ar", AudioRate.ToString(CultureInfo.InvariantCulture) };
    }

    private static string Kbps(int value)
    {
        return value.ToString(CultureInfo.InvariantCulture) + "k";
    }
}

/// <summary>The maths of the one-click exports. Pure: no ffmpeg, no files.</summary>
public static class SharePresets
{
    public const string WhatsApp = "whatsapp";
    public const string Telegram = "telegram";
    public const string Tv = "tv";

    public static readonly IReadOnlyList<string> All = new[] { WhatsApp, Telegram, Tv };

    /// <summary>WhatsApp: what the plan aims for. A little under 64 MB (decimal) so that neither way of counting reaches it.</summary>
    public const long WhatsAppTargetBytes = 60L * 1024 * 1024;
    public const long WhatsAppLimitBytes = 64_000_000;

    /// <summary>Telegram: the limit of a file is 2 GB (2 GiB); the plan stays 5 % under it.</summary>
    public const long TelegramLimitBytes = 2L * 1024 * 1024 * 1024;

    /// <summary>FAT32 holds files up to 4 GiB minus one byte; the plan stays about 9 % under it.</summary>
    public const long TvLimitBytes = 4L * 1024 * 1024 * 1024 - 1;

    /// <summary>The share of the byte budget the rates may use: the container (index, headers) and the rate control's own error take the rest.</summary>
    private const double Usable = 0.97;

    private sealed record Rung(int ShortSide, int FloorKbps, int CapKbps);

    // Short side, the lowest video rate that still looks acceptable at that size, and the rate beyond which more bits are wasted.
    private static readonly Rung[] WhatsAppLadder = { new(720, 900, 3500), new(480, 450, 1800) };
    private static readonly Rung[] TelegramLadder = { new(1080, 3000, 40000), new(720, 1500, 20000) };
    private static readonly Rung[] TvLadder = { new(1080, 4000, 15000), new(720, 2000, 10000), new(480, 900, 5000) };

    public static bool IsPreset(string? id)
    {
        return id is WhatsApp or Telegram or Tv;
    }

    /// <summary>The frame rate a destination takes: the film's own up to <paramref name="max"/>; a faster film is halved (60 to 30, 50 to 25) when that lands under the cap.</summary>
    public static double CapFps(double fps, double max)
    {
        if (fps <= max + 0.01)
        {
            return fps;
        }

        return fps / 2 <= max + 0.01 && fps >= 47.9 ? fps / 2 : max;
    }

    /// <summary>
    /// The canvas scaled to fit a 16:9 box whose short side is <paramref name="shortSide"/> (never enlarged), same shape, even numbers. The long side is
    /// bounded too: a 21:9 film at "720" is 1280x548, not 1680x720, which is past the H.264 level the preset writes into the file.
    /// </summary>
    public static (int Width, int Height) Fit(int width, int height, int shortSide)
    {
        var byShort = (double)shortSide / Math.Min(width, height);
        var byLong = shortSide * 16 / 9.0 / Math.Max(width, height);
        // 16:9 and narrower pictures are governed by the short side (no rounding of 16/9 may nibble a pixel off 854x480).
        var factor = Math.Min(1.0, byLong < byShort * 0.995 ? byLong : byShort);
        if (factor >= 1.0)
        {
            return (width - (width % 2), height - (height % 2));
        }

        return (Even(width * factor), Even(height * factor));
    }

    private static int Even(double value)
    {
        return Math.Max(2, (int)Math.Round(value / 2) * 2);
    }

    /// <summary>The video rate (kbit/s) a byte budget leaves for the picture after the sound. 0 when nothing is left.</summary>
    public static int VideoKbpsFor(long budgetBytes, double seconds, int audioKbps)
    {
        if (seconds <= 0)
        {
            return int.MaxValue;
        }

        var total = budgetBytes * 8.0 * Usable / seconds / 1000;
        return (int)Math.Max(0, Math.Floor(total - audioKbps));
    }

    /// <summary>The longest film (seconds) a byte budget carries at a given video rate.</summary>
    public static double MaxSecondsFor(long budgetBytes, int videoKbps, int audioKbps)
    {
        return budgetBytes * 8.0 * Usable / ((videoKbps + audioKbps) * 1000.0);
    }

    public static SharePlan Plan(string preset, int canvasWidth, int canvasHeight, double filmFps, double seconds)
    {
        return preset switch
        {
            WhatsApp => PlanWhatsApp(canvasWidth, canvasHeight, filmFps, seconds),
            Telegram => PlanTelegram(canvasWidth, canvasHeight, filmFps, seconds),
            Tv => PlanTv(canvasWidth, canvasHeight, filmFps, seconds),
            _ => throw new ArgumentException($"Unknown preset '{preset}': use {string.Join(", ", All)}."),
        };
    }

    private static ShareWarning Warn(string code, params (string Key, string Value)[] values)
    {
        return new ShareWarning(code, values.ToDictionary(v => v.Key, v => v.Value));
    }

    private static string Minutes(double seconds)
    {
        return Math.Max(1, (int)Math.Floor(seconds / 60)).ToString(CultureInfo.InvariantCulture);
    }

    private static string Number(int value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }

    private static SharePlan PlanWhatsApp(int cw, int ch, double filmFps, double seconds)
    {
        const int audio = 96;
        var fps = CapFps(filmFps, 30);
        var available = VideoKbpsFor(WhatsAppTargetBytes, seconds, audio);
        var warnings = new List<ShareWarning>();
        foreach (var rung in WhatsAppLadder)
        {
            if (available < rung.FloorKbps)
            {
                continue;
            }

            var (w, h) = Fit(cw, ch, rung.ShortSide);
            var kbps = Math.Min(available, rung.CapKbps);
            if (rung != WhatsAppLadder[0])
            {
                warnings.Add(Warn("whatsapp.steppedDown", ("size", Number(rung.ShortSide))));
            }

            return new SharePlan(WhatsApp, w, h, fps, kbps, kbps * 3 / 2, 0, true, audio, 44100, "3.1", false, WhatsAppLimitBytes, WhatsAppTargetBytes, seconds, false, warnings);
        }

        var last = WhatsAppLadder[^1];
        var (lw, lh) = Fit(cw, ch, last.ShortSide);
        warnings.Add(Warn("whatsapp.tooLong", ("minutes", Minutes(seconds)), ("maxMinutes", Minutes(MaxSecondsFor(WhatsAppTargetBytes, last.FloorKbps, audio)))));
        return new SharePlan(WhatsApp, lw, lh, fps, available, available * 3 / 2, 0, true, audio, 44100, "3.1", false, WhatsAppLimitBytes, WhatsAppTargetBytes, seconds, true, warnings);
    }

    private static SharePlan PlanTelegram(int cw, int ch, double filmFps, double seconds)
    {
        const int audio = 192;
        var target = TelegramLimitBytes * 95 / 100;
        var available = VideoKbpsFor(target, seconds, audio);
        var warnings = new List<ShareWarning>();
        foreach (var rung in TelegramLadder)
        {
            if (available < rung.FloorKbps)
            {
                continue;
            }

            var (w, h) = Fit(cw, ch, rung.ShortSide);
            if (rung != TelegramLadder[0])
            {
                warnings.Add(Warn("telegram.steppedDown", ("size", Number(rung.ShortSide))));
            }

            // Quality-driven (CRF); the rate cap is only the ceiling that keeps the file under 2 GB however busy the film is.
            return new SharePlan(Telegram, w, h, filmFps, 0, Math.Min(available, rung.CapKbps), 20, false, audio, 48000, null, false, TelegramLimitBytes, target, seconds, false, warnings);
        }

        var last = TelegramLadder[^1];
        var (lw, lh) = Fit(cw, ch, last.ShortSide);
        warnings.Add(Warn("telegram.tooLong", ("minutes", Minutes(seconds)), ("maxMinutes", Minutes(MaxSecondsFor(target, last.FloorKbps, audio)))));
        return new SharePlan(Telegram, lw, lh, filmFps, 0, available, 20, false, audio, 48000, null, false, TelegramLimitBytes, target, seconds, true, warnings);
    }

    private static SharePlan PlanTv(int cw, int ch, double filmFps, double seconds)
    {
        const int audio = 192;
        var target = TvLimitBytes * 91 / 100;
        var fps = CapFps(filmFps, 30);
        var available = VideoKbpsFor(target, seconds, audio);
        var warnings = new List<ShareWarning>();
        foreach (var rung in TvLadder)
        {
            var isLast = rung == TvLadder[^1];
            if (available < rung.FloorKbps && !isLast)
            {
                continue;
            }

            var (w, h) = Fit(cw, ch, rung.ShortSide);
            if (rung != TvLadder[0])
            {
                warnings.Add(Warn("tv.steppedDown", ("size", Number(rung.ShortSide))));
            }

            if (available < rung.FloorKbps)
            {
                // Nothing keeps the quality: the file still fits (the cap guarantees it) but the picture will be soft. The person is told.
                warnings.Add(Warn("tv.tooLong", ("minutes", Minutes(seconds)), ("maxMinutes", Minutes(MaxSecondsFor(target, rung.FloorKbps, audio)))));
            }

            var cap = Math.Min(available, rung.CapKbps);
            return new SharePlan(Tv, w, h, fps, 0, cap, 18, false, audio, 48000, "4.1", true, TvLimitBytes, target, seconds, cap < 300, warnings);
        }

        throw new InvalidOperationException("unreachable");
    }

    private static readonly HashSet<string> ReservedNames = new(StringComparer.Ordinal)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>
    /// A name for the file that FAT32 (a USB stick) takes: no <c>\ / : * ? " &lt; &gt; |</c>, no control characters, no trailing dots or spaces,
    /// not a reserved device name, at most 100 characters. Accents stay (long file names are Unicode); an empty name becomes <paramref name="fallback"/>.
    /// </summary>
    public static string SafeFileName(string? name, string fallback = "Film")
    {
        var sb = new StringBuilder();
        foreach (var c in (name ?? string.Empty).Trim())
        {
            if (c is '\\' or '/' or ':' or '*' or '?' or '"' or '<' or '>' or '|' || char.IsControl(c))
            {
                sb.Append(' ');
            }
            else
            {
                sb.Append(c);
            }
        }

        var text = string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.', ' ');
        if (text.Length > 100)
        {
            text = text[..100].TrimEnd('.', ' ');
        }

        if (text.Length == 0)
        {
            return fallback;
        }

        return ReservedNames.Contains(text.Split('.')[0].ToUpperInvariant()) ? "_" + text : text;
    }
}
