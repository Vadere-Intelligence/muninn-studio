using System.Security.Cryptography;
using System.Text;
using Microsoft.ML.OnnxRuntime;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Runtime;
using Muninn.Core.Looks;
using Muninn.Core.Media;
using Muninn.Core.Processing;

namespace Muninn.Analysis.Enhance;

/// <summary>
/// Real-ESRGAN <c>realesr-general-x4v3</c> (BSD-3-Clause, exported by tools/export-models/export_realesrgan.py) run tile by tile on the GPU
/// (CPU when CUDA is not available). The 4x result is brought back to the size the frame needs with ffmpeg (Lanczos) and cached on disk.
/// </summary>
public sealed class RealEsrganUpscaler : IPhotoEnhancer
{
    public const string ModelFile = "realesrgan_x4v3.onnx";
    private const string CacheVersion = "sr1";
    private const int Tile = 256;
    private const int Pad = 12;

    private readonly OnnxRuntimeFactory _factory;
    private readonly IdleModel<InferenceSession> _model;

    public RealEsrganUpscaler(OnnxRuntimeFactory? factory = null)
    {
        _factory = factory ?? new OnnxRuntimeFactory();
        // freed after a few idle minutes (IdleModels), so the analysis finds the graphics memory free
        _model = new IdleModel<InferenceSession>(() => _factory.Create(ModelLocator.Model(ModelFile)), () => _factory.Create(ModelLocator.Model(ModelFile), allowGpu: false));
    }

    public bool Available => ModelLocator.HasModel(ModelFile);

    /// <summary>Where the upscaled copy of a photo lives (the key holds the source file version, the target size and the model version).</summary>
    public static string CachePath(NormalizedAsset source, int targetLongSide, string cacheDir)
    {
        var info = new FileInfo(source.Path);
        var text = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{targetLongSide}|{CacheVersion}";
        var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant()[..20];
        return Path.Combine(cacheDir, "photos-sr", key + ".png");
    }

    public async Task<NormalizedAsset> UpscaleAsync(NormalizedAsset source, int targetLongSide, string cacheDir, CancellationToken ct)
    {
        var output = CachePath(source, targetLongSide, cacheDir);
        if (File.Exists(output))
        {
            return PhotoNormalizer.ReadPngSize(output);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        // Per-call names: the same photo can be upscaled by two workers at once (it appears twice in the film), and a shared name made one delete the other's raw file.
        var token = Guid.NewGuid().ToString("N")[..8];
        var rawPath = output + "." + token + ".part.rgb";
        var partial = output + "." + token + ".part.png";
        try
        {
            var (width, height) = await Task.Run(() => RunModel(source.Path, rawPath, ct), ct).ConfigureAwait(false);
            var wide = width >= height;
            var scale = wide ? $"scale=w={targetLongSide}:h=-2:flags=lanczos" : $"scale=w=-2:h={targetLongSide}:flags=lanczos";
            await ProcessRunner.RunCheckedAsync(
                "ffmpeg",
                new[] { "-v", "error", "-y", "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", $"{width}x{height}", "-i", rawPath, "-vf", scale + ",format=rgb24", "-frames:v", "1", "-compression_level", "1", partial },
                cancellationToken: ct).ConfigureAwait(false);
            File.Move(partial, output, overwrite: true);
        }
        finally
        {
            foreach (var f in new[] { rawPath, partial })
            {
                if (File.Exists(f))
                {
                    File.Delete(f);
                }
            }
        }

        return PhotoNormalizer.ReadPngSize(output);
    }

    /// <summary>Runs the network over the whole photo and writes the 4x result as raw RGB24. Returns its size.</summary>
    private (int Width, int Height) RunModel(string path, string rawPath, CancellationToken ct)
    {
        var image = ImageLoader.Load(path, 4096);
        var w = image.Width;
        var h = image.Height;
        var ow = w * 4;
        var oh = h * 4;
        using var raw = new FileStream(rawPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 20);
        raw.SetLength((long)ow * oh * 3);
        // a full graphics card: the idle models make room, else the network runs on the processor (the whole photo again: written tiles are overwritten)
        _model.Run(session =>
        {
            var row = new byte[Tile * 4 * 3];
            for (var ty = 0; ty < h; ty += Tile)
            {
                for (var tx = 0; tx < w; tx += Tile)
                {
                    ct.ThrowIfCancellationRequested();
                    var tw = Math.Min(Tile, w - tx);
                    var th = Math.Min(Tile, h - ty);
                    var inW = tw + (2 * Pad);
                    var inH = th + (2 * Pad);
                    var data = new float[3 * inW * inH];
                    for (var y = 0; y < inH; y++)
                    {
                        var sy = Math.Clamp(ty + y - Pad, 0, h - 1);
                        for (var x = 0; x < inW; x++)
                        {
                            var sx = Math.Clamp(tx + x - Pad, 0, w - 1);
                            var s = ((sy * w) + sx) * 3;
                            var o = (y * inW) + x;
                            data[o] = image.Data[s] / 255f;
                            data[(inW * inH) + o] = image.Data[s + 1] / 255f;
                            data[(2 * inW * inH) + o] = image.Data[s + 2] / 255f;
                        }
                    }

                    using var input = OrtValue.CreateTensorValueFromMemory(data, new long[] { 1, 3, inH, inW });
                    using var runOptions = new RunOptions();
                    using var result = session.Run(runOptions, new[] { "image" }, new[] { input }, new[] { "upscaled" });
                    var span = result[0].GetTensorDataAsSpan<float>();
                    var outW = inW * 4;
                    var outH = inH * 4;
                    for (var y = 0; y < th * 4; y++)
                    {
                        var srcY = (Pad * 4) + y;
                        for (var x = 0; x < tw * 4; x++)
                        {
                            var srcX = (Pad * 4) + x;
                            var o = (srcY * outW) + srcX;
                            row[x * 3] = ToByte(span[o]);
                            row[(x * 3) + 1] = ToByte(span[(outW * outH) + o]);
                            row[(x * 3) + 2] = ToByte(span[(2 * outW * outH) + o]);
                        }

                        raw.Seek((((long)((ty * 4) + y) * ow) + (tx * 4)) * 3, SeekOrigin.Begin);
                        raw.Write(row, 0, tw * 4 * 3);
                    }
                }
            }

            return true;
        });

        raw.Flush();
        return (ow, oh);
    }

    private static byte ToByte(float v)
    {
        return (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
    }
}
