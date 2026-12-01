using Photostory.Core.Beats;
using Photostory.Core.Directing;
using Photostory.Core.Model;

namespace Photostory.Core.Tests;

internal static class TestData
{
    public static List<MediaItem> Media(int photos = 24, int videos = 3)
    {
        var list = new List<MediaItem>();
        var start = new DateTimeOffset(2026, 7, 1, 10, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < photos; i++)
        {
            var vertical = i % 5 == 3;
            // File order is deliberately not capture order.
            var taken = start.AddHours(((i * 7) % photos) * 3);
            list.Add(new MediaItem($"/media/p{i:D2}.jpg", ClipKind.Photo, vertical ? 1200 : 1920, vertical ? 1800 : 1080, 0, false, taken, taken, false));
        }

        for (var i = 0; i < videos; i++)
        {
            var taken = start.AddHours((i * 9) + 1);
            list.Add(new MediaItem($"/media/v{i}.mp4", ClipKind.Video, i == 1 ? 1080 : 1920, i == 1 ? 1920 : 1080, 12 + (i * 3), true, taken, taken, false));
        }

        return list;
    }

    public static List<SongInput> Songs()
    {
        return new List<SongInput>
        {
            new("/music/a.mp3", 56, BeatAnalysis.Grid("a.mp3", 56, 120, 0.1)),
            new("/music/b.mp3", 60, BeatAnalysis.Grid("b.mp3", 60, 96, 0.3)),
        };
    }

    public static DirectorOptions Options(long seed, string style = "travel")
    {
        return new DirectorOptions { Seed = seed, Style = style, Output = new OutputSettings { Width = 1920, Height = 1080, Fps = new Fps(25, 1) } };
    }

    public static Project Project(long seed, string style = "travel")
    {
        return Director.Generate(Media(), Songs(), Options(seed, style));
    }
}
