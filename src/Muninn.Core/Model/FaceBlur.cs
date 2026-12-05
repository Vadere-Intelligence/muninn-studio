namespace Muninn.Core.Model;

/// <summary>How a face is hidden.</summary>
public enum FaceBlurStyle
{
    /// <summary>Strong, soft blur.</summary>
    Blur,

    /// <summary>Big square pixels.</summary>
    Pixelate,

    /// <summary>A flat block of the average colour of the face.</summary>
    Block,
}

/// <summary>Which of the people found are hidden.</summary>
public enum FaceBlurScope
{
    /// <summary>Every face.</summary>
    All,

    /// <summary>Only the people in <see cref="FaceBlurSpec.People"/>.</summary>
    Only,

    /// <summary>Everybody but the people in <see cref="FaceBlurSpec.People"/>.</summary>
    Except,
}

/// <summary>A face at one moment: centre and size as fractions of the upright source picture. <see cref="T"/> is in source seconds (0 for a photo).</summary>
/// <param name="Held">The face was not seen at this moment: the position is the tracker's prediction (turned head, hand in front, a missed detection).</param>
public sealed record FaceKey(double T, double X, double Y, double W, double H, bool Held = false);

/// <summary>One face followed through a stretch of video (or the single face of a photo).</summary>
public sealed record FaceTrackData
{
    public string Id { get; init; } = string.Empty;
    public string PersonId { get; init; } = string.Empty;
    public List<FaceKey> Keys { get; init; } = new();

    /// <summary>Added by hand (a region the finder missed) and tracked from there.</summary>
    public bool Manual { get; init; }
}

/// <summary>A person: one or more tracks whose faces look alike (SFace embeddings).</summary>
public sealed record FacePerson
{
    public string Id { get; init; } = string.Empty;

    /// <summary>Number of times a face of this person was actually seen (not predicted).</summary>
    public int Sightings { get; init; }

    /// <summary>Where to cut the thumbnail of the person from: their clearest face.</summary>
    public FaceKey? Best { get; init; }
}

/// <summary>What the face finder knows about a scene: the people and the track of every face. Stored in the project so the render needs no model.</summary>
public sealed record FaceAnalysisData
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;

    /// <summary>First second of the source that was looked at, and how many.</summary>
    public double From { get; init; }
    public double Seconds { get; init; }
    public List<FacePerson> Persons { get; init; } = new();
    public List<FaceTrackData> Tracks { get; init; } = new();
}

/// <summary>
/// «Difuminar caras» on a photo or video scene: hides faces with a tracked blur, pixelation or block. Non-destructive: the renderer applies it
/// in the picture shader (preview and export alike) from the tracks baked into the render plan.
/// </summary>
public sealed record FaceBlurSpec
{
    public bool Enabled { get; init; } = true;
    public FaceBlurStyle Style { get; init; } = FaceBlurStyle.Blur;

    /// <summary>0.1 (light) .. 1 (unrecognisable).</summary>
    public double Strength { get; init; } = 0.8;

    /// <summary>Extra room around the face (hair, chin, a face that moves between two samples): 0 = the face box, 1 = twice as big.</summary>
    public double Margin { get; init; } = 0.3;

    public FaceBlurScope Scope { get; init; } = FaceBlurScope.All;

    /// <summary>Person ids for <see cref="FaceBlurScope.Only"/> / <see cref="FaceBlurScope.Except"/>.</summary>
    public List<string> People { get; init; } = new();

    /// <summary>Tracks the user removed (false alarms).</summary>
    public List<string> Removed { get; init; } = new();

    /// <summary>Regions added by hand; always hidden unless removed.</summary>
    public List<FaceTrackData> Manual { get; init; } = new();

    public FaceAnalysisData? Analysis { get; init; }
}

/// <summary>A moment of a crop window path: where the centre of the crop is, as fractions of the upright source picture. <see cref="T"/> in source seconds.</summary>
public sealed record ReframeKey(double T, double X, double Y);

/// <summary>How a scene is cut when the film has another shape than the scene (a wide video in a vertical film): the crop window follows the subject.</summary>
public sealed record ReframeSpec
{
    public List<ReframeKey> Keys { get; init; } = new();

    /// <summary>What decided the path: <c>faces</c>, <c>motion</c> or <c>centre</c>.</summary>
    public string Source { get; init; } = "faces";
}

/// <summary>What happens when the film has another picture shape than a photo or video.</summary>
public static class ReframeModes
{
    /// <summary>Crop following faces and the subject.</summary>
    public const string Smart = "smart";

    /// <summary>Crop around the centre.</summary>
    public const string Centre = "centre";

    /// <summary>Whole picture over a blurred backdrop (bars).</summary>
    public const string Bands = "bands";

    public static string Normalize(string? mode)
    {
        return mode switch
        {
            Smart => Smart,
            Centre => Centre,
            _ => Bands,
        };
    }
}
