using System.Globalization;
using Muninn.Analysis.Captioning;
using Muninn.Analysis.Erase;
using Muninn.Core.Model;
using Xunit;

namespace Muninn.Analysis.Tests;

/// <summary>"Personas" of "Borrar objetos": reading Florence-2's detections, choosing the people, prompting SAM 2 and outlining the masks.</summary>
public sealed class PersonFinderTests
{
    private const int L = FlorenceCaptioner.FirstLocation;

    // fake text tokens for the parser: 10 = "person", 11 = "tree", 12 = "woman"
    private static string Words(IEnumerable<int> ids) => string.Join(' ', ids.Select(i => i switch { 10 => "person", 11 => "tree", 12 => "woman", _ => "?" }));

    [Fact]
    public void ParsesLabelsAndBoxesFromLocationTokens()
    {
        var tokens = new[] { 10, L + 100, L + 200, L + 300, L + 900, 11, L + 0, L + 0, L + 999, L + 500, 2 };
        var found = FlorenceCaptioner.ParseDetections(tokens, Words);
        Assert.Equal(2, found.Count);
        Assert.Equal("person", found[0].Label);
        Assert.Equal(0.1005, found[0].X, 4);
        Assert.Equal(0.2005, found[0].Y, 4);
        Assert.Equal(0.2, found[0].W, 4);
        Assert.Equal(0.7, found[0].H, 4);
        Assert.Equal("tree", found[1].Label);
        Assert.Equal(0.999, found[1].W, 4);
    }

    [Fact]
    public void ALabelFollowedByTwoBoxesNamesBoth()
    {
        // Florence writes "person<4 locs><4 locs>" when two objects share a label
        var tokens = new[] { 10, L + 10, L + 10, L + 20, L + 20, L + 50, L + 50, L + 60, L + 60 };
        var found = FlorenceCaptioner.ParseDetections(tokens, Words);
        Assert.Equal(2, found.Count);
        Assert.All(found, f => Assert.Equal("person", f.Label));
    }

    [Fact]
    public void AnUnfinishedBoxIsDropped()
    {
        var tokens = new[] { 10, L + 10, L + 10, 12, L + 50, L + 50, L + 60, L + 60, 11, L + 1 };
        var found = FlorenceCaptioner.ParseDetections(tokens, Words);
        Assert.Single(found);
        Assert.Equal("woman", found[0].Label);
    }

    [Fact]
    public void SwappedCornersAreOrdered()
    {
        var found = FlorenceCaptioner.ParseDetections(new[] { 10, L + 300, L + 900, L + 100, L + 200 }, Words);
        Assert.True(found[0].W > 0 && found[0].H > 0);
        Assert.Equal(0.1005, found[0].X, 4);
    }

    [Theory]
    [InlineData("person", true)]
    [InlineData("woman", true)]
    [InlineData("little girl", true)]
    [InlineData("Man", true)]
    [InlineData("baby boy", true)]
    [InlineData("people", false)]
    [InlineData("dog", false)]
    [InlineData("human face", false)]
    [InlineData("tree", false)]
    public void KnowsWhichLabelsArePeople(string label, bool person)
    {
        Assert.Equal(person, PersonFinder.IsPerson(label));
    }

    [Fact]
    public void PeopleDropsDuplicatesSpecksAndOtherObjectsAndSortsLeftToRight()
    {
        var objects = new[]
        {
            new DetectedObject("man", 0.7, 0.2, 0.2, 0.75),
            new DetectedObject("person", 0.71, 0.21, 0.19, 0.74), // the same man again
            new DetectedObject("woman", 0.1, 0.25, 0.18, 0.7),
            new DetectedObject("person", 0.5, 0.5, 0.01, 0.02), // a speck
            new DetectedObject("dog", 0.3, 0.6, 0.2, 0.3),
        };
        var people = PersonFinder.People(objects);
        Assert.Equal(2, people.Count);
        Assert.Equal(0.1, people[0].X, 3);
        Assert.Equal(0.7, people[1].X, 3);
    }

    [Fact]
    public void BoxesAreClampedToThePhoto()
    {
        var people = PersonFinder.People(new[] { new DetectedObject("person", -0.1, 0.5, 0.4, 0.7) });
        var b = Assert.Single(people);
        Assert.Equal(0, b.X);
        Assert.Equal(0.3, b.W, 6);
        Assert.Equal(0.5, b.H, 6);
    }

    [Fact]
    public void PromptClicksTheTorsoAndRulesOutNeighboursInsideTheBox()
    {
        var tall = new Rect(0.6, 0.1, 0.3, 0.85);
        var hugged = new Rect(0.75, 0.3, 0.2, 0.6); // torso inside the tall one's box
        var away = new Rect(0.1, 0.2, 0.2, 0.7);
        var prompt = PersonFinder.Prompt(tall, new[] { tall, hugged, away });
        Assert.Equal(tall, prompt.Box);
        Assert.Equal(2, prompt.Points.Count);
        Assert.True(prompt.Points[0].Add);
        Assert.Equal(0.75, prompt.Points[0].X, 6);
        Assert.Equal(0.1 + (0.85 * PersonFinder.TorsoAt), prompt.Points[0].Y, 6);
        Assert.False(prompt.Points[1].Add);
        Assert.Equal(0.85, prompt.Points[1].X, 6);
    }

    [Fact]
    public void ANeighbourWhoseTorsoIsOnOursIsNotRuledOut()
    {
        // a baby held in front of the chest: a "not this" click there would cut a hole in the parent
        var parent = new Rect(0.4, 0.1, 0.2, 0.8);
        var baby = new Rect(0.42, 0.2, 0.16, 0.3);
        var prompt = PersonFinder.Prompt(parent, new[] { parent, baby });
        Assert.Single(prompt.Points);
    }

