using Muninn.Analysis.Audio;
using Muninn.Analysis.Runtime;
using Muninn.Core.Localization;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Server;

/// <param name="Clip">The video scene: its source, in point, duration and speed say which stretch of the sound is separated.</param>
public sealed record SoundSeparateParams(Clip Clip);

/// <summary>Methods of «Separar sonido»: splitting the sound of a video scene into voices, music and noise (docs/APP_API.md).</summary>
public sealed partial class AppMethods
{
    private void RegisterSoundSeparation(RpcDispatcher rpc)
    {
        rpc.Register("sound.separateInfo", SoundSeparateInfo);
        rpc.Register("sound.separate", SoundSeparate);
    }

    /// <summary><c>{ available, model, licence, version, device, gpu, presets[] }</c>: whether the model is installed and where the work would run (the app warns when it is the processor).</summary>
    private static Task<object?> SoundSeparateInfo(RpcContext ctx)
    {
        var separator = SoundSeparators.Default;
        var available = separator?.Available ?? false;
        return Task.FromResult<object?>(new
        {
            available,
            model = DemucsSeparator.ModelFile,
            licence = "MIT (Meta HTDemucs)",
            version = SoundSeparationSettings.Version,
            device = available ? separator!.DeviceDescription : null,
            gpu = available && separator!.DeviceDescription.StartsWith("CUDA", StringComparison.Ordinal),
            maxGain = SoundSeparationSettings.MaxGain,
            presets = SoundSeparationSettings.Presets,
            missing = ModelFeatures.Get(ModelFeatures.SoundSeparation).Missing,
        });
    }

    /// <summary>
    /// Separates the sound a scene plays (cached by the file's content and the model version): <c>{ cached, seconds, audioSeconds, device }</c>. Slow on the processor (progress goes out as
    /// <c>progress</c> notifications <c>{ task: "separate", done, total: 1000 }</c>); cancelling the call stops it. The preview, the export and the disc read the same cached stems.
    /// -32000 without the model, -32602 for a scene with no sound to separate.
    /// </summary>
    private async Task<object?> SoundSeparate(RpcContext ctx)
    {
        var p = ctx.Get<SoundSeparateParams>();
        var clip = p.Clip;
        if (clip.Kind != ClipKind.Video || !clip.HasAudio || !File.Exists(clip.Source) || VideoFx.AudioFilter(clip) is null)
        {
            throw RpcException.Say(-32602, "server.sound.noSound");
        }

        if (SoundSeparators.Default is not { Available: true } separator)
        {
            throw RpcException.Say(-32000, "server.sound.modelMissing");
        }

        var (start, end) = SoundStems.RequiredRange(clip);
        var outcome = await SoundStems.SeparateRangeAsync(
            clip.Source,
            start,
            end,
            _cacheDir,
            separator,
            fraction => ctx.Notify("progress", new { requestId = ctx.Id, task = "separate", stage = "separating", done = (int)Math.Round(fraction * 1000), total = 1000 }),
            null,
            ctx.Cancellation).ConfigureAwait(false);
        return new
        {
            cached = outcome is null,
            seconds = outcome is null ? 0 : Math.Round(outcome.Seconds, 1),
            audioSeconds = outcome is null ? Math.Round(end - start, 1) : Math.Round(outcome.AudioSeconds, 1),
            device = separator.DeviceDescription,
        };
    }

    /// <summary>The optional sound separation model for the system check.</summary>
    internal static IEnumerable<CheckItem> OptionalSoundSeparationChecks()
    {
        yield return FeatureItem("sound-separation", "soundSeparation", ModelFeatures.SoundSeparation);
    }
}
