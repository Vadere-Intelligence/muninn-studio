using System.Text.RegularExpressions;
using Muninn.Analysis.Runtime;
using Xunit;

namespace Muninn.Analysis.Tests;

/// <summary>The download manifest of the app (app/shared/models.ts) and the features of the engine name the same packs and files.</summary>
public sealed class ModelManifestTests
{
    private sealed record Pack(string Id, List<string> Files, List<string> Requires);

    private static List<Pack> Manifest()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Muninn.sln")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var text = File.ReadAllText(Path.Combine(dir!.FullName, "app", "shared", "models.ts")).Replace("\r\n", "\n", StringComparison.Ordinal);
        var list = text[text.IndexOf("export const MODEL_PACKS", StringComparison.Ordinal)..];
        list = list[..list.IndexOf("\n];", StringComparison.Ordinal)];
        var packs = new List<Pack>();
        foreach (var block in Regex.Split(list, @"\n  \{\n").Skip(1))
        {
            var id = Regex.Match(block, @"id: '([^']+)'").Groups[1].Value;
            var files = Regex.Matches(block, @"path: '([^']+)'").Select(m => m.Groups[1].Value).ToList();
            var requires = Regex.Match(block, @"requires: \[([^\]]*)\]") is { Success: true } r
                ? Regex.Matches(r.Groups[1].Value, "'([^']+)'").Select(m => m.Groups[1].Value).ToList()
                : new List<string>();
            packs.Add(new Pack(id, files, requires));
        }

        return packs;
    }

    [Fact]
    public void EveryFeatureIsAPackWithTheSameIdAndItsFiles()
    {
        var packs = Manifest();
        var features = ModelFeatures.All();
        Assert.Equal(features.Select(f => f.Id).Order(StringComparer.Ordinal), packs.Select(p => p.Id).Order(StringComparer.Ordinal));
        foreach (var feature in features)
        {
            var pack = packs.Single(p => p.Id == feature.Id);
            var offered = pack.Files.Concat(pack.Requires.SelectMany(r => packs.Single(p => p.Id == r).Files)).ToHashSet(StringComparer.Ordinal);
            Assert.All(feature.Files, file => Assert.Contains(file, offered));
        }
    }

    [Fact]
    public void TheSubjectModelCanBeDownloaded()
    {
        Assert.Contains(Manifest(), p => p.Files.Contains(Muninn.Analysis.Select.SubjectSegmenter.ModelFile));
    }
}
