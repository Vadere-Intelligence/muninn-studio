using Muninn.Core.Model;

namespace Muninn.Core.Faces;

/// <summary>A face found in one sampled frame: centre and size as fractions of the picture, with its SFace embedding when it could be computed.</summary>
/// <param name="Reliable">The face is big and clear enough for its embedding to tell people apart.</param>
public sealed record FaceDetection(double X, double Y, double W, double H, double Score, float[]? Embedding = null, bool Reliable = true);

/// <summary>The faces found at second <see cref="T"/>.</summary>
public sealed record FaceFrame(double T, IReadOnlyList<FaceDetection> Faces);

/// <summary>Tuning of <see cref="FaceIdentityTracker"/>.</summary>
public sealed record FaceTrackerOptions
{
    /// <summary>Longest time (seconds) a face may go unseen and still be the same track: a turned head, a hand in front, a missed detection. The box is predicted meanwhile.</summary>
    public double MaxGap { get; init; } = 1.2;

    /// <summary>How long (seconds) the box is held after the last sighting of a face that never came back (it fades out, it does not vanish).</summary>
    public double Tail { get; init; } = 0.35;

    /// <summary>A track needs at least this many sightings (a single hit is more likely a false alarm). Photos use 1.</summary>
    public int MinSightings { get; init; } = 2;

    /// <summary>Cosine similarity above which two faces are the same person (SFace: 0.363 is the OpenCV threshold; a little stricter here to avoid merging strangers).</summary>
    public double SamePerson { get; init; } = 0.40;

    /// <summary>Embeddings less alike than this can never be linked into one track, however close the boxes are.</summary>
    public double NeverSame { get; init; } = 0.15;
}

/// <summary>
/// Follows faces through the sampled frames of a video and groups the tracks into people.
/// Every track has a constant-velocity state (an alpha-beta filter): the box is predicted to where it should be now, a detection is matched to the track
/// that predicted it best (distance, overlap and the embedding), and a track whose face is not found keeps moving on its prediction for up to
/// <see cref="FaceTrackerOptions.MaxGap"/> seconds so a blur stays on a face through a brief occlusion without a flicker.
/// </summary>
public static class FaceIdentityTracker
{
    private sealed class Track
    {
        public int Number;
        public double X;
        public double Y;
        public double W;
        public double H;
        public double Vx;
        public double Vy;
        public double LastT;
        public int Sightings;
        public int Misses;
        public float[]? Mean;
        public int MeanCount;
        public List<FaceKey> Keys { get; } = new();
        public bool Closed;
        public FaceKey? Best;
        public double BestScore;

        public double LastSeenT;
    }

    /// <summary>Tracks the faces of <paramref name="frames"/> (in time order). <paramref name="aspect"/> is the picture's width over height, so distances are measured alike on both axes.</summary>
    public static FaceAnalysisData Run(IReadOnlyList<FaceFrame> frames, double aspect, double from, double seconds, FaceTrackerOptions? options = null)
    {
        options ??= new FaceTrackerOptions();
        var tracks = new List<Track>();
        var number = 0;
        foreach (var frame in frames.OrderBy(f => f.T))
        {
            var t = frame.T;
            foreach (var track in tracks.Where(tr => !tr.Closed))
            {
                Predict(track, t);
            }

            var assigned = Associate(tracks.Where(tr => !tr.Closed).ToList(), frame.Faces, aspect, t, options);
            var matchedTracks = new HashSet<Track>();
            for (var i = 0; i < frame.Faces.Count; i++)
            {
                var det = frame.Faces[i];
                if (assigned.TryGetValue(i, out var track))
                {
                    Update(track, det, t);
                    matchedTracks.Add(track);
                }
                else
                {
                    var fresh = new Track { Number = ++number, X = det.X, Y = det.Y, W = det.W, H = det.H, LastT = t, LastSeenT = t };
                    Observe(fresh, det, t);
                    tracks.Add(fresh);
                    matchedTracks.Add(fresh);
                }
            }

            foreach (var track in tracks.Where(tr => !tr.Closed && !matchedTracks.Contains(tr)))
            {
                track.Misses++;
                if (t - track.LastSeenT > options.MaxGap)
                {
                    track.Closed = true;
                    continue;
                }

                // Coasting: the prediction is the best guess; the speed fades so the box does not run away.
                track.Vx *= 0.8;
                track.Vy *= 0.8;
                track.Keys.Add(new FaceKey(Math.Round(t, 3), track.X, track.Y, track.W, track.H, true));
            }
        }

        return Finish(tracks, from, seconds, options);
    }

