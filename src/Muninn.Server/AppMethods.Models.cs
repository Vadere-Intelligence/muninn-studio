using Muninn.Analysis.Enhance;
using Muninn.Analysis.Runtime;
using Muninn.Core.Localization;

namespace Muninn.Server;

public sealed partial class AppMethods
{
    private static void RegisterModels(RpcDispatcher rpc)
    {
        rpc.Register("models.status", _ => Task.FromResult<object?>(ModelsStatus()));
    }

    /// <summary>
    /// <c>models.status</c>: <c>{ dir, features: [{ id, available, missing }] }</c>. <c>dir</c> is the models folder the server reads (the app downloads into it),
    /// every feature lists the model files it still lacks. Nothing is loaded: it only looks at the files, so it is cheap to ask again after a download.
    /// </summary>
    public static object ModelsStatus()
    {
        return new
        {
            dir = ModelLocator.ModelsDirectory(),
            features = ModelFeatures.All().Select(f => new { id = f.Id, available = f.Available, missing = f.Missing }).ToList(),
        };
    }

    /// <summary>The optional models of the photo tools (upscale, restore faces, colourise, art styles) for the system check.</summary>
    internal static IEnumerable<CheckItem> OptionalEnhanceChecks()
    {
        yield return FeatureItem("enhance-upscale", "upscale", ModelFeatures.Upscale);
        yield return FeatureItem("enhance-restore", "restore", ModelFeatures.Restore);
        yield return FeatureItem("enhance-colorize", "colorize", ModelFeatures.Colorize);
        yield return FeatureItem("enhance-style", "style", ModelFeatures.Style);
    }

    private static CheckItem FeatureItem(string id, string key, string feature)
    {
        var missing = ModelFeatures.Get(feature).Missing;
        var ok = missing.Count == 0;
        return new CheckItem(id, Loc.T($"check.{key}.label"), false, ok, ok ? Loc.T("check.ready") : Loc.T($"check.{key}.none"), ok ? null : Loc.T($"check.{key}.hint", ("dir", ModelLocator.ModelsDirectory()), ("names", string.Join(", ", missing))));
    }
}
