using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Muninn.Core.Media;
using Muninn.Core.Model;

namespace Muninn.Server.Mcp;

/// <summary>What a text of a project is.</summary>
internal enum ProjectText
{
    /// <summary>Muninn opens the file it names.</summary>
    File,

    /// <summary>A file, or something Muninn draws itself (<c>sticker:heart</c>).</summary>
    FileOrDrawn,

    /// <summary>A title, a colour, an identifier, a known word: never used to find a file.</summary>
    Text,
}

/// <summary>
/// The files a project names. A project is text that anybody can write, so every text in its model is classified here: one that is not (a field added later)
/// keeps the films that use it from being opened for the agent, and a test fails until somebody says what it is.
/// </summary>
internal static class ProjectFiles
{
    private static readonly Regex Drawn = new("^((sticker|particles):[A-Za-z0-9_-]+|blur:(soft|mosaic))$", RegexOptions.Compiled);

    /// <summary>Before adding a <see cref="ProjectText.Text"/>, see that nothing builds a path, an address or a filter of ffmpeg with it.</summary>
    private static readonly (Type Type, ProjectText Is, string[] Properties)[] Known =
    {
        (typeof(Project), ProjectText.Text, new[] { nameof(Project.Name), nameof(Project.Style), nameof(Project.Reframe) }),
        (typeof(Film), ProjectText.Text, new[] { nameof(Film.Id), nameof(Film.Name), nameof(Film.Style), nameof(Film.Theme), nameof(Film.MotionPhotos) }),
        (typeof(Clip), ProjectText.File, new[] { nameof(Clip.Source) }),
        (typeof(Clip), ProjectText.Text, new[] { nameof(Clip.Id), nameof(Clip.Retouches), nameof(Clip.Panorama), nameof(Clip.Why) }),
        (typeof(Look), ProjectText.File, new[] { nameof(Look.Lut) }),
        (typeof(Look), ProjectText.Text, new[] { nameof(Look.Preset), nameof(Look.Leak), nameof(Look.Fx), nameof(Look.Upscale), nameof(Look.Restore), nameof(Look.ArtStyle) }),
        (typeof(LocalMask), ProjectText.Text, new[] { nameof(LocalMask.Id), nameof(LocalMask.Kind) }),
        (typeof(MaskRaster), ProjectText.Text, new[] { nameof(MaskRaster.Data) }),
        (typeof(LookFrame), ProjectText.Text, new[] { nameof(LookFrame.Style), nameof(LookFrame.Color) }),
        (typeof(EraseOp), ProjectText.Text, new[] { nameof(EraseOp.Id), nameof(EraseOp.Mask), nameof(EraseOp.Quality) }),
        (typeof(SpotOp), ProjectText.Text, new[] { nameof(SpotOp.Id), nameof(SpotOp.Kind) }),
        (typeof(Transition), ProjectText.Text, new[] { nameof(Transition.Name), nameof(Transition.Params) }),
        (typeof(VideoEraseOp), ProjectText.Text, new[] { nameof(VideoEraseOp.Id) }),
        (typeof(VideoEraseKey), ProjectText.Text, new[] { nameof(VideoEraseKey.Mask) }),
        (typeof(ChapterMark), ProjectText.Text, new[] { nameof(ChapterMark.Title) }),
        (typeof(FaceBlurSpec), ProjectText.Text, new[] { nameof(FaceBlurSpec.People), nameof(FaceBlurSpec.Removed) }),
        (typeof(FaceTrackData), ProjectText.Text, new[] { nameof(FaceTrackData.Id), nameof(FaceTrackData.PersonId) }),
        (typeof(FacePerson), ProjectText.Text, new[] { nameof(FacePerson.Id) }),
        (typeof(ReframeSpec), ProjectText.Text, new[] { nameof(ReframeSpec.Source) }),
        (typeof(MiniMapSpec), ProjectText.Text, new[] { nameof(MiniMapSpec.Corner) }),
        (typeof(MapStop), ProjectText.Text, new[] { nameof(MapStop.Id), nameof(MapStop.Label) }),
        (typeof(MapSpec), ProjectText.Text, new[] { nameof(MapSpec.Style), nameof(MapSpec.Transport), nameof(MapSpec.Title), nameof(MapSpec.Color), nameof(MapSpec.Vehicles) }),
        (typeof(CollageSpec), ProjectText.Text, new[] { nameof(CollageSpec.Template), nameof(CollageSpec.Background), nameof(CollageSpec.Entrance) }),
        (typeof(CollageCell), ProjectText.File, new[] { nameof(CollageCell.Source) }),
        (typeof(PairSpec), ProjectText.File, new[] { nameof(PairSpec.Source) }),
        (typeof(PairSpec), ProjectText.Text, new[] { nameof(PairSpec.Retouches), nameof(PairSpec.Why) }),
        (typeof(ClipPlace), ProjectText.Text, new[] { nameof(ClipPlace.Name), nameof(ClipPlace.Region), nameof(ClipPlace.Country) }),
        (typeof(MotionSpec), ProjectText.File, new[] { nameof(MotionSpec.Companion), nameof(MotionSpec.Video) }),
        (typeof(MotionSpec), ProjectText.Text, new[] { nameof(MotionSpec.Kind), nameof(MotionSpec.Hash), nameof(MotionSpec.Mode) }),
        (typeof(Depth3dSpec), ProjectText.Text, new[] { nameof(Depth3dSpec.Motion) }),
        (typeof(AudioTrack), ProjectText.Text, new[] { nameof(AudioTrack.Id), nameof(AudioTrack.Enhance) }),
        (typeof(Song), ProjectText.File, new[] { nameof(Song.File) }),
        (typeof(Song), ProjectText.Text, new[] { nameof(Song.Title), nameof(Song.Artist), nameof(Song.LibraryId), nameof(Song.Credit) }),
        // saving a film looks at every file it names, also at the songs it was last timed to
        (typeof(TimedSong), ProjectText.File, new[] { nameof(TimedSong.File) }),
        (typeof(SceneHook), ProjectText.Text, new[] { nameof(SceneHook.To) }),
        (typeof(TimedScene), ProjectText.Text, new[] { nameof(TimedScene.Id) }),
        (typeof(AudioClip), ProjectText.File, new[] { nameof(AudioClip.File) }),
        (typeof(AudioClip), ProjectText.Text, new[] { nameof(AudioClip.Id), nameof(AudioClip.Label), nameof(AudioClip.Text), nameof(AudioClip.Voice), nameof(AudioClip.Enhance), nameof(AudioClip.LibraryId), nameof(AudioClip.Credit) }),
        (typeof(SubtitleTrack), ProjectText.Text, new[] { nameof(SubtitleTrack.Language) }),
        (typeof(SubtitleStyle), ProjectText.Text, new[] { nameof(SubtitleStyle.Position), nameof(SubtitleStyle.Preset) }),
        (typeof(SubtitleCue), ProjectText.Text, new[] { nameof(SubtitleCue.Id), nameof(SubtitleCue.Text) }),
        (typeof(SubtitleWord), ProjectText.Text, new[] { nameof(SubtitleWord.Text) }),
        (typeof(Chapter), ProjectText.File, new[] { nameof(Chapter.Song) }),
        (typeof(Chapter), ProjectText.Text, new[] { nameof(Chapter.Title) }),
        (typeof(TextOverlay), ProjectText.Text, new[] { nameof(TextOverlay.Text) }),
        (typeof(Timing), ProjectText.Text, new[] { nameof(Timing.FitScope), nameof(Timing.FitStamp), nameof(Timing.FitSettings) }),
        (typeof(TextItem), ProjectText.Text, new[] { nameof(TextItem.Id), nameof(TextItem.Text), nameof(TextItem.ClipId), nameof(TextItem.Font), nameof(TextItem.Color), nameof(TextItem.OutlineColor), nameof(TextItem.BoxColor), nameof(TextItem.BarColor), nameof(TextItem.Template), nameof(TextItem.Auto) }),
        (typeof(TextSecondary), ProjectText.Text, new[] { nameof(TextSecondary.Color), nameof(TextSecondary.Font) }),
        (typeof(TextHighlight), ProjectText.Text, new[] { nameof(TextHighlight.Color) }),
        (typeof(TextAnimation), ProjectText.Text, new[] { nameof(TextAnimation.In), nameof(TextAnimation.Out), nameof(TextAnimation.Emphasis) }),
        (typeof(TrackSpec), ProjectText.Text, new[] { nameof(TrackSpec.ClipId) }),
        (typeof(AutoTextSettings), ProjectText.Text, new[] { nameof(AutoTextSettings.CaptionTemplate) }),
        (typeof(CreditsSettings), ProjectText.Text, new[] { nameof(CreditsSettings.Template), nameof(CreditsSettings.Closing), nameof(CreditsSettings.Lines) }),
        (typeof(OverlayItem), ProjectText.FileOrDrawn, new[] { nameof(OverlayItem.Source) }),
        (typeof(OverlayItem), ProjectText.Text, new[] { nameof(OverlayItem.Id), nameof(OverlayItem.ClipId), nameof(OverlayItem.Fit), nameof(OverlayItem.BorderColor), nameof(OverlayItem.AudioTrack), nameof(OverlayItem.Role) }),
        (typeof(ParticleSpec), ProjectText.Text, new[] { nameof(ParticleSpec.Style), nameof(ParticleSpec.Color) }),
        (typeof(OverlayMask), ProjectText.Text, new[] { nameof(OverlayMask.Shape) }),
        (typeof(OverlayKey), ProjectText.Text, new[] { nameof(OverlayKey.Mode), nameof(OverlayKey.Color) }),
        (typeof(OverlayAnimation), ProjectText.Text, new[] { nameof(OverlayAnimation.In), nameof(OverlayAnimation.Out), nameof(OverlayAnimation.Emphasis) }),
        (typeof(MapSettings), ProjectText.Text, new[] { nameof(MapSettings.Mode), nameof(MapSettings.Style), nameof(MapSettings.Transport), nameof(MapSettings.Color) }),
        (typeof(Intro), ProjectText.File, new[] { nameof(Intro.Backdrop) }),
        (typeof(Intro), ProjectText.Text, new[] { nameof(Intro.Place), nameof(Intro.Date), nameof(Intro.Style) }),
        (typeof(ExcludedMedia), ProjectText.File, new[] { nameof(ExcludedMedia.Source) }),
        (typeof(ExcludedMedia), ProjectText.Text, new[] { nameof(ExcludedMedia.Reasons) }),
        (typeof(DeviceClock), ProjectText.Text, new[] { nameof(DeviceClock.Key), nameof(DeviceClock.Name), nameof(DeviceClock.Origin) }),
        (typeof(DeviceFile), ProjectText.File, new[] { nameof(DeviceFile.Path) }),
        (typeof(DeviceFile), ProjectText.Text, new[] { nameof(DeviceFile.Key) }),
    };

