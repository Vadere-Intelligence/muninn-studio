using Muninn.Analysis.Faces;
using Muninn.Core.Library;

namespace Muninn.Analysis.Library;

/// <summary>
/// People of the library. A person is a centroid (the mean, re-normalised, of the SFace embeddings of their faces). A new face joins the
/// closest centroid when it is similar enough, so once a face cluster has a name every later photo of that person is recognised without asking
/// again. Faces that match nobody are clustered among themselves; a cluster seen in at least two photos becomes a new, unnamed person.
/// </summary>
public static class PeopleMatcher
{
    /// <summary>Cosine similarity a face needs against a centroid to be taken for that person (SFace: same person is typically above 0.5).</summary>
    public const double MatchSimilarity = 0.45;

    /// <summary>Cosine similarity for two faces to be the same new person.</summary>
    public const double ClusterSimilarity = 0.45;

    /// <summary>The most unassigned faces clustered in one go (the clustering is quadratic).</summary>
    public const int ClusterCap = 6000;

    public static double Dot(float[] a, float[] b)
    {
        if (a.Length != b.Length)
        {
            return -1;
        }

        double d = 0;
        for (var k = 0; k < a.Length; k++)
        {
            d += a[k] * b[k];
        }

        return d;
    }

    /// <summary>Gives every unassigned face to the closest known person above the threshold. Returns how many faces were recognised.</summary>
    public static int MatchKnown(LibraryStore store)
    {
        var centroids = store.Centroids();
        if (centroids.Count == 0)
        {
            return 0;
        }

        var faces = store.UnassignedFaces();
        var byPerson = new Dictionary<long, List<FaceRow>>();
        foreach (var face in faces)
        {
            CentroidRow? best = null;
            var bestSim = MatchSimilarity;
            foreach (var c in centroids)
            {
                var s = Dot(face.Embedding, c.Centroid);
                if (s >= bestSim)
                {
                    bestSim = s;
                    best = c;
                }
            }

            if (best is not null)
            {
                if (!byPerson.TryGetValue(best.Id, out var list))
                {
                    byPerson[best.Id] = list = new List<FaceRow>();
                }

                list.Add(face);
            }
        }

        foreach (var (personId, list) in byPerson)
        {
            var c = centroids.First(x => x.Id == personId);
            var sum = c.Centroid.Select(v => v * c.Count).ToArray();
            foreach (var f in list)
            {
                for (var k = 0; k < sum.Length; k++)
                {
                    sum[k] += f.Embedding[k];
                }
            }

            store.AssignFaces(personId, list.Select(f => f.Id).ToList(), LibraryStore.Normalise(sum), c.Count + list.Count);
        }

        return byPerson.Sum(p => p.Value.Count);
    }

    /// <summary>Clusters the faces nobody claimed. Returns the number of new people.</summary>
    public static int ClusterNew(LibraryStore store)
    {
        var faces = store.UnassignedFaces(ClusterCap);
        if (faces.Count < 2)
        {
            return 0;
        }

        var labels = FaceClustering.Cluster(faces.Select(f => f.Embedding).ToList(), ClusterSimilarity);
        var created = 0;
        foreach (var group in labels.Zip(faces, (label, face) => (label, face)).GroupBy(x => x.label))
        {
            var members = group.Select(x => x.face).ToList();
            // a person is a face that shows in at least two photos
            if (members.Select(m => m.ItemId).Distinct().Count() < 2)
            {
                continue;
            }

            var sum = new float[members[0].Embedding.Length];
            foreach (var m in members)
            {
                for (var k = 0; k < sum.Length; k++)
                {
                    sum[k] += m.Embedding[k];
                }
            }

            store.AssignFaces(null, members.Select(m => m.Id).ToList(), LibraryStore.Normalise(sum), members.Count);
            created++;
        }

        return created;
    }
}
