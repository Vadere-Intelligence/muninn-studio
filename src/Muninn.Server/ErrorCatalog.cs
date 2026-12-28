using System.Text.Json;
using System.Text.RegularExpressions;
using Muninn.Core.Localization;
using Muninn.Core.Processing;

namespace Muninn.Server;

/// <summary>
/// The stable error codes of the app server and what a person reads for each one (in the language in use, plain words, no internal text).
/// An error reaches the client as <c>{ code, message, data: { code, detail?, file?, files?, logFile? } }</c>: <c>message</c> is the sentence for
/// people, <c>data.code</c> the id the UI may branch on and <c>data.detail</c> the technical text (also written to the server log, «Ver detalles»).
/// </summary>
public static partial class ErrorCatalog
{
    public const string Cancelled = "cancelled";
    public const string UnreadableFile = "unreadable-file";
    public const string MissingFile = "missing-file";
    public const string MissingFiles = "missing-files";
    public const string MissingFolder = "folder-missing";
    public const string MissingSong = "missing-song";
    public const string UnreadableSong = "unreadable-song";
    public const string NoMedia = "no-media";
    public const string NoUsableMedia = "no-usable-media";
    public const string NoSongs = "no-songs";
    public const string CannotWrite = "cannot-write";
    public const string DiskFull = "disk-full";
    public const string NameTooLong = "name-too-long";
    public const string ProjectInvalid = "project-invalid";
    public const string ProjectNewer = "project-newer";
    public const string ProjectMissing = "project-missing";
    public const string ProjectLocked = "project-locked";
    public const string RenderBusy = "render-busy";
    public const string DiscBusy = "disc-busy";
    public const string DiscTooBig = "disc-too-big";
    public const string DiscBurningUnavailable = "disc-burning-unavailable";
    public const string ProcessingFailed = "processing-failed";
    public const string OutOfMemory = "out-of-memory";
    public const string OutputInUse = "output-in-use";
    public const string OutputKept = "output-kept";
    public const string ModelMissing = "model-missing";
    public const string NameTaken = "name-taken";
    public const string InvalidParams = "invalid-params";
    public const string Failed = "failed";
    public const string Internal = "internal";

    private static readonly string[] Codes =
    {
        Cancelled, UnreadableFile, MissingFile, MissingFiles, MissingFolder, MissingSong, UnreadableSong, NoMedia, NoUsableMedia, NoSongs, CannotWrite, DiskFull, NameTooLong,
        ProjectInvalid, ProjectNewer, ProjectMissing, ProjectLocked, RenderBusy, DiscBusy, DiscTooBig, DiscBurningUnavailable, ProcessingFailed, OutOfMemory, OutputInUse, OutputKept, ModelMissing, NameTaken, InvalidParams, Failed, Internal,
    };

    /// <summary>Every code with its message template in the current language (for the docs and the tests).</summary>
    public static IReadOnlyDictionary<string, string> All => Codes.ToDictionary(c => c, c => Loc.T("errors." + c), StringComparer.Ordinal);

    /// <summary>The sentence for people of a code. <c>{name}</c> becomes the file or folder name (not the whole path).</summary>
    public static string Message(string code, string? file = null)
    {
        var name = string.IsNullOrEmpty(file) ? Loc.T("errors.default-file-name") : DisplayName(file);
        return Loc.T("errors." + (Array.IndexOf(Codes, code) >= 0 ? code : Internal), ("name", name));
    }

    /// <summary>The sentence for one or several missing files.</summary>
    public static string MissingFilesMessage(IReadOnlyList<string> files)
    {
        return files.Count == 1
            ? Loc.T("errors.missing-file-find", ("name", DisplayName(files[0])))
            : Loc.T("errors.missing-files-many", ("total", files.Count), ("name", DisplayName(files[0])));
    }

    /// <summary>A catalogue error to throw from a handler.</summary>
    public static RpcException Error(string code, string? file = null, string? detail = null, IReadOnlyList<string>? files = null, int rpcCode = -32000)
    {
        return new RpcException(rpcCode, Message(code, file), new ErrorData(code, detail, file, files));
    }

    /// <summary>What to say of a project file that cannot be read: it is damaged, or it is fine and made by a newer Muninn.</summary>
    public static string ProjectCode(Exception ex)
    {
        return Muninn.Core.Model.ProjectStore.IsNewerVersion(ex) ? ProjectNewer : ProjectInvalid;
    }