    private static readonly Dictionary<(Type, string), ProjectText> Classified = Known.SelectMany(k => k.Properties.Select(p => (Key: (k.Type, p), k.Is))).ToDictionary(k => k.Key, k => k.Is);

    private static readonly ConcurrentDictionary<Type, IReadOnlyList<PropertyInfo>> Properties = new();

    /// <summary>Every file the project names, as it is written there.</summary>
    public static IReadOnlyList<string> Of(Project project)
    {
        var files = new List<string>();
        Walk(project, files);
        return files.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>The texts of the model nobody has classified, and what is classified and is no longer there.</summary>
    internal static IReadOnlyList<string> Unclassified()
    {
        var found = new HashSet<(Type, string)>();
        var seen = new HashSet<Type>();
        void Visit(Type type)
        {
            if (!seen.Add(type))
            {
                return;
            }

            foreach (var property in PropertiesOf(type))
            {
                foreach (var leaf in Leaves(property.PropertyType))
                {
                    if (IsText(leaf))
                    {
                        found.Add((type, property.Name));
                    }
                    else if (!IsPlain(leaf))
                    {
                        Visit(leaf);
                    }
                }
            }
        }

        Visit(typeof(Project));
        found.SymmetricExceptWith(Classified.Keys);
        return found.Select(Name).ToList();
    }

    private static void Walk(object value, List<string> files)
    {
        var type = value.GetType();
        foreach (var property in PropertiesOf(type))
        {
            Read(type, property, property.GetValue(value), files);
        }
    }

    private static void Read(Type type, PropertyInfo property, object? value, List<string> files)
    {
        switch (value)
        {
            case null or "":
                break;
            case string text:
                Take(type, property, text, files);
                break;
            case JsonElement or JsonNode or Uri:
                Take(type, property, null, files);
                break;
            case IDictionary pairs:
                Read(type, property, pairs.Keys, files);
                Read(type, property, pairs.Values, files);
                break;
            case IEnumerable many:
                foreach (var item in many)
                {
                    Read(type, property, item, files);
                }

                break;
            default:
                if (!IsPlain(value.GetType()))
                {
                    Walk(value, files);
                }

                break;
        }
    }

    private static void Take(Type type, PropertyInfo property, string? text, List<string> files)
    {
        if (!Classified.TryGetValue((type, property.Name), out var kind))
        {
            throw AgentException.Say("film-unknown-text", ("name", Name((type, property.Name))));
        }

        if (text is not null && (kind == ProjectText.File || (kind == ProjectText.FileOrDrawn && !Drawn.IsMatch(text))))
        {
            files.Add(text);
        }
    }

    private static IReadOnlyList<PropertyInfo> PropertiesOf(Type type)
    {
        // one that cannot be set is worked out from the others, and numbers name nothing
        return Properties.GetOrAdd(type, t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite && p.GetIndexParameters().Length == 0 && p.GetCustomAttribute<JsonIgnoreAttribute>() is null && !Leaves(p.PropertyType).All(IsPlain)).ToList());
    }

    private static IEnumerable<Type> Leaves(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type.IsArray ? Leaves(type.GetElementType()!) : type.IsGenericType ? type.GetGenericArguments().SelectMany(Leaves) : new[] { type };
    }

    private static bool IsText(Type type)
    {
        return type == typeof(string) || type == typeof(object) || type == typeof(Uri) || type == typeof(JsonElement) || typeof(JsonNode).IsAssignableFrom(type);
    }

    private static bool IsPlain(Type type)
    {
        return type.IsPrimitive || type.IsEnum || type == typeof(decimal) || type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(DateOnly) || type == typeof(TimeSpan) || type == typeof(Guid);
    }

    private static string Name((Type Type, string Property) text)
    {
        return $"{text.Type.Name}.{text.Property}";
    }
}
