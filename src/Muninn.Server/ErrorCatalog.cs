using System.Text.Json;
using System.Text.RegularExpressions;
using Muninn.Core.Processing;

namespace Muninn.Server;

/// <summary>
/// The stable error codes of the app server and what a person reads for each one (Spanish, plain words, no internal text).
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
    public const string ProjectMissing = "project-missing";
    public const string ProjectLocked = "project-locked";
    public const string RenderBusy = "render-busy";
    public const string DiscBusy = "disc-busy";
    public const string DiscTooBig = "disc-too-big";
    public const string DiscBurningUnavailable = "disc-burning-unavailable";
    public const string ProcessingFailed = "processing-failed";
    public const string OutOfMemory = "out-of-memory";
    public const string InvalidParams = "invalid-params";
    public const string Failed = "failed";
    public const string Internal = "internal";

    private static readonly Dictionary<string, string> Messages = new(StringComparer.Ordinal)
    {
        [Cancelled] = "Cancelado.",
        [UnreadableFile] = "No se puede leer «{name}»: puede que esté dañado o que no sea una foto ni un vídeo.",
        [MissingFile] = "No encuentro «{name}». Puede que se haya movido o borrado.",
        [MissingFiles] = "Faltan archivos de la película. Búscalos con «Buscar archivos».",
        [MissingFolder] ="No encuentro la carpeta «{name}». Puede que se haya movido o borrado.",
        [MissingSong] = "No encuentro la canción «{name}». Puede que se haya movido o borrado.",
        [UnreadableSong] = "No se puede leer la canción «{name}»: puede que esté dañada.",
        [NoMedia] = "En esa carpeta no hay fotos ni vídeos. Elige otra.",
        [NoUsableMedia] = "No se ha podido usar ninguna foto ni vídeo de esa carpeta: todos están dañados o no se pueden leer.",
        [NoSongs] = "Ninguna de las canciones se puede leer. Elige otras.",
        [CannotWrite] = "Muninn no tiene permiso para escribir en «{name}». Elige otra carpeta.",
        [DiskFull] = "No queda espacio en el disco. Libera espacio o elige otro disco.",
        [NameTooLong] = "El nombre del archivo es demasiado largo. Elige uno más corto.",
        [ProjectInvalid] = "«{name}» no es un proyecto de Muninn o está dañado.",
        [ProjectMissing] = "No encuentro el proyecto «{name}». Puede que se haya movido o borrado.",
        [ProjectLocked] = "Este proyecto ya está abierto en otra ventana de Muninn. Ciérralo allí para abrirlo aquí.",
        [RenderBusy] = "Ya se está creando un vídeo. Espera a que termine.",
        [DiscBusy] = "Ya se está creando un disco. Espera a que termine.",
        [DiscBurningUnavailable] = "La grabación de discos aún no está disponible en este sistema. Puedes crear la imagen del disco y grabarla con otro programa.",
        [DiscTooBig] = "Las películas no caben en el disco elegido. Elige un disco más grande o quita alguna película.",
        [ProcessingFailed] = "No he podido procesar «{name}». Puede que el archivo esté dañado.",
        [OutOfMemory] = "Se ha acabado la memoria. Cierra otros programas y prueba otra vez.",
        [InvalidParams] = "Algo no ha ido bien dentro de Muninn. Prueba de nuevo.",
        [Failed] = "No ha podido hacerse. Prueba de nuevo.",
        [Internal] = "Algo ha fallado dentro de Muninn. Prueba de nuevo y, si sigue igual, mira los detalles.",
    };

    /// <summary>Every code with its message template (for the docs and the tests).</summary>
    public static IReadOnlyDictionary<string, string> All => Messages;

    /// <summary>The sentence for people of a code. <c>{name}</c> becomes the file or folder name (not the whole path).</summary>
    public static string Message(string code, string? file = null)
    {
        var template = Messages.TryGetValue(code, out var t) ? t : Messages[Internal];
        var name = string.IsNullOrEmpty(file) ? "el archivo" : DisplayName(file);
        return template.Replace("{name}", name, StringComparison.Ordinal);
    }

    /// <summary>The sentence for one or several missing files.</summary>
    public static string MissingFilesMessage(IReadOnlyList<string> files)
    {
        return files.Count == 1
            ? Message(MissingFile, files[0]) + " Búscalo con «Buscar archivos»."
            : $"Faltan {files.Count} archivos de la película (por ejemplo «{DisplayName(files[0])}»). Búscalos con «Buscar archivos».";
    }

    /// <summary>A catalogue error to throw from a handler.</summary>
    public static RpcException Error(string code, string? file = null, string? detail = null, IReadOnlyList<string>? files = null, int rpcCode = -32000)
    {
        return new RpcException(rpcCode, Message(code, file), new ErrorData(code, detail, file, files));
    }

    /// <summary>What an unexpected exception means for a person: the catalogue error, with the technical text as the detail.</summary>
    public static RpcException Translate(Exception exception)
    {
        var ex = Unwrap(exception);
        if (ex is RpcException rpc)
        {
            return rpc.Data is ErrorData ? rpc : new RpcException(rpc.Code, rpc.Message, new ErrorData(rpc.Code == -32602 ? InvalidParams : Failed, null, null, null, rpc.Data));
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
    /// <summary>Where the technical details are (filled in by the dispatcher).</summary>
    public string? LogFile { get; init; }
}
