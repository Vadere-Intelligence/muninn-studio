namespace Muninn.Server.Mcp;

/// <summary>
/// The action that is running, wherever the code is: what reaches the disk or the engine asks here whether the action said it would do that. An action that
/// does more than it declares is a mistake of whoever wrote it, and it is stopped before it does it. It also knows what has been done so far: the edits of
/// films wait here until the answer is written, so that the agent is never told that something failed when the film has changed.
/// </summary>
internal sealed class RunningAction : IDisposable
{
    private static readonly AsyncLocal<RunningAction?> Current = new();

    private readonly string _name;
    private readonly AgentEffect _effect;
    private readonly RunningAction? _before;
    private readonly Dictionary<string, IHeldEdit> _edits = new(StringComparer.Ordinal);
    private readonly List<string> _written = new();
    private readonly IReadOnlySet<string> _given;
    private bool _changed;

    private RunningAction(string name, AgentEffect effect, IReadOnlySet<string>? given, RunningAction? before)
    {
        _given = given ?? new HashSet<string>();
        _name = name;
        _effect = effect;
        _before = before;
    }

    /// <summary>It has done something that stays, whatever happens next: a file, a change in the library, a disc.</summary>
    public bool HasDone => _changed || Written.Count > 0;

    /// <summary>The files it has written and has not taken away again.</summary>
    public IReadOnlyList<string> Written => _written.Where(PathGate.Exists).ToList();

    /// <summary>From here on, and in everything that is called from here, this action is running. While it is only planned, it reads.</summary>
    /// <param name="given">The texts of its arguments (<see cref="TypedTexts.Given"/>).</param>
    public static RunningAction Enter(string name, AgentEffect effect, IReadOnlySet<string>? given = null)
    {
        return Current.Value = new RunningAction(name, effect, given, Current.Value);
    }

    /// <summary>The texts the agent gave to the action that is running.</summary>
    public static IReadOnlySet<string> Given => Current.Value?._given ?? new HashSet<string>();

    /// <summary>Whether the action that is running has written this file.</summary>
    public static bool HasWritten(string file)
    {
        return Current.Value?._written.Contains(file) == true;
    }

    /// <summary>The edit of a film that this action has made and that nobody has been told of yet.</summary>
    public static IHeldEdit? EditOf(string film)
    {
        return Current.Value?._edits.GetValueOrDefault(film);
    }

    /// <summary>Leaves an edit for <see cref="Commit"/>. False when no action is running: there is no answer to wait for.</summary>
    public static bool Hold(string film, IHeldEdit edit)
    {
        if (Current.Value is not { } running)
        {
            return false;
        }

        running._edits[film] = edit;
        return true;
    }

    /// <summary>Something has been done that cannot be taken back by forgetting it. An error from here on has to say so.</summary>
    /// <param name="file">The file that is there now, if that is what it was.</param>
    public static void Did(string? file = null)
    {
        if (Current.Value is { } running)
        {
            if (file is null)
            {
                running._changed = true;
            }
            else if (!running._written.Contains(file))
            {
                running._written.Add(file);
            }
        }
    }

    /// <summary>The answer is ready: the edits are kept.</summary>
    public void Commit()
    {
        foreach (var (film, edit) in _edits.ToList())
        {
            edit.Keep();
            _edits.Remove(film);
        }
    }

    /// <summary>The action ends. What was not committed never happened.</summary>
    public void Dispose()
    {
        Current.Value = _before;
        foreach (var edit in _edits.Values)
        {
            edit.Forget();
        }

        _edits.Clear();
    }

    /// <summary>Stops an action that is about to do something it has not declared. Without an action, only looking is allowed.</summary>
    /// <param name="what">What it is about to do, for whoever wrote it.</param>
    public static void Require(AgentEffect effect, string what)
    {
        var (name, declared) = Current.Value is { } running ? (running._name, running._effect) : ("Nobody", AgentEffect.Reads);
        if (!Covers(declared, effect))
        {
            throw new InvalidOperationException($"{name} may only do what {declared} says (and nothing but look while it is planned), and {what} needs {effect}. Declare the true effect, or do it in the work of the plan.");
        }
    }

    /// <summary>
    /// Whether an action that declares one effect may do something that has another. What the person said yes to covers the new files it needs, but never something
    /// that cannot be taken back: that has to be declared as it is.
    /// </summary>
    internal static bool Covers(AgentEffect declared, AgentEffect done)
    {
        return declared == done || done switch
        {
            AgentEffect.Reads => true,
            AgentEffect.Edits => declared is not AgentEffect.StopsJob and not AgentEffect.Reads,
            AgentEffect.Reversible or AgentEffect.MakesFiles => declared.Asks() && declared is not AgentEffect.PowersOff,
            AgentEffect.MakesDisc => declared is AgentEffect.Overwrites,
            AgentEffect.Overwrites => declared is AgentEffect.ChangesOutside,
            _ => false,
        };
    }
}

/// <summary>An edit that waits for the answer of its action (<see cref="RunningAction.Commit"/>).</summary>
internal interface IHeldEdit
{
    void Keep();

    void Forget();
}
