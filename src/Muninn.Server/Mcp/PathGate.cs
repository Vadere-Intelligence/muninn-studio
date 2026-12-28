using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Muninn.Core.Audio;
using Muninn.Core.Media;
using Muninn.Core.Model;
using Muninn.Core.Platforms;

namespace Muninn.Server.Mcp;

/// <summary>What a path given by the agent is for: it decides which rule of <see cref="PathGate"/> it goes through.</summary>
public enum PathRole
{
    /// <summary>An existing folder the person allowed.</summary>
    InputFolder,

    /// <summary>A song in an allowed folder.</summary>
    Song,

    /// <summary>A photo or a video in an allowed folder.</summary>
    Picture,

    /// <summary>A file of another kind in an allowed folder, with the ending given.</summary>
    InputFile,

    /// <summary>A photo in an allowed folder.</summary>
    Photo,

    /// <summary>A video in an allowed folder.</summary>
    Video,

    /// <summary>A photo, a video or a sound in an allowed folder.</summary>
    Media,

    /// <summary>The image of a disc, in an allowed folder or in the output folder.</summary>
    DiscImage,

    /// <summary>A film: its handle, or a project file in an allowed folder or in the output folder.</summary>
    Film,

    /// <summary>A file that does not exist yet, in the output folder.</summary>
    NewFile,

    /// <summary>The same, when the ending depends on what is asked for: the action adds it and takes the name through <see cref="PathGate.NewFile"/>.</summary>
    NewName,

    /// <summary>A folder of the output folder, that exists or not: what goes in it is checked file by file.</summary>
    NewFolder,

    /// <summary>A file in the output folder that may be there already. When it is, the action has to be one that says it overwrites.</summary>
    OutputFile,
}

/// <summary>
/// A path that has been through <see cref="PathGate"/>. There is no other way to make one, so an action whose arguments are of this type cannot forget the check,
/// and a text cannot be taken for a path by mistake.
/// </summary>
[JsonConverter(typeof(Json))]
public sealed record CheckedPath
{
    private CheckedPath(string value, PathRole role)
    {
        Value = value;
        Role = role;
    }

    /// <summary>The real path, or the handle of a film.</summary>
    public string Value { get; }

    public PathRole Role { get; }

    internal static CheckedPath Through(PathGate gate, PathRole role, string path, string? extension)
    {
        return new CheckedPath(gate.Resolve(role, path, extension), role);
    }

    public static implicit operator string(CheckedPath path)
    {
        return path.Value;
    }

    public override string ToString()
    {
        return Value;
    }

    private sealed class Json : JsonConverter<CheckedPath>
    {
        public override CheckedPath Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            throw new NotSupportedException("Only the gate makes a checked path.");
        }

        public override void Write(Utf8JsonWriter writer, CheckedPath value, JsonSerializerOptions options)
        {
            writer.WriteStringValue(value.Value);
        }
    }
}

/// <summary>
/// The only way a path given by the agent becomes a path Muninn uses. It must be written inside a folder the person allowed and still be inside one once every
/// link on the way is followed; what comes back is that real path. A path that is not written inside an allowed folder is refused without looking at the disk,
/// so the answer never says whether something exists elsewhere.
/// </summary>
public sealed class PathGate
{
    private const int MaxLinks = 40;

    /// <summary>Longest file name Muninn writes for the agent, in bytes: the work files beside it add their own endings (the limit of the disk is 255).</summary>
    private const int MaxNameBytes = 200;

    private const int ShownPath = 300;

