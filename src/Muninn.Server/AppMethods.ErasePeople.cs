using System.Diagnostics;
using Muninn.Analysis.Captioning;
using Muninn.Analysis.Erase;
using Muninn.Analysis.Imaging;
using Muninn.Analysis.Runtime;

namespace Muninn.Server;

/// <param name="Removals">Removals already made (the photo's own and the ones of «Seguir quitando»): people are found on the photo without them, so
/// someone already removed is not offered again.</param>
public sealed record ErasePeopleParams(string Source, List<Muninn.Core.Model.EraseOp>? Removals = null);

/// <summary>
/// "Personas" of "Borrar objetos": the people of a photo, found with Florence-2 (object detection) and outlined with SAM 2, so the editor can offer
/// "click a person to remove them whole". Everything runs on this computer.
/// </summary>
public sealed partial class AppMethods
{
    private const int PeopleCacheSize = 6;
    private static readonly List<(string Key, List<FoundPerson> People)> PeopleCache = new();
    private static readonly SemaphoreSlim PeopleGate = new(1, 1);

    /// <summary>Whether the detector of the "Personas" tool (Florence-2, pack <c>captions</c>) is installed.</summary>
    internal static bool PeopleAvailable => FlorenceCaptioner.Available;

    /// <summary>
    /// <c>{ people: [{ box, points, outline, coverage }], seconds }</c>: each person's prompt (box and clicks, sent back in <c>erase.select</c>'s
    /// <c>people</c>), their outline as an SVG path in 0..1 of the photo and their share of it. Sorted left to right. Cached per photo version.
    /// </summary>
    private async Task<object?> ErasePeople(RpcContext ctx)
    {
        var p = ctx.Get<ErasePeopleParams>();
        if (!File.Exists(p.Source))
        {
            throw MissingFileError(p.Source);
        }

        if (!Sam2Segmenter.ModelsInstalled)
        {
            throw RpcException.Say(-32000, "server.erase.selectModelMissing");
        }

        if (!PeopleAvailable)
        {
            throw RpcException.Say(-32000, "server.erase.peopleModelMissing");
        }

        var watch = Stopwatch.StartNew();
        var picture = await SelectionPictureAsync(p.Source, p.Removals, ctx.Cancellation).ConfigureAwait(false);
        var key = FileKey(picture);
        await PeopleGate.WaitAsync(ctx.Cancellation).ConfigureAwait(false);
        List<FoundPerson> people;
        try
        {
            var hit = PeopleCache.FindIndex(c => c.Key == key);
            if (hit >= 0)
            {
                people = PeopleCache[hit].People;
            }
            else
            {
                people = await Task.Run(() => FindPeople(picture, ctx.Cancellation), ctx.Cancellation).ConfigureAwait(false);
                PeopleCache.Add((key, people));
                while (PeopleCache.Count > PeopleCacheSize)
                {
                    PeopleCache.RemoveAt(0);
                }
            }
        }
        finally
        {
            PeopleGate.Release();
        }

        return new
        {
            people = people.Select(f => new { box = f.Prompt.Box, points = f.Prompt.Points, outline = f.Outline, coverage = f.Coverage }),
            seconds = Math.Round(watch.Elapsed.TotalSeconds, 2),
        };
    }

    private static List<FoundPerson> FindPeople(string source, CancellationToken ct)
    {
        IReadOnlyList<DetectedObject> objects;
        // Florence-2 is big and only needed once per photo: loaded for this call and freed straight after.
        using (var florence = new FlorenceCaptioner(new OnnxRuntimeFactory(ComputeMode.Auto)))
        {
            objects = florence.Detect(ImageLoader.Load(source, FlorenceCaptioner.ImageSize));
        }

        ct.ThrowIfCancellationRequested();
        var boxes = PersonFinder.People(objects);
        var found = new List<FoundPerson>();
        foreach (var prompt in PersonFinder.Prompts(boxes))
        {
            ct.ThrowIfCancellationRequested();
            var (mask, width, height) = Segmenter.Select(source, null, null, null, new[] { prompt });
            var inside = MaskOps.Count(mask);
            if (inside == 0)
            {
                continue;
            }

            found.Add(new FoundPerson(prompt, PersonFinder.Outline(mask, width, height), Math.Round(inside / (double)mask.Length, 4)));
        }

        return found;
    }
}
