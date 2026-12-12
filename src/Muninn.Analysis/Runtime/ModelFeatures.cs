using Muninn.Analysis.Captioning;
using Muninn.Analysis.Enhance;
using Muninn.Analysis.Erase;
using Muninn.Analysis.Video;
using Muninn.Core.Looks;

namespace Muninn.Analysis.Runtime;

/// <summary>An AI feature and the model files (relative to the models folder) it needs.</summary>
public sealed record ModelFeature(string Id, IReadOnlyList<string> Files)
{
    public bool Available => Files.All(ModelLocator.HasModel);

    public IReadOnlyList<string> Missing => Files.Where(f => !ModelLocator.HasModel(f)).ToList();
}

/// <summary>
/// Which AI feature needs which model files. Every model is optional: a missing one switches its feature off (the film is still made); the app asks
/// for this list (<c>models.status</c>) to show what is on and what the downloader would add.
/// </summary>
public static class ModelFeatures
{
    public const string Photos = "photos";
    public const string Faces = "faces";
    public const string Speech = "speech";
    public const string Beats = "beats";
    public const string Search = "search";
    public const string Captions = "captions";
    public const string Depth3d = "depth";
    public const string Erase = "erase";
    public const string EraseSelect = "erase-select";
    public const string EraseHigh = "erase-hq";
    public const string Select = "select";
    public const string SlowMotion = "slow-motion";
    public const string Upscale = "upscale";
    public const string Restore = "restore";
    public const string Colorize = "colorize";
    public const string Style = "style";
    public const string SoundSeparation = "sound-separation";

    private const string Depth3dModel = Depth.DepthAnythingRunner.ModelFile;

    private static readonly string[] SearchFiles = { "clip_vit_l14_text.onnx", "clip_vocab.json", "clip_merges.txt" };
    private static readonly string[] FaceFiles = { "yunet.onnx", "sface.onnx" };

    public static IReadOnlyList<ModelFeature> All()
    {
        return new[]
        {
            new ModelFeature(Photos, new[] { "clip_vit_l14_image.onnx", "aesthetic_l14.onnx", "clip_tags.json" }),
            new ModelFeature(Faces, FaceFiles),
            new ModelFeature(Speech, new[] { "silero_vad.onnx" }),
            new ModelFeature(Beats, new[] { "beat_this.onnx", "beat_this_melfb_513x128.f32" }),
            new ModelFeature(Search, SearchFiles),
            new ModelFeature(Captions, FlorenceCaptioner.Files),
            new ModelFeature(Depth3d, new[] { Depth3dModel }),
            new ModelFeature(Erase, new[] { LamaInpainter.ModelFile }),
            new ModelFeature(EraseSelect, new[] { Sam2Segmenter.EncoderFile, Sam2Segmenter.DecoderFile }),
            new ModelFeature(Select, new[] { Muninn.Analysis.Select.SubjectSegmenter.ModelFile }),
            new ModelFeature(EraseHigh, SdInpainter.Files.Concat(new[] { "clip_vocab.json", "clip_merges.txt" }).ToArray()),
            new ModelFeature(SlowMotion, new[] { RifeInterpolator.ModelFile }),
            new ModelFeature(Upscale, new[] { RealEsrganUpscaler.ModelFile }),
            new ModelFeature(Restore, FaceFiles.Concat(new[] { FaceRestorer.ModelFile }).ToArray()),
            new ModelFeature(Colorize, new[] { DdColorizer.ModelFile }),
            new ModelFeature(Style, ArtStyles.All.Select(s => s.ModelFile).ToArray()),
            new ModelFeature(SoundSeparation, new[] { Audio.DemucsSeparator.ModelFile }),
        };
    }

    public static ModelFeature Get(string id)
    {
        return All().First(f => f.Id == id);
    }
}