    [Fact]
    public void ClipKeepsOnlyTheBoxAndItsMargin()
    {
        const int W = 100;
        const int H = 100;
        var mask = Enumerable.Repeat((byte)1, W * H).ToArray();
        PersonFinder.Clip(mask, W, H, new Rect(0.5, 0.2, 0.2, 0.5), margin: 0.1);
        // the box grown by 10%: x 48..72, y 15..75
        Assert.Equal(1, mask[(50 * W) + 49]);
        Assert.Equal(1, mask[(16 * W) + 71]);
        Assert.Equal(0, mask[(50 * W) + 47]);
        Assert.Equal(0, mask[(50 * W) + 73]);
        Assert.Equal(0, mask[(10 * W) + 60]);
        Assert.Equal(0, mask[(80 * W) + 60]);
    }

    [Fact]
    public void AddPeopleUnitesEachPersonClippedToTheirBox()
    {
        const int W = 40;
        const int H = 20;
        var mask = new byte[W * H];
        var a = new PersonPrompt(new Rect(0, 0, 0.25, 1), new List<ErasePoint>());
        var b = new PersonPrompt(new Rect(0.75, 0, 0.25, 1), new List<ErasePoint>());
        // a segmenter that spills over the whole picture: only each box survives
        PersonFinder.AddPeople(mask, W, H, new[] { a, b }, _ => Enumerable.Repeat((byte)1, W * H).ToArray());
        Assert.Equal(1, mask[(10 * W) + 5]);
        Assert.Equal(1, mask[(10 * W) + 35]);
        Assert.Equal(0, mask[(10 * W) + 20]);
    }

    /// <summary>A synthetic "person": head, body and two legs with a gap between them.</summary>
    private static byte[] Figure(int w, int h)
    {
        var m = new byte[w * h];
        void Fill(int x0, int y0, int x1, int y1)
        {
            for (var y = y0; y < y1; y++)
            {
                for (var x = x0; x < x1; x++)
                {
                    m[(y * w) + x] = 1;
                }
            }
        }

        Fill(45, 10, 55, 22); // head
        Fill(38, 22, 62, 60); // body
        Fill(40, 60, 48, 95); // left leg
        Fill(52, 60, 60, 95); // right leg
        return m;
    }

    [Fact]
    public void TraceFollowsTheWholeOutlineDownBothLegs()
    {
        const int W = 100;
        const int H = 100;
        var ring = PersonFinder.Trace(Figure(W, H), W, H);
        Assert.Equal((45, 10), ring[0]);
        Assert.Contains(ring, p => p.Y == 94 && p.X < 48);
        Assert.Contains(ring, p => p.Y == 94 && p.X > 52);
        // the gap between the legs is outside: the outline goes up into it
        Assert.Contains(ring, p => p.X == 48 - 1 && p.Y == 70);
        Assert.Contains(ring, p => p.X == 52 && p.Y == 70);
        // every point of the ring is on the edge of the figure
        var m = Figure(W, H);
        Assert.All(ring, p => Assert.Equal(1, m[(p.Y * W) + p.X]));
    }

    [Fact]
    public void TraceOfALoneCellIsThatCell()
    {
        var m = new byte[9];
        m[4] = 1;
        Assert.Equal(new[] { (1, 1) }, PersonFinder.Trace(m, 3, 3));
    }

    [Fact]
    public void SimplifyKeepsTheCornersOfARectangle()
    {
        var ring = new List<(int X, int Y)>();
        for (var x = 0; x < 10; x++)
        {
            ring.Add((x, 0));
        }

        for (var y = 1; y < 6; y++)
        {
            ring.Add((9, y));
        }

        for (var x = 8; x >= 0; x--)
        {
            ring.Add((x, 5));
        }

        for (var y = 4; y > 0; y--)
        {
            ring.Add((0, y));
        }

        var simple = PersonFinder.Simplify(ring, 0.5);
        Assert.Equal(4, simple.Count);
        Assert.Contains((0, 0), simple);
        Assert.Contains((9, 0), simple);
        Assert.Contains((9, 5), simple);
        Assert.Contains((0, 5), simple);
    }

    [Fact]
    public void OutlineIsAClosedPathInsideThePhoto()
    {
        const int W = 100;
        const int H = 100;
        var path = PersonFinder.Outline(Figure(W, H), W, H);
        Assert.StartsWith("M", path);
        Assert.EndsWith("Z", path);
        var numbers = path.Split(new[] { 'M', 'L', 'Z', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToList();
        Assert.True(numbers.Count >= 16);
        Assert.All(numbers, n => Assert.InRange(n, 0, 1));
        // the figure reaches down to 95% of the picture
        Assert.Contains(numbers, n => n > 0.9);
    }

    [Fact]
    public void OutlineOfABigMaskIsTracedOnASmallGrid()
    {
        const int W = 1000;
        const int H = 1000;
        var m = new byte[W * H];
        for (var y = 100; y < 900; y++)
        {
            for (var x = 300; x < 700; x++)
            {
                m[(y * W) + x] = 1;
            }
        }

        var path = PersonFinder.Outline(m, W, H, maxSide: 100);
        Assert.True(path.Count(c => c == 'L') < 20, path);
    }

    [Fact]
    public void OutlineOfAnEmptyMaskIsEmpty()
    {
        Assert.Equal(string.Empty, PersonFinder.Outline(new byte[400], 20, 20));
    }
}