    private static readonly StringComparison Comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static readonly Regex Device = new(@"^(con|prn|aux|nul|com[1-9¹²³]|lpt[1-9¹²³]) *(\.|$)", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly McpSettings _settings;

    public PathGate(McpSettings settings)
    {
        _settings = settings;
    }

    public CheckedPath Check(PathRole role, string path, string? extension = null)
    {
        return CheckedPath.Through(this, role, path, extension);
    }

    internal string Resolve(PathRole role, string path, string? extension)
    {
        return role switch
        {
            PathRole.InputFolder => InputFolder(path),
            PathRole.Song => Song(path),
            PathRole.Picture => Picture(path),
            PathRole.InputFile => InputFile(path, extension ?? throw new InvalidOperationException("An input file needs its extension.")),
            PathRole.Photo => ExistingFile(path) is var photo && MediaProbe.IsPhoto(photo) ? Openable(photo) : throw AgentException.Say("not-a-photo", ("path", Shown(path))),
            PathRole.Video => ExistingFile(path) is var video && MediaProbe.IsVideo(video) ? video : throw AgentException.Say("not-a-video", ("path", Shown(path))),
            PathRole.Media => ExistingFile(path) is var media && (MediaProbe.IsPhoto(media) || MediaProbe.IsVideo(media) || MediaCleaner.IsAudioFile(media)) ? Openable(media) : throw AgentException.Say("not-media", ("path", Shown(path))),
            PathRole.DiscImage => ExistingFile(InOutput(path)) is var image && image.EndsWith(".iso", StringComparison.OrdinalIgnoreCase) ? image : throw AgentException.Say("not-an-image", ("path", Shown(path))),
            PathRole.Film => FilmSessions.IsHandle(path) ? path : Film(path),
            PathRole.NewFile => NewFile(path, extension ?? throw new InvalidOperationException("A new file needs its extension.")),
            PathRole.NewName => Place(path, string.Empty),
            PathRole.NewFolder => NewFolder(path),
            PathRole.OutputFile => OutputFile(path, extension ?? throw new InvalidOperationException("A file to write needs its extension.")),
            _ => throw new ArgumentOutOfRangeException(nameof(role)),
        };
    }

    public string InputFolder(string path)
    {
        var real = Input(path);
        return Directory.Exists(real) ? real : throw AgentException.Say("folder-missing", ("path", Shown(path)));
    }

    public string Song(string path)
    {
        var real = ExistingFile(path);
        return MediaCleaner.IsAudioFile(real) ? real : throw AgentException.Say("not-a-song", ("path", Shown(path)));
    }

    public string Picture(string path)
    {
        var real = ExistingFile(path);
        return MediaProbe.IsPhoto(real) || MediaProbe.IsVideo(real) ? Openable(real) : throw AgentException.Say("not-a-picture", ("path", Shown(path)));
    }

    /// <summary>A photo that opens into more memory than it should is refused by its first bytes, before anything decodes it.</summary>
    private static string Openable(string real)
    {
        return MediaProbe.IsPhoto(real) && PictureSize.IsTooBig(real) ? throw AgentException.Say("picture-too-big", ("path", Shown(real))) : real;
    }

    public string InputFile(string path, string extension)
    {
        var real = ExistingFile(path);
        return real.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ? real : throw AgentException.Say("wrong-kind-of-file", ("path", Shown(path)), ("extension", extension));
    }

    /// <summary>A film saved by Muninn. A plain name is looked for in the output folder.</summary>
    public string Film(string path)
    {
        var real = ExistingFile(InOutput(path));
        return IsFilmName(real) ? real : throw AgentException.Say("not-a-film", ("path", Shown(path)));
    }

    /// <summary>A plain name is one of the output folder.</summary>
    private string InOutput(string path)
    {
        return _settings.Output is { } output && !string.IsNullOrWhiteSpace(path) && !Path.IsPathRooted(path) ? Path.Combine(output, path) : path;
    }

    public static bool IsFilmName(string path)
    {
        return path.EndsWith(ProjectPackage.Extension, StringComparison.OrdinalIgnoreCase) || path.EndsWith(".muninn.json", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A file to write: inside the output folder (a plain name is taken from there), in a folder that exists, with the ending of its kind, and never one that is
    /// already there.
    /// </summary>
    public string NewFile(string path, string extension)
    {
        var target = Place(path, extension);
        return Exists(target) ? throw AgentException.Say("already-exists", ("path", target)) : target;
    }

    /// <summary>The same, for a file that may be there. What is there has to be a file, and not a link: writing would go where the link leads.</summary>
    public string OutputFile(string path, string extension)
    {
        var target = Place(path, extension);
        return Directory.Exists(target) || LinkTarget(target) is not null ? throw AgentException.Say("already-exists", ("path", target)) : target;
    }

    private string Place(string path, string extension)
    {
        var output = OutputFolder();
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\0') || !Untrusted.IsPlainPath(path))
        {
            throw AgentException.Say("bad-name", ("path", Shown(path)), ("extension", extension));
        }

        if (OperatingSystem.IsWindows())
        {
            // before anything is asked of the disk: of the path of another computer, Windows would ask that computer
            if (IsOfAnotherComputer(path))
            {
                throw AgentException.Say("outside-output", ("path", Shown(path)), ("output", _settings.Output));
            }

            if (!IsWindowsName(path))
            {
                throw AgentException.Say("bad-name", ("path", Shown(path)), ("extension", extension));
            }
        }

        var full = Path.IsPathFullyQualified(path) ? Path.GetFullPath(path) : Path.GetFullPath(Path.Combine(_settings.Output!, path));
        if (!IsInside(full, _settings.Output!) && !IsInside(full, output))
        {
            throw AgentException.Say("outside-output", ("path", Shown(path)), ("output", _settings.Output));
        }

        if (!full.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
        {
            full += extension;
        }

        if (!IsWritableName(Path.GetFileName(full)))
        {
            throw AgentException.Say("bad-name", ("path", Shown(path)), ("extension", extension));
        }

        var folder = Real(Path.GetDirectoryName(full)!);
        if (!Same(folder, output) && !IsInside(folder, output))
        {
            throw AgentException.Say("outside-output", ("path", Shown(path)), ("output", _settings.Output));
        }

        if (!Directory.Exists(folder))
        {
            throw AgentException.Say("folder-missing", ("path", Shown(Path.GetDirectoryName(full)!)));
        }

        return Path.Combine(folder, Path.GetFileName(full));
    }

    /// <summary>A folder for several new files: directly in the output folder, made when it is not there. The files in it go through <see cref="NewFile"/>.</summary>
    public string NewFolder(string path)
    {
        var output = OutputFolder();
        if (!string.IsNullOrEmpty(path) && IsOfAnotherComputer(path))
        {
            throw AgentException.Say("bad-folder-name", ("path", Shown(path)));
        }

        var name = Path.IsPathFullyQualified(path) && Same(Path.GetDirectoryName(Path.GetFullPath(path)) ?? string.Empty, _settings.Output!) ? Path.GetFileName(Path.GetFullPath(path)) : path;
        if (string.IsNullOrWhiteSpace(name) || name.Contains('\0') || !Untrusted.IsPlainPath(name) || !IsWritableName(name) || name.EndsWith('.'))
        {
            throw AgentException.Say("bad-folder-name", ("path", Shown(path)));
        }

        var folder = Path.Combine(output, name);
        return LinkTarget(folder) is null && !File.Exists(folder) ? folder : throw AgentException.Say("already-exists", ("path", folder));
    }

    /// <summary>The real output folder.</summary>
    public string OutputFolder()
    {
        if (_settings.Output is not { } output)
        {
            throw AgentException.Say("no-output", ("argument", McpSettings.OutputArg));
        }

        var real = Real(output);
        return Directory.Exists(real) ? real : throw AgentException.Say("output-missing", ("path", output));
    }

    /// <summary>
    /// The files of the folders, by their real path. A link to a file is followed when it leads to an allowed place and left out when it does not;
    /// links to folders are not followed (as in the rest of Muninn).
    /// </summary>
    public FolderContents Contents(IEnumerable<string> folders)
    {
        var files = new List<FoundFile>();
        var outside = 0;
        var unusable = 0;
        foreach (var folder in folders)
        {
            foreach (var file in MediaProbe.EnumerateFolder(folder).Order(StringComparer.Ordinal))
            {
                if (!Untrusted.IsPlainPath(file))
                {
                    unusable++;
                    continue;
                }

                if (Followed(file) is not { } real || !IsReadable(real))
                {
                    outside++;
                    continue;
                }

                if (PlainFile.IsEndless(real))
                {
                    unusable++;
                    continue;
                }

                files.Add(new FoundFile(folder, file, real));
            }
        }

        return new FolderContents(files, outside, unusable);
    }

    /// <summary>
    /// Files that Muninn has put together in a folder of its own, each with the one it was made from. That one is what has to be allowed and what a film names: the
    /// one in the folder may be a link, a hard link or a copy, which say nothing of where they come from, and goes with its folder.
    /// </summary>
    public FolderContents Contents(string folder, IEnumerable<(string Name, string Source)> made)
    {
        var files = new List<FoundFile>();
        var outside = 0;
        var unusable = 0;
        foreach (var (name, source) in made)
        {
            if (!Untrusted.IsPlainPath(source))
            {
                unusable++;
                continue;
            }

            if (IsAllowed(source) && Real(source) is var real && !PlainFile.IsEndless(real))
            {
                files.Add(new FoundFile(folder, Path.Combine(folder, name), real));
            }
            else
            {
                outside++;
            }
        }

        return new FolderContents(files, outside, unusable);
    }

    /// <summary>
    /// Refuses a film that uses files outside the allowed folders (and Muninn's own: recordings, library, results). A project file is only text: it could name any
    /// file of the computer, and the disc or the preview would show it. Every film that is opened and every edit goes through here.
    /// </summary>
    public void CheckMedia(Project project)
    {
        CheckFiles(ProjectFiles.Of(project));
    }

    /// <summary>
    /// The same for files named by anything else the agent did not write. Each has to be the full path of a file, as Muninn writes them: an address, or a path
    /// that depends on the current folder, would be opened by ffmpeg somewhere this check has not looked.
    /// </summary>
    public void CheckFiles(IEnumerable<string> files)
    {
        var all = files.ToList();
        if (all.FirstOrDefault(f => !IsFullPath(f)) is { } odd)
        {
            throw AgentException.Say("media-not-a-path", ("path", Shown(odd)));
        }

        var strangers = all.Where(f => !IsMedia(f)).ToList();
        if (strangers.Count > 0)
        {
            if (strangers.All(f => !IsOfAnotherComputer(f) && Readable().Any(root => IsInside(f, root)) && (Followed(f) is not { } real || !IsReadable(real))))
            {
                // to allow another folder would be to follow the link of who knows whom
                throw AgentException.Say("media-outside-link", ("count", strangers.Count), ("path", Shown(strangers[0])));
            }

            var folders = strangers.Select(Path.GetDirectoryName).Distinct().Take(3).Select(f => Shown(f!));
            throw AgentException.Say("media-outside", ("count", strangers.Count), ("folders", string.Join(", ", folders)), ("argument", McpSettings.AllowArg));
        }
    }

    /// <summary>
    /// Whether the disk may be asked about a path that a file names (a project, a package): it is written inside a folder that can be read, and what it leads to
    /// is in one too. The rest is not looked at, not even to see whether it exists.
    /// </summary>
    public bool MayLook(string path)
    {
        return !string.IsNullOrEmpty(path) && IsFullPath(path) && !IsOfAnotherComputer(path) && Readable().Concat(Own()).Any(root => Same(path, root) || IsInside(path, root)) && IsMedia(path);
    }

    /// <summary>Whether a picture may go to the agent: one that Muninn has made for it, with no more than is allowed now, or one of the allowed folders.</summary>
    public bool CanBeShown(string path)
    {
        return IsFullPath(path) && !IsOfAnotherComputer(path) && Followed(path) is { } real && (IsReadable(real) || (IsInside(real, Real(_settings.StateDir)) && IsOfAToldJob(real)));
    }

    /// <summary>
    /// Whether what was made with some settings can be told with those of today: every folder of then is still allowed, and what lets pictures and names of places
    /// out is still on. The cache is shared, so a job may be one of a server that was allowed more.
    /// </summary>
    internal bool Covers(McpSettings made)
    {
        return (_settings.Previews || !made.Previews) && (_settings.PlaceNames || !made.PlaceNames)
            && made.Allowed.Append(made.Output).OfType<string>().All(folder => Followed(folder) is { } real && IsReadable(real));
    }

    private bool IsOfAToldJob(string real)
    {
        var jobs = Real(JobStore.RootOf(_settings));
        return !IsInside(real, jobs) || (new JobFolder(Path.Combine(jobs, Path.GetRelativePath(jobs, real).Split(Path.DirectorySeparatorChar)[0])).Request is { } request && Covers(request.Settings));
    }

    /// <summary>Whether every file of a film is named so that it can be asked about, allowed or not: read as text, without looking at the disk.</summary>
    public bool MayName(Project project)
    {
        try
        {
            return ProjectFiles.Of(project).All(f => IsFullPath(f) && !IsOfAnotherComputer(f));
        }
        catch (AgentException)
        {
            return false;
        }
    }

    /// <summary>Whether something is in a folder the person allowed, once its links are followed.</summary>
    public bool IsAllowed(string path)
    {
        return IsFullPath(path) && !IsOfAnotherComputer(path) && Followed(path) is { } real && IsReadable(real);
    }

    /// <summary>Whether something is in the output folder, once its links are followed.</summary>
    public bool IsInOutput(string path)
    {
        return _settings.Output is { } output && IsFullPath(path) && !IsOfAnotherComputer(path) && Followed(path) is { } real && IsInside(real, Real(output));
    }

    /// <summary>The folders that can be read, as they really are, for the engine to leave out what a link takes elsewhere (see <see cref="LeadsInto"/>).</summary>
    internal IReadOnlyList<string> RealRoots()
    {
        return Roots().Select(Real).Distinct().ToList();
    }

    /// <summary>Whether something is in one of these folders once its links are followed, and is not a file without end. Its size is not asked.</summary>
    internal static bool LeadsInto(string path, IReadOnlyList<string> roots)
    {
        return Followed(path) is { } real && roots.Any(root => IsInside(real, root)) && !PlainFile.IsEndless(real);
    }

    private bool IsMedia(string path)
    {
        return !IsOfAnotherComputer(path) && Followed(path) is { } real && (IsReadable(real) || IsOwn(real)) && !PlainFile.IsEndless(real);
    }

    /// <summary>Whether an action may read something: it is in an allowed folder, or Muninn made it.</summary>
    internal bool MayRead(string path)
    {
        return MayLook(path) || IsState(path);
    }

    /// <summary>Whether something is in the state of this server, once its links are followed.</summary>
    internal bool IsState(string path)
    {
        return IsFullPath(path) && !IsOfAnotherComputer(path) && Followed(path) is { } real && IsInside(real, Real(_settings.StateDir));
    }

    /// <summary>
    /// Stops a file from being written where nobody said it would be. New files go in the output folder and Muninn's own is free; anything else in the allowed
    /// folders, or over what is there, is for an action that asks the person. Nothing is written anywhere else.
    /// </summary>
    /// <param name="what">What is about to write it, for whoever wrote the action.</param>
    internal void RequireWritable(string path, string what)
    {
        if (!IsFullPath(path) || IsOfAnotherComputer(path) || LinkTarget(path) is not null)
        {
            throw new InvalidOperationException($"{what}: {Shown(path)} is not the full path of a file to write.");
        }

        var real = Real(path);
        if (IsInside(real, Real(_settings.CacheDir)))
        {
            return;
        }

        if (!IsReadable(real))
        {
            throw new InvalidOperationException($"{what} was about to write in {Shown(real)}, which is not in the output folder.");
        }

        var there = File.Exists(real) || (Directory.Exists(real) && Directory.EnumerateFileSystemEntries(real).Any());
        var inOutput = _settings.Output is { } output && IsInside(real, Real(output));
        RunningAction.Require(there || !inOutput ? AgentEffect.Overwrites : AgentEffect.MakesFiles, $"{what} (it writes {Shown(real)})");
    }

    /// <summary>A path of another computer that the person has not allowed: looking at it would tell that computer who is asking.</summary>
    private bool IsOfAnotherComputer(string path)
    {
        if (!IsNetwork(path, OperatingSystem.IsWindows()))
        {
            return false;
        }

        var written = Path.TrimEndingDirectorySeparator(path.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar));
        return !Readable().Any(root => Same(written, root) || IsInside(written, root));
    }

    /// <summary>Whether Windows takes a path for one of another computer, or of a device (<c>\\host\share</c>, <c>\\?\UNC\host</c>, <c>\??\UNC\host</c>).</summary>
    internal static bool IsNetwork(string path, bool windows)
    {
        return windows && path.Length > 1 && path[0] is '\\' or '/' && path[1] is '\\' or '/' or '?';
    }

    /// <summary>
    /// A full path with nothing to work out. <c>way/../a.jpg</c> is refused because it is two files: read as text it is beside <c>way</c>, and for the system,
    /// when <c>way</c> is a link, it is beside the place the link leads to.
    /// </summary>
    private static bool IsFullPath(string path)
    {
        return Path.IsPathFullyQualified(path) && !path.Contains('\0') && path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).All(p => p is not ("." or ".."));
    }

    /// <summary>Whether something has this name, a link that leads nowhere included.</summary>
    public static bool Exists(string path)
    {
        return Path.Exists(path) || LinkTarget(path) is not null;
    }

    /// <summary>The path once every link in it is followed. The part that does not exist stays as written.</summary>
    internal static string Real(string path)
    {
        return Followed(path) ?? throw AgentException.Say("path-not-allowed", ("path", Shown(path)));
    }

    /// <summary>The same, or null for a link that goes round and leads nowhere.</summary>
    private static string? Followed(string path)
    {
        var full = Path.GetFullPath(path);
        for (var links = 0; links <= MaxLinks; links++)
        {
            var next = FollowFirstLink(full);
            if (next is null)
            {
                return Path.TrimEndingDirectorySeparator(full);
            }

            if (IsNetwork(next, OperatingSystem.IsWindows()) && !IsNetwork(full, OperatingSystem.IsWindows()))
            {
                // a link to another computer: whether it is an allowed place is decided by its name, before asking that computer anything
                return Path.TrimEndingDirectorySeparator(next);
            }

            full = next;
        }

        return null;
    }

    private static string? FollowFirstLink(string full)
    {
        var root = Path.GetPathRoot(full) ?? string.Empty;
        var parts = full[root.Length..].Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
        var at = root;
        for (var i = 0; i < parts.Length; i++)
        {
            var here = Path.Combine(at, parts[i]);
            if (LinkTarget(here) is { } target)
            {
                return Path.GetFullPath(Path.Combine(new[] { at, target }.Concat(parts[(i + 1)..]).ToArray()));
            }

            at = here;
        }

        return null;
    }

    /// <summary>Whether something is a link itself; the folders on the way to it are not looked at.</summary>
    public static bool IsLink(string path)
    {
        return LinkTarget(path) is not null;
    }

    private static string? LinkTarget(string path)
    {
        try
        {
            return new FileInfo(path).LinkTarget;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private string ExistingFile(string path)
    {
        var real = Input(path);
        return File.Exists(real) && !PlainFile.IsEndless(real) ? real : throw AgentException.Say("file-missing", ("path", Shown(path)));
    }

    private string Input(string path)
    {
        if (_settings.Allowed.Count == 0 && _settings.Output is null)
        {
            throw AgentException.Say("nothing-allowed", ("argument", McpSettings.AllowArg));
        }

        // of the path of another computer, Windows would ask that computer: it is told by its text, before anything looks at it
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\0') || !Path.IsPathFullyQualified(path) || IsOfAnotherComputer(path) || (OperatingSystem.IsWindows() && !IsWindowsName(path)))
        {
            throw AgentException.Say("path-not-allowed", ("path", Shown(path)));
        }

        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!Readable().Any(root => Same(full, root) || IsInside(full, root)))
        {
            throw AgentException.Say("path-not-allowed", ("path", Shown(path)));
        }

        var real = Real(full);
        return IsReadable(real) ? real : throw AgentException.Say("path-not-allowed", ("path", Shown(path)));
    }

    /// <summary>The folders that can be read, as the person wrote them and as they really are.</summary>
    private IEnumerable<string> Readable()
    {
        foreach (var folder in Roots())
        {
            yield return Path.TrimEndingDirectorySeparator(folder);
            yield return Real(folder);
        }
    }

    private IEnumerable<string> Roots()
    {
        return _settings.Output is { } output ? _settings.Allowed.Append(output) : _settings.Allowed;
    }

    private bool IsReadable(string real)
    {
        return Roots().Select(Real).Any(root => Same(real, root) || IsInside(real, root));
    }

    private bool IsOwn(string real)
    {
        // the state of this server is nobody's photos: other films, pictures of other jobs
        return Own().Any(root => IsInside(real, Real(root))) && !IsInside(real, Real(_settings.StateDir));
    }

    private IEnumerable<string> Own()
    {
        return new[] { _settings.CacheDir, PlatformPaths.DataRoot(), PlatformPaths.ToolsRoot(), AudioTools.LibraryDirectory() };
    }

    private static bool Same(string a, string b)
    {
        return string.Equals(a, b, Comparison);
    }

    private static bool IsInside(string path, string folder)
    {
        var root = Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar;
        return path.Length > root.Length && path.StartsWith(root, Comparison);
    }

    private static bool IsWritableName(string name)
    {
        return !name.StartsWith('.') && !name.StartsWith(' ') && Path.GetFileNameWithoutExtension(name).Trim().Length > 0
            && name.IndexOfAny(new[] { '<', '>', ':', '"', '/', '\\', '|', '?', '*' }) < 0
            && Encoding.UTF8.GetByteCount(name) <= MaxNameBytes;
    }

    /// <summary>
    /// Whether every part of a path can be the name of a file on Windows: <c>a:b</c> is there a file of the drive A, or a hidden part of the file A, and <c>con</c>
    /// and <c>aux.mp4</c> are devices.
    /// </summary>
    internal static bool IsWindowsName(string path)
    {
        var full = path.Length > 2 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/';
        return (full ? path[3..] : path).Split('\\', '/').All(part => !part.Contains(':') && !Device.IsMatch(part));
    }

    private static string Shown(string? path)
    {
        return Untrusted.Text(path, ShownPath);
    }
}

/// <summary>A file of a folder.</summary>
/// <param name="Root">The folder it was looked for in.</param>
/// <param name="Path">Where it was found.</param>
/// <param name="Real">The file it is once links are followed.</param>
public sealed record FoundFile(string Root, string Path, string Real);

/// <param name="Outside">Links that lead out of the allowed folders, left out.</param>
/// <param name="Unusable">Files whose name has control characters, left out.</param>
public sealed record FolderContents(IReadOnlyList<FoundFile> Files, int Outside, int Unusable);
