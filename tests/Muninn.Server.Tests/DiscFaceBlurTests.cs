using Muninn.Analysis.Faces;
using Muninn.Core.Model;
using Muninn.Disc;
using Muninn.Server;

namespace Muninn.Server.Tests;

/// <summary>A disc hides the same faces as the MP4 of the project (review 03, finding 1).</summary>
public sealed class DiscFaceBlurTests
{
    [Fact]
    public async Task ScenesThatHideFacesAreCheckedOncePerProjectBeforeTheDiscIsRendered()
    {
        var hidden = new Clip { Id = "c1", Kind = ClipKind.Photo, Source = "/m/child.jpg", Duration = 4, FaceBlur = new FaceBlurSpec() };
        var plain = new Clip { Id = "c2", Kind = ClipKind.Photo, Source = "/m/b.jpg", Duration = 4 };
        var project = new Project
        {
            Name = "Verano",
            Films = new List<Film>
            {
                new() { Id = "f1", Name = "Uno", Tracks = new FilmTracks { Visual = new List<Clip> { plain } } },
                new() { Id = "f2", Name = "Dos", Tracks = new FilmTracks { Visual = new List<Clip> { hidden } } },
            },
        };
        var other = project with { Name = "Otro" };
        var sources = project.Films.Select(f => new DiscBuilder.FilmSource(project, f)).Append(new DiscBuilder.FilmSource(other, other.Films[1])).ToList();
        Assert.True(FaceBlurWorkflow.NeedsAnalysis(hidden));

        var calls = new List<string>();
        Task<Project> Ensure(Project p, string cache, CancellationToken ct)
        {
            calls.Add(p.Name);
            // What the face search gives back: the scene now carries the analysis of what it shows.
            return Task.FromResult(p with
            {
                Films = p.Films.Select(f => f with { Tracks = f.Tracks with { Visual = f.Tracks.Visual.Select(c => c.FaceBlur is null ? c : c with { FaceBlur = c.FaceBlur with { Analysis = new FaceAnalysisData() } }).ToList() } }).ToList(),
            });
        }

        var checkedSources = await AppMethods.CheckFaceBlurAsync(sources, "/cache", CancellationToken.None, Ensure);

        Assert.Equal(new[] { "Verano", "Otro" }, calls);
        Assert.Equal(new[] { "f1", "f2", "f2" }, checkedSources.Select(s => s.Film.Id));
        Assert.All(new[] { checkedSources[1], checkedSources[2] }, s => Assert.False(FaceBlurWorkflow.NeedsAnalysis(s.Film.Tracks.Visual[0])));
        Assert.Same(checkedSources[0].Project, checkedSources[1].Project);
        Assert.Contains(checkedSources[1].Film, checkedSources[1].Project.Films);
    }
}