    private static void Predict(Track track, double t)
    {
        var dt = Math.Max(0, t - track.LastT);
        track.X += track.Vx * dt;
        track.Y += track.Vy * dt;
        track.LastT = t;
    }

    private static Dictionary<int, Track> Associate(List<Track> tracks, IReadOnlyList<FaceDetection> faces, double aspect, double t, FaceTrackerOptions options)
    {
        var candidates = new List<(double Cost, int Face, Track Track)>();
        for (var i = 0; i < faces.Count; i++)
        {
            var det = faces[i];
            foreach (var track in tracks)
            {
                var gap = t - track.LastSeenT;
                var size = Math.Max(Math.Max(det.H, track.H), 1e-3);
                var dx = (det.X - track.X) * aspect;
                var dy = det.Y - track.Y;
                var distance = Math.Sqrt((dx * dx) + (dy * dy)) / size;
                var reach = 1.3 + (gap * 2.5);
                if (distance > reach)
                {
                    continue;
                }

                var overlap = Iou(det, track, aspect);
                var identity = 0.35;
                if (det.Reliable && track.Mean is not null && det.Embedding is not null)
                {
                    var sim = Cosine(det.Embedding, track.Mean);
                    if (sim < options.NeverSame)
                    {
                        continue;
                    }

                    identity = 1 - Math.Clamp(sim / 0.8, 0, 1);
                }

                var cost = (0.45 * (distance / reach)) + (0.2 * (1 - overlap)) + (0.35 * identity);
                candidates.Add((cost, i, track));
            }
        }

        var result = new Dictionary<int, Track>();
        var used = new HashSet<Track>();
        foreach (var (_, face, track) in candidates.OrderBy(c => c.Cost))
        {
            if (result.ContainsKey(face) || used.Contains(track))
            {
                continue;
            }

            result[face] = track;
            used.Add(track);
        }

        return result;
    }

    private static void Update(Track track, FaceDetection det, double t)
    {
        const double alpha = 0.75;
        const double beta = 0.45;
        var dt = Math.Max(1e-3, t - track.LastSeenT);
        var residualX = det.X - track.X;
        var residualY = det.Y - track.Y;
        track.X += alpha * residualX;
        track.Y += alpha * residualY;
        track.Vx = Math.Clamp(track.Vx + (beta * residualX / dt), -2, 2);
        track.Vy = Math.Clamp(track.Vy + (beta * residualY / dt), -2, 2);
        track.W += 0.5 * (det.W - track.W);
        track.H += 0.5 * (det.H - track.H);
        Observe(track, det, t);
    }

    private static void Observe(Track track, FaceDetection det, double t)
    {
        track.Sightings++;
        track.Misses = 0;
        track.LastSeenT = t;
        track.LastT = t;
        track.Keys.Add(new FaceKey(Math.Round(t, 3), track.X, track.Y, track.W, track.H));
        if (det.Reliable && det.Embedding is { } e)
        {
            if (track.Mean is null)
            {
                track.Mean = (float[])e.Clone();
                track.MeanCount = 1;
            }
            else
            {
                var n = track.MeanCount;
                for (var i = 0; i < track.Mean.Length && i < e.Length; i++)
                {
                    track.Mean[i] = ((track.Mean[i] * n) + e[i]) / (n + 1);
                }

                track.MeanCount = Math.Min(n + 1, 30);
            }
        }

        // The clearest face of the track: big, confident, well inside the picture.
        var inside = det.X > 0.03 && det.X < 0.97 && det.Y > 0.03 && det.Y < 0.97 ? 1.0 : 0.5;
        var quality = det.Score * det.W * det.H * inside;
        if (quality > track.BestScore)
        {
            track.BestScore = quality;
            track.Best = new FaceKey(Math.Round(t, 3), det.X, det.Y, det.W, det.H);
        }
    }

