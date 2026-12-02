using Muninn.Core.Model;

namespace Muninn.Core.Tracking;

/// <summary>A face found in one frame of a video: centre and size as fractions of the picture, <see cref="T"/> in seconds after the start of the stretch that was read.</summary>
public sealed record FaceBox(double T, double X, double Y, double W, double H);

/// <summary>One face followed through a stretch of video: its position at every moment it was seen and its typical size.</summary>
public sealed record FaceTrack(IReadOnlyList<FaceBox> Boxes, double W, double H)
{
    public double First => Boxes[0].T;

    public double Last => Boxes[^1].T;

    /// <summary>The positions as the keyframes of a <see cref="TrackSpec"/>.</summary>
    public List<TrackKeyframe> Keyframes()
    {
        return Boxes.Select(b => new TrackKeyframe { T = Math.Round(b.T, 3), X = Math.Clamp(b.X, 0, 1), Y = Math.Clamp(b.Y, 0, 1) }).ToList();
    }
}

/// <summary>Links the faces found frame by frame into one track per person, so a blur can stay on each of them.</summary>
public static class FaceTracks
{
    /// <summary>Longest stretch (seconds) a face may go unseen and still be the same track (a turned head, a hand in front).</summary>
    public const double MaxGap = 0.8;

    /// <summary>A track needs at least this many sightings (a single hit is more likely a false alarm).</summary>
    public const int MinSightings = 2;

    private sealed class Open
    {
        public List<FaceBox> Boxes { get; } = new();

        public FaceBox Last => Boxes[^1];
    }

    /// <summary>
    /// Nearest-neighbour linking: each detection joins the open track whose last position is closest (within about one and a half face heights,
    /// more the longer it went unseen), else it starts a new one. <paramref name="aspect"/> is the picture's width over height, so distances are
    /// measured in the same units on both axes.
    /// </summary>
    public static List<FaceTrack> Link(IReadOnlyList<(double T, IReadOnlyList<FaceBox> Faces)> frames, double aspect)
    {
        var tracks = new List<Open>();
        foreach (var (t, faces) in frames.OrderBy(f => f.T))
        {
            var taken = new HashSet<Open>();
            foreach (var face in faces.OrderByDescending(f => f.W * f.H))
            {
                Open? best = null;
                var bestDistance = double.MaxValue;
                foreach (var track in tracks)
                {
                    var gap = t - track.Last.T;
                    if (taken.Contains(track) || gap > MaxGap)
                    {
                        continue;
                    }

                    var dx = (face.X - track.Last.X) * aspect;
                    var dy = face.Y - track.Last.Y;
                    var distance = Math.Sqrt((dx * dx) + (dy * dy));
                    var reach = Math.Max(face.H, track.Last.H) * 1.5 * (1 + (gap * 1.5));
                    if (distance <= reach && distance < bestDistance)
                    {
                        best = track;
                        bestDistance = distance;
                    }
                }

                if (best is null)
                {
                    best = new Open();
                    tracks.Add(best);
                }

                best.Boxes.Add(face with { T = t });
                taken.Add(best);
            }
        }

        return tracks
            .Where(t => t.Boxes.Count >= MinSightings)
            .Select(t => new FaceTrack(t.Boxes, Median(t.Boxes.Select(b => b.W)), Median(t.Boxes.Select(b => b.H))))
            .OrderBy(t => t.First)
            .ToList();
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        return sorted.Count == 0 ? 0 : sorted[sorted.Count / 2];
    }
}