    /// <summary>What an unexpected exception means for a person: the catalogue error, with the technical text as the detail.</summary>
    public static RpcException Translate(Exception exception)
    {
        var ex = Unwrap(exception);
        if (ex is RpcException rpc)
        {
            return rpc.Data is ErrorData ? rpc : new RpcException(rpc.Code, rpc.Message, new ErrorData(rpc.Code == -32602 ? InvalidParams : Failed, null, null, null, rpc.Data) { Localized = rpc.Localized });
        }

        var detail = ex is ToolFailedException tool ? tool.Details : $"{ex.GetType().Name}: {ex.Message}";
        string code;
        string? file = null;
        switch (ex)
        {
            case Muninn.Core.Pipeline.MissingMediaException m:
                return new RpcException(-32000, MissingFilesMessage(m.Files), new ErrorData(m.Files.Count == 1 ? MissingFile : MissingFiles, detail, m.Files[0], m.Files));
            case Muninn.Analysis.Integration.NoUsableMediaException n:
                return new RpcException(-32000, Message(NoUsableMedia), new ErrorData(NoUsableMedia, detail, null, n.Skipped.Select(s => s.File).ToList()));
            case Muninn.Analysis.Integration.NoUsableSongsException n:
                return new RpcException(-32000, Message(NoSongs), new ErrorData(NoSongs, detail, null, n.Skipped.Select(s => s.File).ToList()));
            case Muninn.Disc.DiscDoesNotFitException big:
                return new RpcException(-32000, big.PersonMessage, new ErrorData(DiscTooBig, detail, null, null));
            case Muninn.Core.Pipeline.RendererStalledException:
                return new RpcException(-32000, ex.Message, new ErrorData(ProcessingFailed, detail, null, null));
            case Muninn.Core.Pipeline.OutputKeptException kept:
                code = OutputKept;
                file = kept.KeptAt;
                break;
            case Muninn.Core.Media.UnusableMediaException u:
                code = UnreadableFile;
                file = u.FilePath;
                break;
            case ToolFailedException t when Contains(t.StdErrTail, "No space left"):
                code = DiskFull;
                break;
            case ToolFailedException t when Contains(t.StdErrTail, "File name too long"):
                code = NameTooLong;
                break;
            case ToolFailedException t when t.Input is { } input && !File.Exists(input) && !input.StartsWith('-') && Path.IsPathRooted(input):
                code = MissingFile;
                file = input;
                break;
            case ToolFailedException t:
                code = ProcessingFailed;
                file = t.Input;
                break;
            case Muninn.Analysis.Runtime.ModelMissingException model:
                code = ModelMissing;
                file = model.ModelFile;
                break;
            case Muninn.Disc.MenuFontMissingException:
                return new RpcException(-32000, Loc.T("server.disc.noMenuFont"), new ErrorData(Failed, detail, null, null));
            case FileNotFoundException f:
                code = MissingFile;
                file = f.FileName ?? QuotedPath(f.Message);
                break;
            case DirectoryNotFoundException d:
                code = MissingFolder;
                file = QuotedPath(d.Message);
                break;
            case UnauthorizedAccessException u:
                code = CannotWrite;
                file = QuotedPath(u.Message);
                if (file is not null && !Directory.Exists(file))
                {
                    file = Path.GetDirectoryName(file) ?? file;
                }

                break;
            case NotEnoughSpaceException space:
                return new RpcException(-32000, space.Message, new ErrorData(DiskFull, detail, space.Volume, null));
            case IOException io when Contains(io.Message, "No space left") || io.HResult == 28 || io.HResult == unchecked((int)0x80070070):
                code = DiskFull;
                break;
            case IOException io when Contains(io.Message, "name too long"):
                code = NameTooLong;
                break;
            case OutOfMemoryException:
                code = OutOfMemory;
                break;
            case { } other when IsOutOfMemory(other):
                code = OutOfMemory;
                break;
            case JsonException:
                code = ProjectInvalid;
                break;
            case InvalidDataException d:
                code = UnreadableFile;
                file = QuotedPath(d.Message) ?? RootedPathIn(d.Message);
                break;
            default:
                code = Internal;
                break;
        }

        return new RpcException(-32000, Message(code, file), new ErrorData(code, detail, file, null));
    }

    private static bool IsOutOfMemory(Exception ex)
    {
        return Failures.IsOutOfMemory(ex);
    }

    private static Exception Unwrap(Exception ex)
    {
        while (true)
        {
            switch (ex)
            {
                case AggregateException { InnerExceptions.Count: 1 } a:
                    ex = a.InnerExceptions[0];
                    continue;
                case System.Reflection.TargetInvocationException { InnerException: { } inner }:
                    ex = inner;
                    continue;
                default:
                    return ex;
            }
        }
    }

    private static bool Contains(string? text, string what)
    {
        return text is not null && text.Contains(what, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The path between quotes in a .NET message ("Could not find file '/a/b.jpg'.").</summary>
    private static string? QuotedPath(string message)
    {
        var m = QuotedPathPattern().Match(message);
        return m.Success ? m.Groups[1].Value : null;
    }

    private static string? RootedPathIn(string message)
    {
        var m = RootedPathPattern().Match(message);
        return m.Success ? m.Groups[1].Value.TrimEnd('.', ':') : null;
    }

    private static string DisplayName(string path)
    {
        var trimmed = path.TrimEnd('/', '\\');
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrEmpty(name) ? trimmed : name;
    }

    [GeneratedRegex(@"'(/[^']+)'")]
    private static partial Regex QuotedPathPattern();

    [GeneratedRegex(@"(?:^|\s)(/\S.*?\.[A-Za-z0-9]{1,5})(?:[.:]?\s|[.:]?$)")]
    private static partial Regex RootedPathPattern();
}

/// <summary>The <c>data</c> of an error reply. <paramref name="Extra"/> keeps whatever data a handler attached before the catalogue existed.</summary>
public sealed record ErrorData(string Code, string? Detail, string? File, IReadOnlyList<string>? Files, object? Extra = null)
{
    /// <summary>True when <c>message</c> comes from the catalogue in the language in use: the UI shows it as it is, whatever the language.</summary>
    public bool Localized { get; init; } = true;

    /// <summary>Where the technical details are (filled in by the dispatcher).</summary>
    public string? LogFile { get; init; }
}
