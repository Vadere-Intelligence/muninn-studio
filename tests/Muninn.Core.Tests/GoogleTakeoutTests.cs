using Muninn.Core.Library;
using Xunit;

namespace Muninn.Core.Tests;

public sealed class GoogleTakeoutTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-takeout-" + Guid.NewGuid().ToString("N")[..8]);

    public GoogleTakeoutTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try
        {
            TestFiles.DeleteDirectory(_dir);
        }
        catch (IOException)
        {
        }
    }

    private static string Cut(string media) => (media + ".supplemental-metadata")[..46];

    public static IEnumerable<object[]> MatchTable()
    {
        // exact names, old and new style
        yield return new object[] { "IMG_1234.jpg", "IMG_1234.jpg", true };
        yield return new object[] { "IMG_1234.jpg", "IMG_1234.jpg.supplemental-metadata", true };
        yield return new object[] { "IMG_1234.JPG", "IMG_1234.jpg", true };
        yield return new object[] { "IMG_1234.heic", "IMG_1234.heic.supplemental-metadata", true };
        yield return new object[] { "VID_20200101_101010.mp4", "VID_20200101_101010.mp4.supplemental-metadata", true };
        yield return new object[] { "PXL_20230101_101010123.MP.jpg", "PXL_20230101_101010123.MP.jpg.supplemental-metadata", true };

        // the suffix cut by Google, down to a single letter and the bare dot
        yield return new object[] { "IMG_1234.jpg", "IMG_1234.jpg.supplemental-metad", true };
        yield return new object[] { "IMG_1234.jpg", "IMG_1234.jpg.supplemental-me", true };
        yield return new object[] { "IMG_1234.jpg", "IMG_1234.jpg.supp", true };
        yield return new object[] { "IMG_1234.jpg", "IMG_1234.jpg.s", true };
        yield return new object[] { "IMG_1234.jpg", "IMG_1234.jpg.", true };

        // names cut at 46 characters (extension and suffix lost)
        yield return new object[] { "Screenshot_2020-01-01-12-34-56-123_com.google.android.apps.photos.jpg", "Screenshot_2020-01-01-12-34-56-123_com.google.a", true };
        yield return new object[] { "Screenshot_2020-01-01-12-34-56-123_com.google.android.apps.photos.jpg", Cut("Screenshot_2020-01-01-12-34-56-123_com.google.android.apps.photos.jpg"), true };
        yield return new object[] { "20200101_120000_very_long_file_name_of_a_camera.jpg", Cut("20200101_120000_very_long_file_name_of_a_camera.jpg"), true };
        yield return new object[] { "a_name_that_is_exactly_thirty_chars.jpg", Cut("a_name_that_is_exactly_thirty_chars.jpg"), true };

        // duplicates: the counter moves behind the extension
        yield return new object[] { "IMG_1234(1).jpg", "IMG_1234.jpg(1)", true };
        yield return new object[] { "IMG_1234(1).jpg", "IMG_1234.jpg.supplemental-metadata(1)", true };
        yield return new object[] { "IMG_1234(2).jpg", "IMG_1234.jpg.supplemental-me(2)", true };
        yield return new object[] { "IMG_1234(1).jpg", "IMG_1234(1).jpg", true };
        yield return new object[] { "IMG_1234(1).jpg", "IMG_1234(1).jpg.supplemental-metadata", true };

        // edited copies share the JSON of the original (resolved by FindSidecar through OriginalName); the name alone does not match
        yield return new object[] { "IMG_1234-editado.jpg", "IMG_1234-editado.jpg", true };
        yield return new object[] { "IMG_1234-edited.jpg", "IMG_1234-edited.jpg.supplemental-metadata", true };

        // not mine
        yield return new object[] { "IMG_1234.jpg", "IMG_12345.jpg", false };
        yield return new object[] { "IMG_1234.jpg", "IMG_1234.png", false };
        yield return new object[] { "IMG_1234.jpg", "IMG_1235.jpg.supplemental-metadata", false };
        yield return new object[] { "IMG_1234.jpg", "IMG_1234.jpg(1)", false };
        yield return new object[] { "IMG_1234(1).jpg", "IMG_1234.jpg", false };
        yield return new object[] { "IMG_1234(1).jpg", "IMG_1234.jpg(2)", false };
        yield return new object[] { "IMG_1234.jpg", "IMG_1234.jpg.other-thing", false };
        yield return new object[] { "IMG_1234-editado.jpg", "IMG_1234.jpg", false };
        yield return new object[] { "IMG_1.jpg", "IMG", false };
        yield return new object[] { "Café_Ñandú.jpg", "Cafe_Nandu.jpg", false };
        yield return new object[] { "Café_Ñandú.jpg", "Café_Ñandú.jpg", true };
        yield return new object[] { "a_name_that_is_exactly_thirty_chars.jpg", "a_name_that_is_exactly_thirty_ch", false };
    }

    [Theory]
    [MemberData(nameof(MatchTable))]
    public void Sidecar_name_matching(string media, string jsonKey, bool expected)
    {
        Assert.Equal(expected, GoogleTakeout.MatchScore(media, jsonKey) > 0);
    }

    [Theory]
    [InlineData("IMG_1234-editado.jpg", "IMG_1234.jpg")]
    [InlineData("IMG_1234-edited.jpg", "IMG_1234.jpg")]
    [InlineData("IMG_1234-EDITED.JPG", "IMG_1234.JPG")]
    [InlineData("IMG_1234-editado(1).jpg", "IMG_1234(1).jpg")]
    [InlineData("IMG_1234-bearbeitet.jpg", "IMG_1234.jpg")]
    [InlineData("IMG_1234-modifié.jpg", "IMG_1234.jpg")]
    [InlineData("IMG_1234-modificato.jpg", "IMG_1234.jpg")]
    public void Edited_copies_know_their_original(string edited, string original)
    {
        Assert.True(GoogleTakeout.IsEditedName(edited));
        Assert.Equal(original, GoogleTakeout.OriginalName(edited));
    }

    [Theory]
    [InlineData("IMG_1234.jpg")]
    [InlineData("editado.jpg")]
    [InlineData("foto-edicion.jpg")]
    [InlineData("IMG_1234-ANIMATION.gif")]
    public void Other_files_are_not_edited_copies(string name)
    {
        Assert.False(GoogleTakeout.IsEditedName(name));
        Assert.Null(GoogleTakeout.OriginalName(name));
    }

    private string Touch(string name, string? content = null)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, content ?? "x");
        return path;
    }

    private static string Json(long seconds, double lat = 0, double lon = 0, string extra = "")
    {
        return "{\"title\":\"x\",\"photoTakenTime\":{\"timestamp\":\"" + seconds + "\",\"formatted\":\"x\"},"
            + "\"geoData\":{\"latitude\":" + lat.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"longitude\":" + lon.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"altitude\":0.0}" + extra + "}";
    }

    [Fact]
    public void FindSidecar_resolves_files_on_disk()
    {
        var photo = Touch("IMG_0001.jpg");
        var supplemental = Touch("IMG_0001.jpg.supplemental-metadata.json", Json(1_600_000_000));
        var dupPhoto = Touch("IMG_0001(1).jpg");
        var dupJson = Touch("IMG_0001.jpg.supplemental-metadata(1).json", Json(1_600_000_500));
        var edited = Touch("IMG_0001-editado.jpg");
        var oldStyle = Touch("IMG_0002.jpg");
        var oldJson = Touch("IMG_0002.jpg.json", Json(1_500_000_000));
        var cutPhoto = Touch("IMG_0003.jpg");
        var cutJson = Touch("IMG_0003.jpg.supplemen.json", Json(1_500_000_100));
        var none = Touch("IMG_0099.jpg");
        Touch("metadatos.json", "{\"title\":\"Viaje\"}");
        Touch("metadata.json", "{\"title\":\"Viaje\"}");

        Assert.Equal(supplemental, GoogleTakeout.FindSidecar(photo));
        Assert.Equal(dupJson, GoogleTakeout.FindSidecar(dupPhoto));
        Assert.Equal(supplemental, GoogleTakeout.FindSidecar(edited));
        Assert.Equal(oldJson, GoogleTakeout.FindSidecar(oldStyle));
        Assert.Equal(cutJson, GoogleTakeout.FindSidecar(cutPhoto));
        Assert.Null(GoogleTakeout.FindSidecar(none));
    }

    [Fact]
    public void An_edited_copy_with_its_own_json_uses_it()
    {
        var edited = Touch("IMG_7-edited.jpg");
        Touch("IMG_7.jpg.json", Json(1_500_000_000));
        var own = Touch("IMG_7-edited.jpg.json", Json(1_500_000_999));
        Assert.Equal(own, GoogleTakeout.FindSidecar(edited));
    }

    [Fact]
    public void The_title_finds_a_sidecar_whose_name_does_not_match()
    {
        var photo = Touch("Verano en la playa.jpg");
        var json = Touch("totally-different-name.json", "{\"title\":\"Verano en la playa.jpg\",\"photoTakenTime\":{\"timestamp\":\"1500000000\"}}");
        Assert.Equal(json, GoogleTakeout.FindSidecar(photo));
    }

    [Fact]
    public void Live_photo_video_has_its_own_sidecar()
    {
        var video = Touch("MVIMG_0004.mp4");
        var json = Touch("MVIMG_0004.mp4.supplemental-metadata.json", Json(1_500_000_000));
        Touch("MVIMG_0004.jpg.supplemental-metadata.json", Json(1_500_000_001));
        Assert.Equal(json, GoogleTakeout.FindSidecar(video));
    }

    [Fact]
    public void Timestamp_is_read_as_utc_seconds()
    {
        var sc = GoogleTakeout.Parse(Json(1_600_000_000));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_600_000_000), sc!.TakenUtc);
    }

    [Fact]
    public void Timestamp_becomes_the_wall_clock_of_the_zone()
    {
        var utc = DateTimeOffset.FromUnixTimeSeconds(1_600_000_000); // 2020-09-13 12:26:40 UTC
        var madrid = TimeZoneInfo.FindSystemTimeZoneById("Europe/Madrid");
        var wall = GoogleTakeout.ToWallClock(utc, madrid);
        Assert.Equal(new DateTime(2020, 9, 13, 14, 26, 40), wall.DateTime);
        Assert.Equal(TimeSpan.Zero, wall.Offset);
        Assert.Equal(new DateTime(2020, 9, 13, 12, 26, 40), GoogleTakeout.ToWallClock(utc, TimeZoneInfo.Utc).DateTime);
    }

    [Fact]
    public void Zone_follows_the_place_and_ignores_unknown_coordinates()
    {
        var spain = new TakeoutSidecar(null, 43.5, -5.6, null, null, [], false, null);
        var unknown = new TakeoutSidecar(null, 0, 0, null, null, [], false, null);
        Assert.Equal("Europe/Madrid", GoogleTakeout.ZoneForPlace(spain)?.Id);
        Assert.Null(GoogleTakeout.ZoneForPlace(unknown));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("\"\"")]
    [InlineData("\"abc\"")]
    public void Unknown_timestamps_are_no_date(string raw)
    {
        var sc = GoogleTakeout.Parse("{\"photoTakenTime\":{\"timestamp\":" + raw + "}}");
        Assert.Null(sc!.TakenUtc);
    }

    [Theory]
    [InlineData("1700000000000")]
    [InlineData("\"1700000000000\"")]
    public void Millisecond_timestamps_are_read_as_milliseconds(string raw)
    {
        var sc = GoogleTakeout.Parse("{\"photoTakenTime\":{\"timestamp\":" + raw + "}}");
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), sc!.TakenUtc);
    }

    [Theory]
    [InlineData("9223372036854775807")]
    [InlineData("\"999999999999999999\"")]
    public void Timestamps_beyond_any_date_are_no_date(string raw)
    {
        var sc = GoogleTakeout.Parse("{\"photoTakenTime\":{\"timestamp\":" + raw + "}}");
        Assert.Null(sc!.TakenUtc);
    }

    [Fact]
    public void Zero_zero_location_is_unknown()
    {
        var sc = GoogleTakeout.Parse(Json(1_600_000_000, 0, 0));
        Assert.False(sc!.HasPlace);
        Assert.False(GoogleTakeout.IsKnownLocation(0, 0));
        Assert.False(GoogleTakeout.IsKnownLocation(95, 10));
        Assert.True(GoogleTakeout.IsKnownLocation(43.5453, -5.6619));
    }

    [Fact]
    public void Location_prefers_the_edited_geoData_and_falls_back_to_the_exif_one()
    {
        var both = GoogleTakeout.Parse("{\"photoTakenTime\":{\"timestamp\":\"1600000000\"},\"geoData\":{\"latitude\":43.5,\"longitude\":-5.6,\"altitude\":12.0},\"geoDataExif\":{\"latitude\":10.0,\"longitude\":20.0}}");
        Assert.Equal(43.5, both!.Lat);
        Assert.Equal(12.0, both.Alt);
        var onlyExif = GoogleTakeout.Parse("{\"photoTakenTime\":{\"timestamp\":\"1600000000\"},\"geoData\":{\"latitude\":0.0,\"longitude\":0.0},\"geoDataExif\":{\"latitude\":10.0,\"longitude\":20.0}}");
        Assert.Equal(10.0, onlyExif!.Lat);
        Assert.Equal(20.0, onlyExif.Lon);
    }

    [Fact]
    public void Favourite_description_and_people_are_read()
    {
        var sc = GoogleTakeout.Parse(Json(1_600_000_000, extra: ",\"favorited\":true,\"description\":\"  En la playa \",\"people\":[{\"name\":\"Ana\"},{\"name\":\"ana\"},{\"name\":\"Luis\"}]"));
        Assert.True(sc!.Favourite);
        Assert.Equal("En la playa", sc.Description);
        Assert.Equal(new[] { "Ana", "Luis" }, sc.People);
        var plain = GoogleTakeout.Parse(Json(1_600_000_000));
        Assert.False(plain!.Favourite);
        Assert.Null(plain.Description);
        Assert.Empty(plain.People);
    }

    [Fact]
    public void Sidecar_date_wins_when_the_file_has_none_or_only_the_download_day()
    {
        var sc = GoogleTakeout.Parse(Json(1_600_000_000))!;
        var download = new DateTimeOffset(2024, 5, 1, 10, 0, 0, TimeSpan.Zero);
        var wall = GoogleTakeout.ToWallClock(sc.TakenUtc!.Value);
        Assert.Equal(wall, GoogleTakeout.PreferredDate(sc, null, true, download));
        Assert.Equal(wall, GoogleTakeout.PreferredDate(sc, download, false, download));
        // a real EXIF date far from the file time is kept
        Assert.Null(GoogleTakeout.PreferredDate(sc, new DateTimeOffset(2020, 9, 13, 14, 0, 0, TimeSpan.Zero), false, download));
    }

    [Fact]
    public void Detect_finds_a_takeout_and_its_albums()
    {
        var album = Path.Combine(_dir, "Google Fotos", "Viaje");
        Directory.CreateDirectory(album);
        File.WriteAllText(Path.Combine(album, "IMG_1.jpg.supplemental-metadata.json"), Json(1_600_000_000));
        File.WriteAllText(Path.Combine(album, "metadatos.json"), "{\"title\":\"Viaje\"}");
        File.WriteAllText(Path.Combine(_dir, "takeout-001.zip"), "x");
        var info = GoogleTakeout.Detect(_dir);
        Assert.True(info.IsTakeout);
        Assert.Equal(1, info.Albums);
        Assert.Equal(1, info.Zips);

        var other = Path.Combine(_dir, "otra");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other, "config.json"), "{\"a\":1}");
        Assert.False(GoogleTakeout.Detect(other).IsTakeout);
    }

    [Fact]
    public void Symbolic_link_follows_the_original()
    {
        var real = Path.Combine(_dir, "real");
        var staged = Path.Combine(_dir, "staged");
        Directory.CreateDirectory(real);
        Directory.CreateDirectory(staged);
        var photo = Path.Combine(real, "IMG_5.jpg");
        File.WriteAllText(photo, "x");
        var json = Path.Combine(real, "IMG_5.jpg.supplemental-metadata.json");
        File.WriteAllText(json, Json(1_600_000_000));
        var link = Path.Combine(staged, "IMG_5.jpg");
        try
        {
            File.CreateSymbolicLink(link, photo);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return; // links not allowed here (Windows without developer mode)
        }

        Assert.Equal(json, GoogleTakeout.FindSidecar(link));
    }

    /// <summary>Reading a pipe nobody writes in waits for ever, and the library never ended looking at that folder.</summary>
    [UnixFact]
    public async Task A_pipe_called_like_the_json_of_a_photo_is_not_waited_for()
    {
        var pipe = Path.Combine(_dir, "IMG_6.jpg.json");
        using (var made = System.Diagnostics.Process.Start("mkfifo", new[] { pipe })!)
        {
            await made.WaitForExitAsync();
        }

        File.CreateSymbolicLink(Path.Combine(_dir, "IMG_7.jpg.json"), pipe);
        foreach (var name in new[] { "IMG_6.jpg", "IMG_7.jpg" })
        {
            var photo = Path.Combine(_dir, name);
            File.WriteAllText(photo, "x");
            Assert.Null(await Task.Run(() => GoogleTakeout.For(photo)).WaitAsync(TimeSpan.FromSeconds(10)));
        }
    }

    [Fact]
    public void The_json_of_a_photo_can_be_a_link()
    {
        var photo = Path.Combine(_dir, "IMG_8.jpg");
        File.WriteAllText(photo, "x");
        var kept = Path.Combine(_dir, "kept.txt");
        File.WriteAllText(kept, Json(1_600_000_000));
        try
        {
            File.CreateSymbolicLink(photo + ".json", kept);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return; // links not allowed here (Windows without developer mode)
        }

        Assert.NotNull(GoogleTakeout.For(photo));
    }
}
