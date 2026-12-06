using System.Security.Cryptography;
using System.Text;
using Muninn.Analysis.Enhance;
using Muninn.Analysis.Erase;
using Muninn.Analysis.Imaging;
using Muninn.Core.Looks;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Analysis.Retouch;

/// <summary>
/// The retouching step of the photo chain: spot healing and clone (<see cref="SpotEngine"/>) right after the removals, and portrait retouching
/// (<see cref="PortraitEngine"/>) after the faces. Results are PNGs in <c>photos-spots</c> and <c>photos-portrait</c>, keyed by the photo file, its size and
/// the settings, so the editor preview, the thumbnails and the export share them.
/// </summary>
public sealed class PhotoRetoucher : IPhotoRetoucher
{
    private readonly IInpainter? _inpainter;
    private readonly bool _lamaOnDemand;
    private LamaInpainter? _lama;
    private Faces.FaceService? _faces;
    private readonly object _gate = new();

    public PhotoRetoucher(IInpainter? inpainter = null)
    {
        _inpainter = inpainter;
        _lamaOnDemand = inpainter is null;
    }

    public string SpotFlavour => LamaWanted() ? "L" : "";

    public bool PortraitAvailable => Runtime.ModelLocator.HasModel("yunet.onnx") && Runtime.ModelLocator.HasModel("sface.onnx");

    public static string CachePath(NormalizedAsset source, string step, string key, string cacheDir)
    {
        var info = new FileInfo(source.Path);
        var text = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{step}|{key}";
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant()[..20];
        return Path.Combine(cacheDir, "photos-" + step, hash + ".png");
    }

    public Task<NormalizedAsset> SpotsAsync(NormalizedAsset source, IReadOnlyList<SpotOp> ops, string cacheDir, CancellationToken ct)
    {
        if (ops.Count == 0)
        {
            return Task.FromResult(source);
        }

        var flavour = SpotFlavour;
        var output = CachePath(source, "spots", RetouchPolicy.SpotKey(ops) + flavour, cacheDir);
        return CachedAsync(
            source,
            output,
            () =>
            {
                // The strokes apply one after the other, so the result of the longest earlier list that is already cached is where this one starts:
                // adding a stroke only heals that stroke, not every earlier one again.
                var start = 0;
                var path = source.Path;
                for (var k = ops.Count - 1; k >= 1; k--)
                {
                    var earlier = CachePath(source, "spots", RetouchPolicy.SpotKey(ops.Take(k).ToList()) + flavour, cacheDir);
                    if (File.Exists(earlier))
                    {
                        start = k;
                        path = earlier;
                        break;
                    }
                }

                var rest = start == 0 ? ops : ops.Skip(start).ToList();
                return SpotEngine.Apply(ImageLoader.Load(path, 16384), rest, Inpainter(), ct);
            },
            ct);
    }

    public Task<NormalizedAsset> PortraitAsync(NormalizedAsset source, PortraitRetouch portrait, string cacheDir, CancellationToken ct)
    {
        var key = RetouchPolicy.PortraitKey(portrait);
        if (key.Length == 0 || !PortraitAvailable)
        {
            return Task.FromResult(source);
        }

        var output = CachePath(source, "portrait", key, cacheDir);
        return CachedAsync(
            source,
            output,
            () =>
            {
                var image = ImageLoader.Load(source.Path, 16384);
                var faces = Faces().Detect(image);
                return PortraitEngine.Apply(image, faces, portrait);
            },
            ct);
    }

    /// <summary>Faces YuNet finds in a picture (the detector is shared with the portrait step).</summary>
    public List<Faces.DetectedFace> DetectFaces(RgbImage image) => Faces().Detect(image);

    private bool LamaWanted() => _inpainter is not null || (_lamaOnDemand && LamaInpainter.ModelInstalled);

    private IInpainter? Inpainter()
    {
        if (_inpainter is not null)
        {
            return _inpainter;
        }

        if (!_lamaOnDemand || !LamaInpainter.ModelInstalled)
        {
            return null;
        }

        lock (_gate)
        {
            return _lama ??= new LamaInpainter();
        }
    }

    private Faces.FaceService Faces()
    {
        lock (_gate)
        {
            return _faces ??= new Faces.FaceService(new Runtime.OnnxRuntimeFactory());
        }
    }

    private static async Task<NormalizedAsset> CachedAsync(NormalizedAsset source, string output, Func<RgbImage?> work, CancellationToken ct)
    {
        var marker = output + ".same";
        if (File.Exists(output))
        {
            return PhotoNormalizer.ReadPngSize(output);
        }

        if (File.Exists(marker))
        {
            return source;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var result = await Task.Run(work, ct).ConfigureAwait(false);
        if (result is null)
        {
            File.WriteAllBytes(marker, Array.Empty<byte>());
            return source;
        }

        var partial = output + "." + Guid.NewGuid().ToString("N")[..8] + ".part.png";
        try
        {
            FaceRestorer.SavePng(result, partial);
            File.Move(partial, output, overwrite: true);
        }
        finally
        {
            if (File.Exists(partial))
            {
                File.Delete(partial);
            }
        }

        return PhotoNormalizer.ReadPngSize(output);
    }
}
