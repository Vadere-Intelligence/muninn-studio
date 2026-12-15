using System.CommandLine;
using System.Globalization;
using Muninn.Analysis.Audio;
using Muninn.Core.Media;

namespace Muninn.Cli;

/// <summary><c>muninn separate &lt;file&gt; --out &lt;dir&gt;</c>: splits the sound of a video or audio file into voices, music and noise (for testing «Separar sonido»).</summary>
public static class SeparateCommand
{
    public static Command Build()
    {
        var file = new Argument<string>("file") { Description = "Video or audio file." };
        var output = new Option<string>("--out") { Description = "Folder to write voices.wav, music.wav and noise.wav into.", Required = true };
        var start = new Option<double>("--start") { Description = "First second to separate.", DefaultValueFactory = _ => 0.0 };
        var seconds = new Option<double>("--seconds") { Description = "How many seconds (0 = to the end of the file).", DefaultValueFactory = _ => 0.0 };
        var reference = new Option<string?>("--reference") { Description = "Clean voice WAV of the same length: prints the SDR and SI-SDR of the voices against it, and of the untouched mix." };
        var cpu = new Option<bool>("--cpu") { Description = "Run the model on the processor even when a graphics card is available." };
        var cmd = new Command("separate", "Split the sound of a file into voices, music and noise (HTDemucs, local) and write three WAV files.");
        cmd.Arguments.Add(file);
        foreach (Option o in new Option[] { output, start, seconds, reference, cpu })
        {
            cmd.Options.Add(o);
        }

        cmd.SetAction(async (parse, ct) =>
        {
            var path = Path.GetFullPath(parse.GetValue(file)!);
            if (!File.Exists(path))
            {
                Console.Error.WriteLine($"The file does not exist: {path}");
                return 2;
            }

            using var separator = new DemucsSeparator(parse.GetValue(cpu) ? new Muninn.Analysis.Runtime.OnnxRuntimeFactory(Muninn.Analysis.Runtime.ComputeMode.Cpu) : null);
            if (!separator.Available)
            {
                Console.Error.WriteLine($"The model {DemucsSeparator.ModelFile} is not installed: download it in Muninn preferences, under Extras (or see tools/export-models/MODELS.md).");
                return 3;
            }

            var from = parse.GetValue(start);
            var length = parse.GetValue(seconds);
            if (length <= 0)
            {
                length = Math.Max(0.1, await ProbeDurationAsync(path, ct).ConfigureAwait(false) - from);
            }

            var target = Path.GetFullPath(parse.GetValue(output)!);
            var lastReport = -1;
            var outcome = await separator.SeparateAsync(path, from, from + length, target, f =>
            {
                var percent = (int)(f * 100);
                if (percent / 10 != lastReport / 10)
                {
                    lastReport = percent;
                    Console.Error.WriteLine($"  {percent} %");
                }
            }, ct).ConfigureAwait(false);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{outcome.AudioSeconds:0.0} s of sound separated in {outcome.Seconds:0.0} s on {outcome.Device} ({outcome.Seconds / outcome.AudioSeconds:0.00} s per second of sound)"));
            foreach (var name in new[] { SoundStems.VoicesFile, SoundStems.MusicFile, SoundStems.NoiseFile })
            {
                Console.WriteLine(Path.Combine(target, name));
            }

            if (parse.GetValue(reference) is { } referencePath)
            {
                var clean = WavFile.Read(Path.GetFullPath(referencePath)).Channels;
                var voices = WavFile.Read(Path.Combine(target, SoundStems.VoicesFile)).Channels;
                var mix = (await DecodeAsync(path, from, length, ct).ConfigureAwait(false));
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"voices vs clean voice: SDR {SeparationMetrics.Sdr(voices, clean):0.0} dB, SI-SDR {SeparationMetrics.SiSdr(voices, clean):0.0} dB"));
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"untouched mix vs clean voice: SDR {SeparationMetrics.Sdr(mix, clean):0.0} dB, SI-SDR {SeparationMetrics.SiSdr(mix, clean):0.0} dB"));
            }

            return 0;
        });
        return cmd;
    }

    private static async Task<double> ProbeDurationAsync(string path, CancellationToken ct)
    {
        var probe = await Muninn.Core.Processing.ProcessRunner.RunCheckedAsync("ffprobe", new[] { "-v", "error", "-show_entries", "format=duration", "-of", "default=nw=1:nk=1", path }, cancellationToken: ct).ConfigureAwait(false);
        return double.Parse(probe.StdOut.Trim(), CultureInfo.InvariantCulture);
    }

    private static async Task<float[][]> DecodeAsync(string path, double start, double seconds, CancellationToken ct)
    {
        var raw = Path.Combine(Path.GetTempPath(), $"muninn-sep-{Guid.NewGuid():N}.f32");
        try
        {
            await Muninn.Core.Processing.ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-ss", start.ToString("0.###", CultureInfo.InvariantCulture), "-t", seconds.ToString("0.###", CultureInfo.InvariantCulture), "-i", path, "-vn", "-ac", "2", "-ar", "44100", "-f", "f32le", raw }, cancellationToken: ct).ConfigureAwait(false);
            return WavFile.ReadRawFloat(raw, 2);
        }
        finally
        {
            File.Delete(raw);
        }
    }
}
