using System.Diagnostics;
using Muninn.Core.Localization;
using Muninn.Core.Platforms;

namespace Muninn.Disc.Tests;

/// <summary>What is said of a finished disc is what was really checked: a check that did not run is never taken for a good disc.</summary>
public sealed class DiscVerificationTests
{
    private static readonly IReadOnlyList<DvdVerifier.Step> Plan = new[]
    {
        new DvdVerifier.Step(new List<string> { "ok" }, "title 1 chapter 1"),
        new DvdVerifier.Step(new List<string> { "down", "ok" }, "menu button 1"),
    };

    private const string Good = """{"titles": 1, "chapters": [3], "outcomes": [{"keys": ["ok"], "outcome": "title 1 chapter 1"}, {"keys": ["down", "ok"], "outcome": "menu button 2"}]}""";

    private static List<string>? Read(string output)
    {
        return DvdVerifier.Read(output, Plan, 1, _ => { });
    }

    [Fact]
    public void NoticesOfLibdvdnavAroundTheResultDoNotLoseTheCheck()
    {
        Assert.Empty(Read("MUNINN_JSON " + Good + "\n")!);
        // as it really came out: the library's text has no line end, before or after
        Assert.Empty(Read("libdvdread: Encrypted DVD support unavailable.MUNINN_JSON " + Good + "libdvdnav: DVD Title: VERANO2026\nlibdvdnav: DVD Serial Number: 6B317B63\n")!);
    }

    [Fact]
    public void AResultThatIsNotWholeIsNoResult()
    {
        Assert.Null(Read("libdvdnav: DVD Title: VERANO\n"));
        Assert.Null(Read("MUNINN_JSON " + Good[..60]));
        Assert.Null(Read("""MUNINN_JSON {"titles": 1, "chapters": [3], "outcomes": []}"""));
        Assert.Null(Read("""MUNINN_JSON {"chapters": [3]}"""));
    }

    [Fact]
    public void ThePersonIsToldWhatIsMissingOnlyWhereItCanBeInstalled()
    {
        Assert.Contains("libdvdnav", DvdVerifier.NotWalkedWarning(OsKind.Linux));
        Assert.Contains("libdvdnav", DvdVerifier.NotWalkedWarning(OsKind.MacOS));
        Assert.Null(DvdVerifier.NotWalkedWarning(OsKind.Windows));
    }

    [Fact]
    public void AButtonThatLeadsElsewhereIsAProblem()
    {
        var problems = Read("MUNINN_JSON " + Good.Replace("title 1 chapter 1", "title 1 chapter 2", StringComparison.Ordinal))!;
        Assert.Contains("title 1 chapter 2", Assert.Single(problems), StringComparison.Ordinal);
    }

    /// <summary>The disc is made already: a check that cannot run says why and stops nothing, and only the image that libdvdnav refuses is a fault of the disc.</summary>
    [Theory]
    [InlineData(null, 0, null)]
    [InlineData("echo 'OSError: libdvdnav.so.4: cannot open shared object file' >&2; exit 1", 0, "libdvdnav.so.4")]
    [InlineData("exit 3", 0, "exit code 3")]
    [InlineData("echo nothing", 0, "no result")]
    [InlineData("echo 'MUNINN_CANNOT_OPEN x.iso' >&2; exit 1", 1, null)]
    [InlineData("echo 'MUNINN_JSON " + Good + "'", 0, null)]
    public async Task WhatStopsTheCheckOfADvdIsToldAndIsNotAFaultOfTheDisc(string? script, int problems, string? reason)
    {
        if (OperatingSystem.IsWindows())
        {
            return; // the stand-in for Python is a shell script
        }

        var python = Path.Combine(Path.GetTempPath(), "muninn-python-" + Guid.NewGuid().ToString("N"));
        try
        {
            if (script is not null)
            {
                // written by another process: a program that is open for writing does not start, and one that another test starts meanwhile would keep it open
                using var writer = Process.Start("/bin/sh", new[] { "-c", "printf '%s\\n' '#!/bin/sh' \"$1\" > \"$0\" && chmod 700 \"$0\"", python, script });
                await writer.WaitForExitAsync();
                Assert.Equal(0, writer.ExitCode);
            }

            var outcome = await DvdVerifier.RunAsync(python, "x.iso", Plan, 1, _ => { }, CancellationToken.None);

            Assert.Equal(problems, outcome.Problems.Count);
            Assert.Equal(script is null || reason is not null, outcome.NotRun is not null);
            Assert.Contains(reason ?? string.Empty, outcome.NotRun ?? string.Empty, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(python);
        }
    }

    /// <summary>The script itself: what the C library writes to the standard output does not reach the output of the result (a stand-in library, so libdvdnav is not needed).</summary>
    [Fact]
    public async Task TheScriptKeepsTheLibraryOffTheResultLine()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var script = Path.Combine(Muninn.Core.Pipeline.RendererLocator.FindRepoRoot(), "bluray", "dvd_click.py");
        var head = File.ReadAllText(script).Split("LIB = ")[0];
        var info = new ProcessStartInfo("python3") { RedirectStandardOutput = true, RedirectStandardError = true };
        info.ArgumentList.Add("-c");
        info.ArgumentList.Add(head + "libc = ctypes.CDLL(None)\nlibc.printf(b'libdvdnav: noise')\nprint('MUNINN_JSON {}', file=RESULT, flush=True)\nlibc.printf(b'more noise')\n");
        using var process = Process.Start(info)!;
        var error = process.StandardError.ReadToEndAsync();
        Assert.Equal("MUNINN_JSON {}\n", await process.StandardOutput.ReadToEndAsync());
        Assert.Contains("libdvdnav: noise", await error, StringComparison.Ordinal);
    }

