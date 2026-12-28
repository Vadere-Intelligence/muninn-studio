using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using Muninn.Core.Pipeline;
using Muninn.Server.Mcp;

namespace Muninn.Server.Tests.Mcp;

/// <summary>
/// The code of the areas does not touch the disk, start programs or open connections by itself: it uses <see cref="AgentFiles"/> and the engine, which compare
/// what is done with what the action declares. It is the compiled code that is read, so another name for the same class changes nothing.
/// </summary>
public sealed class AreaCodeTests
{
    private const string Areas = "Muninn.Server.Mcp.Areas";

    /// <summary>What an area may use all the same, with the reason. Whoever adds a line has it read by another person.</summary>
    private static readonly Dictionary<string, string> Reviewed = new(StringComparer.Ordinal)
    {
        ["AppArea → System.IO.File.Exists"] = "Where the licences of Muninn are: two fixed names beside its own files, which are outside the allowed folders. Only whether they are there.",
        ["LibraryArea → Muninn.Server.AppMethods.DeleteQuietly"] = "The folder of links that library.stage has just made for this film, in the folder of the library and not in the state of the server. The path comes from the engine.",
    };

    private static readonly HashSet<string> Harmless = new(StringComparer.Ordinal)
    {
        "System.IO.Path", "System.IO.TextWriter", "System.IO.Stream", "System.IO.MemoryStream", "System.IO.StringReader", "System.IO.StringWriter",
        "System.IO.IOException", "System.IO.InvalidDataException", "System.IO.FileNotFoundException", "System.IO.DirectoryNotFoundException",
    };

    private static readonly string[] Banned =
    {
        "System.IO.", "System.Net.", "System.Diagnostics.Process", "System.Reflection.", "System.Activator", "System.Runtime.InteropServices.", "Microsoft.Data.", "Microsoft.Win32.",
        "Muninn.Core.Processing.ProcessRunner", "Muninn.Core.Processing.CacheFile", "Muninn.Core.Pipeline.OutputFiles", "Muninn.Core.Model.ProjectPackage", "Muninn.Server.Mcp.StateFiles",
        "Muninn.Server.RpcDispatcher", "Muninn.Server.Mcp.RunningAction",
        "Muninn.Core.Model.ProjectStore.Load", "Muninn.Core.Model.ProjectStore.Save", "Muninn.Core.Model.Project.Save", "Muninn.Core.Model.Project.Load",
        "Muninn.Server.AppMethods..ctor", "Muninn.Server.AppMethods.DeleteQuietly", "Muninn.Server.AppMethods.LinkOrCopy", "System.Environment.Exit", "System.Environment.FailFast",
    };

