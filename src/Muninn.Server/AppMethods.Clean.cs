using Muninn.Core.Localization;
using Muninn.Core.Media;

namespace Muninn.Server;

/// <param name="Path">The audio or video file to clean.</param>
/// <param name="Output">Where to write it; null = «name (limpio).ext» beside the original.</param>
public sealed record MediaCleanParams(string Path, CleanOptions Options, string? Output = null);

/// <summary>«Limpiar un archivo»: noise, shake and loudness of one audio or video file, without a film (<c>media.clean</c>).</summary>
public sealed partial class AppMethods
{
    private void RegisterClean(RpcDispatcher rpc)
    {
        rpc.Register("media.clean", MediaClean);
    }

    /// <summary>Synchronous progress: the notifications keep their order.</summary>
    private sealed class DirectProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value)
        {
            handler(value);
        }
    }

    private async Task<object?> MediaClean(RpcContext ctx)
    {
        var p = ctx.Get<MediaCleanParams>();
        RequireFile(p.Path);
        if (p.Options is null || !p.Options.Any)
        {
            throw RpcException.Say(-32602, "server.clean.choose");
        }

        if (!MediaCleaner.IsAudioFile(p.Path) && !MediaProbe.IsVideo(p.Path))
        {
            throw RpcException.Say(-32602, "server.clean.chooseFile");
        }

        if (p.Options.StabilizeLevel != Muninn.Core.Model.StabilizeLevel.Off && !Muninn.Core.Processing.FfmpegCapabilities.CanStabilize)
        {
            throw RpcException.Say(-32602, "core.clean.noStabilize");
        }

        var progress = new DirectProgress<(string Stage, double Fraction)>(x => ctx.Notify("progress", new { requestId = ctx.Id, task = "clean", stage = x.Stage, done = (int)Math.Round(x.Fraction * 1000), total = 1000 }));
        string output;
        try
        {
            output = await MediaCleaner.CleanAsync(p.Path, p.Options, p.Output, progress, ctx.Cancellation).ConfigureAwait(false);
        }
        catch (InvalidOperationException e)
        {
            throw new RpcException(-32602, e.Message);
        }

        return new { path = output, bytes = new FileInfo(output).Length };
    }
}