    /// <summary>A Python alone does not walk the menus of a DVD: it is told before the hours that making it takes.</summary>
    [Fact]
    public async Task ThatADvdCanBeCheckedIsKnownBeforehand()
    {
        if (!OperatingSystem.IsLinux() || Muninn.Core.Platforms.ToolLocator.Find("python3") is null)
        {
            return;
        }

        using var process = Process.Start(new ProcessStartInfo("python3", new[] { "-c", "import ctypes; ctypes.CDLL('libdvdnav.so.4')" }) { RedirectStandardError = true })!;
        await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();

        Assert.Equal(process.ExitCode == 0, await DvdVerifier.CanRunAsync(CancellationToken.None));
    }

    private static DiscResult Result(bool walked, LatePictures? late = null, params string[] problems)
    {
        return new DiscResult("/d.iso", 1, new List<DiscFilm>(), null, null, new List<ClickResult>(), problems, new DiscTimings(0, 0, 0, 0, 0, 0), MenusWalked: walked, Late: late);
    }

    [Fact]
    public void VerifiedSaysYesOnlyWhenTheMenusWereWalkedAndNothingWasFound()
    {
        var late = new LatePictures(54, 72, 2.18, 48);
        Assert.Equal("yes", Result(true).Verified);
        Assert.Equal("partial", Result(true, late).Verified);
        Assert.Equal("not-checked", Result(false).Verified);
        Assert.Equal("not-checked", Result(false, late).Verified);
        Assert.Equal("no", Result(true, null, "a button is dead").Verified);
        Assert.Equal("no", Result(false, null, "the image cannot be opened").Verified);
        Assert.Equal("partial", (Result(false) with { StreamChecked = true }).Verified);
    }

    /// <summary>The lines are what tsMuxeR 4.0.0 wrote for noise of 97 Mbit/s and for one big picture, muxed as the films are.</summary>
    [Fact]
    public void PicturesThatThePlayerGetsLateAreToldToThePerson()
    {
        const string Ending = " late. The video's peaks are above the cap, so a player may stutter or freeze there. Re-encode the video with its peak bitrate capped below the cap, or raise the cap.";
        var disc = LatePictures.Parse("   Warning: with --maxbitrate=48000, 54 of 72 video pictures arrive after they are due, up to 2.18 s" + Ending);
        var menu = LatePictures.Parse("Warning: with --maxbitrate=48000, 1 of 1 video pictures arrive after they are due, up to 470 ms" + Ending);

        Assert.Equal(new LatePictures(54, 72, 2.18, 48), disc);
        Assert.Equal(new LatePictures(1, 1, 0.47, 48), menu);
        Assert.Null(LatePictures.Parse("  Mux successful complete"));
        Assert.Equal(disc, LatePictures.Worse(LatePictures.Worse(LatePictures.Worse(null, menu), disc), null));
        Assert.Contains("2.2 s", Loc.For("en", "disc.readRate.late", ("limit", 48.0), ("seconds", 2.2)), StringComparison.Ordinal);
    }
}