    private static readonly Dictionary<short, OpCode> Codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (OpCode)f.GetValue(null)!).ToDictionary(c => c.Value);

    [Fact]
    public void AnAreaDoesNotTouchTheDiskNorStartProgramsByItself()
    {
        var used = typeof(AgentAction).Assembly.GetTypes().Where(t => t.Namespace == Areas).SelectMany(UsedBy).Distinct().Where(u => !Reviewed.ContainsKey(u)).Order(StringComparer.Ordinal);

        Assert.Empty(used);
    }

    [Fact]
    public void TheListOfWhatWasReviewedIsNotLongerThanItHasToBe()
    {
        var used = typeof(AgentAction).Assembly.GetTypes().Where(t => t.Namespace == Areas).SelectMany(UsedBy).ToHashSet(StringComparer.Ordinal);

        Assert.Empty(Reviewed.Keys.Except(used));
        Assert.DoesNotContain(Reviewed.Values, string.IsNullOrWhiteSpace);
    }

    [Fact]
    public void WhatIsForbiddenIsFoundWhereverItIsWritten()
    {
        var used = UsedBy(typeof(Forbidden)).Concat(typeof(Forbidden).GetNestedTypes(BindingFlags.NonPublic).SelectMany(UsedBy)).ToList();

        foreach (var forbidden in new[] { "System.IO.File.Delete", "System.IO.Directory.CreateDirectory", "System.IO.FileInfo..ctor", "System.Diagnostics.Process.Start", "System.Net.Http.HttpClient..ctor" })
        {
            Assert.Contains(used, u => u.EndsWith("→ " + forbidden, StringComparison.Ordinal));
        }

        Assert.DoesNotContain(used, u => u.Contains("System.IO.Path"));
    }

    [Fact]
    public void AValueThatMayBeMissingIsNotReadAsOneThatIsThere()
    {
        // the engine leaves out what is null: asking what kind of value it is comes too late, and AreaTools.Maybe is what reads it
        var folder = Path.Combine(RendererLocator.FindRepoRoot(), "src", "Muninn.Server", "Mcp", "Areas");
        var late = Directory.GetFiles(folder, "*.cs").SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\.GetProperty\([^()]*\)(\s+is\s+(not\s+)?(\{|null)|\.ValueKind)").Select(m => $"{Path.GetFileName(f)}: {m.Value}"));

        Assert.Empty(late);
    }

    [Fact]
    public void EveryActionIsWrittenInAnArea()
    {
        // one declared somewhere else would not be read by the tests above
        var others = AgentRegistry.Default().All.Where(a => a.Code?.Namespace != Areas && a.Code != typeof(AgentAction)).Select(a => a.Name);

        Assert.Empty(others);
    }

    [Fact]
    public void EveryMethodOfTheEngineSaysWhatItDoes()
    {
        var rpc = new RpcDispatcher(_ => { });
        var cache = Directory.CreateTempSubdirectory("muninn-methods-").FullName;
        try
        {
            new AppMethods(cache, null).Register(rpc);

            Assert.Empty(rpc.Methods.Except(EngineMethods.Names));
            Assert.Empty(EngineMethods.Names.Except(rpc.Methods));
        }
        finally
        {
            TestFiles.DeleteDirectory(cache);
        }
    }

    [Fact]
    public void EveryQuestionToTheCodeOfTheAppSaysWhatItDoes()
    {
        var code = Path.Combine(RendererLocator.FindRepoRoot(), "app", "src", "agent");
        var names = new[] { "queries.ts", "extras.ts" }.SelectMany(f => File.ReadLines(Path.Combine(code, f))).Select(l => Regex.Match(l, @"^  '([\w.]+)':")).Where(m => m.Success).Select(m => m.Groups[1].Value).ToList();

        Assert.Equal(names.Order(StringComparer.Ordinal), RuleQueries.Names.Order(StringComparer.Ordinal));
    }

    private static IEnumerable<string> UsedBy(Type type)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        // the lambdas and the asynchronous methods are types inside the type of who wrote them
        var writer = type;
        while (writer.DeclaringType is { } outer)
        {
            writer = outer;
        }

        foreach (var method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
        {
            if (method.Attributes.HasFlag(MethodAttributes.PinvokeImpl))
            {
                yield return $"{writer.Name} → a function of the system";
            }

            foreach (var member in MembersIn(method))
            {
                var owner = (member as Type ?? member.DeclaringType)?.FullName ?? string.Empty;
                owner = owner.Split('[')[0].Split('`')[0];
                var name = member is Type ? owner : $"{owner}.{member.Name}";
                if (!Harmless.Contains(owner) && Banned.Any(b => name.StartsWith(b, StringComparison.Ordinal)))
                {
                    yield return $"{writer.Name} → {name}";
                }
            }
        }
    }

    /// <summary>The methods, constructors, fields and types that the compiled code of a method names.</summary>
    private static IEnumerable<MemberInfo> MembersIn(MethodBase method)
    {
        var body = method.GetMethodBody()?.GetILAsByteArray() ?? Array.Empty<byte>();
        var ofType = method.DeclaringType is { IsGenericType: true } type ? type.GetGenericArguments() : null;
        var ofMethod = method.IsGenericMethod ? method.GetGenericArguments() : null;
        for (var at = 0; at < body.Length;)
        {
            var code = body[at] == 0xFE ? Codes[unchecked((short)(0xFE00 | body[at + 1]))] : Codes[body[at]];
            at += code.Size;
            if (code.OperandType is OperandType.InlineMethod or OperandType.InlineType or OperandType.InlineTok or OperandType.InlineField)
            {
                yield return method.Module.ResolveMember(BitConverter.ToInt32(body, at), ofType, ofMethod)!;
            }

            at += code.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(body, at)),
                _ => 4,
            };
        }
    }

    /// <summary>What an area must not do, in the ways it is easy to miss. Nothing of it is run.</summary>
    private static class Forbidden
    {
        public static Action<string> Hidden => File.Delete;

        public static async Task<object> Later(string path)
        {
            await Task.Yield();
            Directory.CreateDirectory(Path.Combine(path, "a"));
            return new[] { path }.Select(p => new FileInfo(p)).ToList();
        }

        public static void Outside()
        {
            using var client = new HttpClient();
            System.Diagnostics.Process.Start("x")?.Dispose();
        }
    }
}