    private static FaceAnalysisData Finish(List<Track> tracks, double from, double seconds, FaceTrackerOptions options)
    {
        var kept = new List<Track>();
        foreach (var track in tracks.Where(t => t.Sightings >= options.MinSightings).OrderBy(t => t.Keys[0].T))
        {
            // A track that ended unseen keeps only a short tail of its prediction.
            var lastSeen = track.LastSeenT;
            track.Keys.RemoveAll(k => k.Held && k.T > lastSeen + options.Tail);
            kept.Add(track);
        }

        // People: tracks with alike faces that never overlap in time are one person.
        var group = new int[kept.Count];
        for (var i = 0; i < kept.Count; i++)
        {
            group[i] = i;
        }

        int Find(int i)
        {
            while (group[i] != i)
            {
                group[i] = group[group[i]];
                i = group[i];
            }

            return i;
        }

        var pairs = new List<(double Sim, int A, int B)>();
        for (var a = 0; a < kept.Count; a++)
        {
            for (var b = a + 1; b < kept.Count; b++)
            {
                if (kept[a].Mean is { } ma && kept[b].Mean is { } mb)
                {
                    var sim = Cosine(ma, mb);
                    if (sim >= options.SamePerson)
                    {
                        pairs.Add((sim, a, b));
                    }
                }
            }
        }

        foreach (var (_, a, b) in pairs.OrderByDescending(p => p.Sim))
        {
            var ra = Find(a);
            var rb = Find(b);
            if (ra == rb)
            {
                continue;
            }

            var clash = false;
            for (var i = 0; i < kept.Count && !clash; i++)
            {
                if (Find(i) != ra)
                {
                    continue;
                }

                for (var j = 0; j < kept.Count && !clash; j++)
                {
                    clash = Find(j) == rb && Overlaps(kept[i], kept[j]);
                }
            }

            if (!clash)
            {
                group[rb] = ra;
            }
        }

        var members = Enumerable.Range(0, kept.Count).GroupBy(Find)
            .Select(g => g.Select(i => kept[i]).ToList())
            .OrderByDescending(g => g.Sum(t => t.Sightings))
            .ToList();
        var persons = new List<FacePerson>();
        var data = new List<FaceTrackData>();
        var personIdOf = new Dictionary<Track, string>();
        for (var p = 0; p < members.Count; p++)
        {
            var id = $"p{p + 1}";
            var best = members[p].OrderByDescending(t => t.BestScore).First().Best;
            persons.Add(new FacePerson { Id = id, Sightings = members[p].Sum(t => t.Sightings), Best = best });
            foreach (var t in members[p])
            {
                personIdOf[t] = id;
            }
        }

        var n = 0;
        foreach (var track in kept)
        {
            data.Add(new FaceTrackData { Id = $"t{++n}", PersonId = personIdOf[track], Keys = track.Keys.Select(Rounded).ToList() });
        }

        return new FaceAnalysisData { From = from, Seconds = seconds, Persons = persons, Tracks = data };
    }

    private static FaceKey Rounded(FaceKey k)
    {
        return k with { X = Math.Round(k.X, 4), Y = Math.Round(k.Y, 4), W = Math.Round(k.W, 4), H = Math.Round(k.H, 4) };
    }

    private static bool Overlaps(Track a, Track b)
    {
        return a.Keys[0].T <= b.Keys[^1].T && b.Keys[0].T <= a.Keys[^1].T;
    }

    private static double Iou(FaceDetection det, Track track, double aspect)
    {
        double Overlap(double c1, double s1, double c2, double s2)
        {
            return Math.Max(0, Math.Min(c1 + (s1 / 2), c2 + (s2 / 2)) - Math.Max(c1 - (s1 / 2), c2 - (s2 / 2)));
        }

        var ow = Overlap(det.X, det.W, track.X, track.W);
        var oh = Overlap(det.Y, det.H, track.Y, track.H);
        var inter = ow * oh;
        var union = (det.W * det.H) + (track.W * track.H) - inter;
        _ = aspect;
        return union <= 1e-9 ? 0 : inter / union;
    }

    /// <summary>Cosine similarity of two embeddings (0 when either is empty).</summary>
    public static double Cosine(float[] a, float[] b)
    {
        double dot = 0;
        double na = 0;
        double nb = 0;
        var n = Math.Min(a.Length, b.Length);
        for (var i = 0; i < n; i++)
        {
            dot += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }

        return na <= 1e-12 || nb <= 1e-12 ? 0 : dot / Math.Sqrt(na * nb);
    }
}
