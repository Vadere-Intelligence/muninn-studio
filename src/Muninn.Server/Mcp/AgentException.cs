using System.Text.Json;
using Muninn.Core.Localization;

namespace Muninn.Server.Mcp;

/// <summary>
/// Something a tool could not do, told to the agent as a tool error: a stable <see cref="Code"/> and a sentence that says what is wrong and how to go on.
/// </summary>
public sealed class AgentException : Exception
{
    public AgentException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    public string Code { get; }

    /// <summary>More about the error, for the agent (what is missing, the current revision...).</summary>
    public object? Details { get; init; }

    /// <summary>An error whose sentence is the catalogue text <c>mcp.error.&lt;code&gt;</c>.</summary>
    public static AgentException Say(string code, params (string Name, object? Value)[] args)
    {
        return new AgentException(code, Loc.T("mcp.error." + code, args));
    }

    public const string AlreadyDoneCode = "already-done";

    /// <summary>Something failed after the work, or a part of it, was done and stays done.</summary>
    /// <param name="files">The files that are there now.</param>
    internal static AgentException AlreadyDone(IReadOnlyList<string> files, Exception exception)
    {
        var cause = From(exception);
        var there = files.Count == 0 ? string.Empty : Loc.T("mcp.error.already-done.files", ("files", string.Join(", ", files.Select(f => Untrusted.Text(f, 300)))));
        return new AgentException(AlreadyDoneCode, $"{Loc.T("mcp.error.already-done")} {there}".TrimEnd() + " " + Loc.T("mcp.error.already-done.cause", ("message", cause.Message)))
        {
            Details = new { files = files.Select(Out.Path).ToList(), cause = cause.Code },
        };
    }

    /// <summary>What any exception is told as: this exception as it is, or the error the engine has for people.</summary>
    public static AgentException From(Exception exception)
    {
        if (exception is AgentException known)
        {
            return known;
        }

        if (exception is OperationCanceledException)
        {
            return new AgentException(ErrorCatalog.Cancelled, ErrorCatalog.Message(ErrorCatalog.Cancelled));
        }

        var translated = ErrorCatalog.Translate(exception);
        var data = translated.Data as ErrorData;
        ServerLog.Write($"agent: [{data?.Code}] {translated.Message}", data?.Detail, exception is RpcException ? null : exception);
        return new AgentException(data?.Code ?? ErrorCatalog.Internal, translated.Message);
    }
}
