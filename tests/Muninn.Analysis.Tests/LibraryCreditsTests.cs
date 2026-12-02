using Muninn.Analysis.Integration;
using Muninn.Core.Audio;
using Muninn.Core.Model;
using Xunit;

namespace Muninn.Analysis.Tests;

public class LibraryCreditsTests
{
    [Fact]
    public void SongsAddedByPathFromTheLibraryKeepTheirAttribution()
    {
        var dir = Directory.CreateTempSubdirectory("muninn-lib-");
        try
        {
            Directory.CreateDirectory(Path.Combine(dir.FullName, "music"));
            File.WriteAllText(Path.Combine(dir.FullName, "music", "calm.mp3"), "x");
            var manifest = new LibraryManifest
            {
                Items = new List<LibraryItem>
                {
                    new() { Id = "calm", Kind = "music", Title = "Calm", TitleEs = "Calma", File = "music/calm.mp3", Duration = 90, Author = "Kevin MacLeod", License = "CC-BY 4.0", Credit = "Calma, de Kevin MacLeod (CC BY 4.0)" },
                },
            };
            File.WriteAllText(Path.Combine(dir.FullName, "manifest.json"), ProjectJson.Serialize(manifest));
            var library = new AudioLibrary(dir.FullName);
            var file = library.FilePath(library.Find("calm")!);
            var film = new Film
            {
                Id = "f",
                Name = "f",
                Tracks = new FilmTracks
                {
                    Audio = new List<AudioTrack>
                    {
                        new() { Id = "music", Kind = AudioTrackKind.Music, Songs = new List<Song> { new() { File = file, Duration = 60 }, new() { File = "/home/me/own.mp3", Duration = 30 } } },
                    },
                },
            };
            var project = new Project { Name = "p", Films = new List<Film> { film } };

            var result = AutoMontage.AttachLibraryCredits(project, library);

            var songs = result.Films[0].Tracks.Audio[0].Songs;
            Assert.Equal("calm", songs[0].LibraryId);
            Assert.Equal("Calma, de Kevin MacLeod (CC BY 4.0)", songs[0].Credit);
            Assert.Null(songs[1].LibraryId);
            Assert.Null(songs[1].Credit);
        }
        finally
        {
            dir.Delete(true);
        }
    }
}
