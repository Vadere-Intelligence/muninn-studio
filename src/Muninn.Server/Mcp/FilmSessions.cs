using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Muninn.Core.Directing;
using Muninn.Core.Model;

namespace Muninn.Server.Mcp;

/// <summary>What an edit left: the film before it and after it, which are the same when nothing changed.</summary>
public sealed record EditedFilm(OpenFilm Was, OpenFilm Film, bool Changed);

/// <summary>A film as the server holds it.</summary>
/// <param name="Handle">The name the agent refers to it by; the same for the same file.</param>
/// <param name="Path">Its project file.</param>
/// <param name="Revision">Grows with every change, undo and redo included: an edit says which one it was made for.</param>
/// <param name="Json">The project, as the engine writes it.</param>
/// <param name="Unsaved">It has changes that are not in its file.</param>
/// <param name="ChangedOutside">Its file has been written by somebody else since it was opened here.</param>
public sealed record OpenFilm(string Handle, string Path, long Revision, JsonElement Json, Project Project, int UndoSteps, int RedoSteps, bool Unsaved, bool ChangedOutside)
{
    /// <summary>What the agent has written in it.</summary>
    public TypedTexts Typed { get; init; } = TypedTexts.None;

    /// <summary>What the film is, whatever process reads it: the text of <see cref="Json"/> may write the same letter in two ways.</summary>
    public string Fingerprint => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(Project, RpcJson.Options)));

    /// <summary>The section asked for by its number (from 1), or the only one.</summary>
    public Film Section(int? number)
    {
        var films = Project.Films;
        if (number is null && films.Count > 1)
        {
            throw AgentException.Say("section-needed", ("count", films.Count));
        }

        return number is null or >= 1 && (number ?? 1) <= films.Count ? films[(number ?? 1) - 1] : throw AgentException.Say("no-section");
    }

    /// <summary>A section as a project of its own, which is what the engine renders.</summary>
    public Project View(int? section)
    {
        return ProjectSections.View(Project, Section(section));
    }
}

/// <summary>
/// The films the agent has open, held here so that it never carries a project: it refers to a film by its handle, or by its file, and sends edits. Every step
/// is on disk (<c>agent/films/&lt;handle&gt;</c>), so the film and what can be undone are there after the client closes. The file of the film changes only
/// when it is saved.
/// </summary>
public sealed class FilmSessions
{
    /// <summary>Undo steps kept (the editor of the app keeps as many: <c>LIMIT</c> of <c>app/src/lib/edit.ts</c>).</summary>
    private const int MaxSteps = 100;

    /// <summary>
    /// Most of the undo, and of the redo, that is sent to be saved. The app saves 16 MB of both (<c>SAVED_HISTORY_BYTES</c> of <c>app/src/lib/projectFile.ts</c>);
    /// there is more here because the same step takes more in the files of this server, which write «ñ» with six letters.
    /// </summary>
    private const long MostHistoryBytes = 32L * 1024 * 1024;

    private static readonly TimeSpan ForgottenAfter = TimeSpan.FromDays(60);
    private static readonly Regex Handle = new("^film-[0-9a-f]{12}$", RegexOptions.Compiled);

    private readonly string _root;
    private readonly PathGate _gate;
    private readonly Engine _engine;
    private readonly RulesHost _rules;

    public FilmSessions(string stateDir, PathGate gate, Engine engine, RulesHost rules)
    {
        _root = StateFiles.PrivateFolder(Path.Combine(stateDir, "films"));
        _gate = gate;
        _engine = engine;
        _rules = rules;
    }

    /// <summary>Where each step is: the numbers of the files in the folder of the film, oldest first.</summary>
    private sealed record State(string Path, long Revision, long LastStep, List<long> Past, long Present, List<long> Future, long Saved, string FileStamp, Dictionary<string, List<string>>? Typed = null);

    public static bool IsHandle(string text)
    {
        return Handle.IsMatch(text);
    }

    public static string HandleFor(string path)
    {
        return "film-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..12];
    }

    /// <summary>The film as it is here, opened from its file the first time and whenever the file changed while there was nothing to lose here.</summary>
    public async Task<OpenFilm> OpenAsync(CheckedPath film, CancellationToken ct)
    {
        using var held = await HoldAsync(film, ct).ConfigureAwait(false);
        return Current(held.Folder, await LoadAsync(held, ct).ConfigureAwait(false));
    }

    /// <summary>
    /// An edit of a section by a rule of the app: the rule changes it, the engine validates it and fits its times (<c>project.update</c> or
    /// <c>project.retime</c>, as the rule says), and it is a step that can be undone.
    /// </summary>
    public async Task<EditedFilm> EditAsync(CheckedPath film, long revision, int? section, string rule, JsonElement args, CancellationToken ct)
    {
        using var held = await HoldAsync(film, ct).ConfigureAwait(false);
        var state = await LoadAsync(held, ct).ConfigureAwait(false);
        var before = Editable(held.Folder, state, revision);
        var id = before.Section(section).Id;
        var edit = await _rules.EditAsync(before.Json, id, rule, args, ct).ConfigureAwait(false);
        if (!edit.Changed)
        {
            return new EditedFilm(before, before, false);
        }

        var fitted = await FitAsync(_engine, edit, ct).ConfigureAwait(false);
        var (after, changed) = await _rules.PutBackAsync(before.Json, id, fitted, ct).ConfigureAwait(false);
        // what the engine worked out may be what there was: that is no step to undo
        return changed ? new EditedFilm(before, Push(held, state, after), true) : new EditedFilm(before, before, false);
    }

    /// <summary>
    /// An edit of several steps, or one that a method of the engine makes: <paramref name="change"/> works on a draft, and what it leaves is one step that can be
    /// undone. The film is not held meanwhile, for it may take minutes: if somebody edits it in between, that stays and this fails.
    /// </summary>
    public async Task<EditedFilm> EditAsync(CheckedPath film, long revision, Func<FilmDraft, Task> change, CancellationToken ct)
    {
        OpenFilm before;
        using (var held = await HoldAsync(film, ct).ConfigureAwait(false))
        {
            before = Editable(held.Folder, await LoadAsync(held, ct).ConfigureAwait(false), revision);
        }

        var draft = new FilmDraft(before, _rules, _engine);
        await change(draft).ConfigureAwait(false);
        if (!await _rules.ChangedAsync(before.Json, draft.Json, ct).ConfigureAwait(false))
        {
            return new EditedFilm(before, before, false);
        }

        using var again = await HoldAsync(film, ct).ConfigureAwait(false);
        var state = await LoadAsync(again, ct).ConfigureAwait(false);
        Editable(again.Folder, state, revision);
        return new EditedFilm(before, Push(again, state, draft.Json), true);
    }

    /// <summary>Something the rules of the app know, about a section of a film or, without one, about the app. Nothing changes.</summary>
    public Task<JsonElement> ReadAsync(string name, OpenFilm? film, int? section, object args, CancellationToken ct)
    {
        var given = JsonSerializer.SerializeToNode(args, args.GetType(), AgentJson.Rule)!.AsObject();
        if (film?.Typed.Texts is { Count: > 0 } typed)
        {
            given["typed"] = JsonSerializer.SerializeToNode(typed);
        }

        return _rules.ReadAsync(name, film?.Json, film?.Section(section).Id, JsonSerializer.SerializeToElement(given), ct);
    }

    public async Task<OpenFilm> UndoAsync(CheckedPath film, long revision, CancellationToken ct)
    {
        using var held = await HoldAsync(film, ct).ConfigureAwait(false);
        var state = await LoadAsync(held, ct).ConfigureAwait(false);
        RunningAction.Require(AgentEffect.Edits, nameof(UndoAsync));
        RequireEditable(state.Path, state.Revision, revision);
        if (state.Past.Count == 0)
        {
            throw AgentException.Say("nothing-to-undo");
        }

        var (last, step) = await StepToGoToAsync(held, state, state.Past[^1], ct).ConfigureAwait(false);
        return Current(held.Folder, held.Edit(state with { Revision = state.Revision + 1, LastStep = last, Past = state.Past[..^1], Present = step, Future = state.Future.Prepend(state.Present).ToList() }));
    }

    public async Task<OpenFilm> RedoAsync(CheckedPath film, long revision, CancellationToken ct)
    {
        using var held = await HoldAsync(film, ct).ConfigureAwait(false);
        var state = await LoadAsync(held, ct).ConfigureAwait(false);
        RunningAction.Require(AgentEffect.Edits, nameof(RedoAsync));
        RequireEditable(state.Path, state.Revision, revision);
        if (state.Future.Count == 0)
        {
            throw AgentException.Say("nothing-to-redo");
        }

        var (last, step) = await StepToGoToAsync(held, state, state.Future[0], ct).ConfigureAwait(false);
        return Current(held.Folder, held.Edit(state with { Revision = state.Revision + 1, LastStep = last, Past = state.Past.Append(state.Present).ToList(), Present = step, Future = state.Future[1..] }));
    }

    /// <summary>A step to undo or to do again, looked at before it is kept: one that cannot be opened would leave the film there for good.</summary>
    private async Task<(long LastStep, long Step)> StepToGoToAsync(Held held, State state, long step, CancellationToken ct)
    {
        var (json, project) = ReadStep(held.Folder, step);
        _gate.CheckMedia(project);
        if (await PutTogetherAsync(json, project, ct).ConfigureAwait(false) is not { } made)
        {
            return (state.LastStep, step);
        }

        var next = held.Wrote(state.LastStep + 1);
        StateFiles.Write(StepPath(held.Folder, next), made.GetRawText());
        return (next, next);
    }

    /// <summary>
    /// The film put together, or null when it is so already. The app writes a film while the engine is still putting it together on other songs or scenes, and so do its
    /// undo steps (<see cref="Retimer.Settled"/>). As when Muninn opens it, it is fitted now, and if that cannot be done (a song that is gone) at least what is over its
    /// scenes goes with them.
    /// </summary>
    private async Task<JsonElement?> PutTogetherAsync(JsonElement film, Project project, CancellationToken ct)
    {
        JsonElement? made = null;
        foreach (var section in project.Films.Where(f => !Retimer.Settled(f)))
        {
            if (await FitOrSettleAsync(ProjectSections.View(project, section), section, ct).ConfigureAwait(false) is { } fitted)
            {
                made = (await _rules.PutBackAsync(made ?? film, section.Id, fitted, ct).ConfigureAwait(false)).Document;
            }
        }

        return made;
    }

    private async Task<JsonElement?> FitOrSettleAsync(Project view, Film section, CancellationToken ct)
    {
        try
        {
            var unread = section.Tracks.Audio.Any(t => t.Kind == AudioTrackKind.Music && t.Songs.Any(s => s.Duration <= 0));
            var fitted = (await _engine.CallAsync("project.update", new { project = view, includePlan = false, newMusic = unread }, null, ct).ConfigureAwait(false)).GetProperty("project");
            _gate.CheckMedia(fitted.Deserialize<Project>(RpcJson.Options)!);
            return fitted;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ServerLog.Write("agent: a film left halfway could not be fitted", null, ex);
            var settled = Retimer.Settle(view);
            return ReferenceEquals(settled, view) ? null : JsonSerializer.SerializeToElement(settled, RpcJson.Options);
        }
    }

    /// <summary>Writes the film over its own file, with its undo steps, as the app does. The person has been asked before.</summary>
    public async Task<OpenFilm> SaveAsync(CheckedPath film, long revision, CancellationToken ct)
    {
        using var held = await HoldAsync(film, ct).ConfigureAwait(false);
        var state = await LoadAsync(held, ct).ConfigureAwait(false);
        var current = Current(held.Folder, state);
        RequireSavable(current, revision);
        await WriteAsync(held.Folder, state, current, state.Path, ct).ConfigureAwait(false);
        return Current(held.Folder, held.Store(state with { Saved = state.Present, FileStamp = Stamp(state.Path) }));
    }

    /// <summary>The film in a new file, which is another film from then on; the first one stays as it was.</summary>
    public async Task<OpenFilm> SaveAsAsync(CheckedPath film, CheckedPath target, CancellationToken ct)
    {
        OpenFilm current;
        using (var held = await HoldAsync(film, ct).ConfigureAwait(false))
        {
            var state = await LoadAsync(held, ct).ConfigureAwait(false);
            current = Current(held.Folder, state);
            await PublishAsync(target, part => WriteAsync(held.Folder, state, current, part, ct)).ConfigureAwait(false);
        }

        using var other = await HoldAsync(target, ct).ConfigureAwait(false);
        return Current(other.Folder, other.Store(await LoadAsync(other, ct).ConfigureAwait(false) with { Typed = current.Typed.Texts }));
    }

    /// <summary>A copy with the photos, videos and songs inside, in the folder of a job. The film goes on in its own file.</summary>
    public async Task CopyWithMediaAsync(CheckedPath film, string target, Action<string, JsonElement> notify, CancellationToken ct)
    {
        string folder;
        State state;
        OpenFilm current;
        using (var held = await HoldAsync(film, ct).ConfigureAwait(false))
        {
            folder = held.Folder;
            state = await LoadAsync(held, ct).ConfigureAwait(false);
            current = Current(folder, state);
        }

        // it may take minutes, and the film can be edited meanwhile: its steps stay where they are
        await WriteAsync(folder, state, current, target, ct, notify, media: true).ConfigureAwait(false);
    }

    /// <summary>Puts a new film in its file (never over another one) and opens it.</summary>
    public async Task<OpenFilm> CreateAsync(Project project, CheckedPath target, CancellationToken ct)
    {
        _gate.CheckMedia(project);
        await PublishAsync(target, part =>
        {
            _gate.RequireWritable(part, nameof(CreateAsync));
            ProjectPackage.Save(project, part, new PackageSaveOptions { CacheDir = _engine.CacheDir, Cancellation = ct });
            return Task.CompletedTask;
        }).ConfigureAwait(false);
        return await OpenAsync(target, ct).ConfigureAwait(false);
    }

    /// <summary>Whether an edit thought for a revision can go in: that is still the last one, and Muninn does not have the film open.</summary>
    public static void RequireEditable(OpenFilm film, long revision)
    {
        RequireEditable(film.Path, film.Revision, revision);
    }

    private static void RequireEditable(string path, long last, long revision)
    {
        if (last != revision)
        {
            throw new AgentException("revision-changed", Muninn.Core.Localization.Loc.T("mcp.error.revision-changed", ("revision", last))) { Details = new { revision = last } };
        }

        if (AppMethods.IsProjectLocked(path))
        {
            throw AgentException.Say("film-in-use", ("path", path));
        }
    }

    /// <summary>Whether the film can be written over its file without losing what somebody else did to it. It is asked before the person is.</summary>
    public static void RequireSavable(OpenFilm film, long revision)
    {
        RequireEditable(film, revision);
        if (film.ChangedOutside)
        {
            throw AgentException.Say("changed-on-disk", ("path", film.Path));
        }
    }

    /// <summary>Forgets the films nobody has touched for two months and that have nothing unsaved.</summary>
    public void Prune()
    {
        foreach (var folder in Directory.EnumerateDirectories(_root))
        {
            var file = StatePath(folder);
            if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > ForgottenAfter && StateFiles.Read<State>(file) is { } state && state.Saved == state.Present)
            {
                AppMethods.DeleteQuietly(folder);
            }
        }
    }

    /// <summary>Writes a file under another name in the same folder and gives it its name only when it is whole and the name is still free.</summary>
    internal static async Task PublishAsync(string target, Func<string, Task> write)
    {
        var folder = Path.Combine(Path.GetDirectoryName(target)!, $".muninn-{Guid.NewGuid().ToString("N")[..8]}");
        // beside the target and not inside the folder: a film writes the places of its files as seen from its own
        var part = folder + Path.GetExtension(target);
        try
        {
            await write(part).ConfigureAwait(false);
            MoveToNew(part, target);
        }
        finally
        {
            File.Delete(part);
        }
    }

    /// <summary>Moves a finished file to its name; one that has appeared there meanwhile stays.</summary>
    internal static void MoveToNew(string from, string to)
    {
        RunningAction.Require(AgentEffect.MakesFiles, nameof(MoveToNew));
        if (PathGate.Exists(to))
        {
            throw AgentException.Say("already-exists", ("path", to));
        }

        try
        {
            File.Move(from, to, overwrite: false);
            if (!JobFolder.IsStaging(to))
            {
                RunningAction.Did(to);
            }
        }
        catch (IOException) when (File.Exists(from) && PathGate.Exists(to))
        {
            throw AgentException.Say("already-exists", ("path", to));
        }
    }

    /// <summary>
    /// A film nobody else can touch meanwhile. After an edit it stays so until the action has its answer (<see cref="RunningAction"/>), and the same action
    /// finds here the film as it has left it.
    /// </summary>
    private sealed class Held(string folder, string? path, FileStream locked) : IDisposable, IHeldEdit
    {
        private readonly List<long> _steps = new();
        private bool _waits;

        public string Folder => folder;

        public string? Path => path;

        /// <summary>The film with the edits that nobody has been told of yet.</summary>
        public State? Edited { get; private set; }

        /// <summary>The number of a step that has been written for the edit that comes next.</summary>
        public long Wrote(long step)
        {
            _steps.Add(step);
            return step;
        }

        public State Edit(State state)
        {
            if (!RunningAction.Hold(folder, this))
            {
                return Store(state);
            }

            (Edited, _waits) = (state, true);
            return state;
        }

        /// <summary>Writes the state, and then takes away the steps nothing points at.</summary>
        public State Store(State state)
        {
            StateFiles.Write(StatePath(folder), state);
            // from here on it is so, whatever happens to the files that are left over
            Edited = null;
            _steps.Clear();
            var kept = state.Past.Concat(state.Future).Append(state.Present).Append(state.Saved).Select(s => StepPath(folder, s)).ToHashSet(StringComparer.Ordinal);
            foreach (var file in Directory.EnumerateFiles(folder, "step-*.json").Where(f => !kept.Contains(f)).ToList())
            {
                Muninn.Core.Pipeline.OutputFiles.TryDelete(file);
            }

            return state;
        }

        public void Keep()
        {
            if (Edited is { } state)
            {
                Store(state);
            }

            Release();
        }

        public void Forget()
        {
            _steps.ForEach(s => Muninn.Core.Pipeline.OutputFiles.TryDelete(StepPath(folder, s)));
            Release();
        }

        public void Dispose()
        {
            if (!_waits)
            {
                locked.Dispose();
            }
        }

        private void Release()
        {
            (Edited, _waits) = (null, false);
            locked.Dispose();
        }
    }

    private async Task<Held> HoldAsync(string film, CancellationToken ct)
    {
        var isHandle = IsHandle(film);
        var folder = Path.Combine(_root, isHandle ? film : HandleFor(film));
        if (isHandle && !File.Exists(StatePath(folder)))
        {
            throw AgentException.Say("unknown-film", ("film", film));
        }

        if (RunningAction.EditOf(folder) is Held mine)
        {
            return mine;
        }

        Directory.CreateDirectory(folder);
        return new Held(folder, isHandle ? null : film, await StateFiles.LockAsync(Path.Combine(folder, "lock"), ct).ConfigureAwait(false));
    }

    private async Task<State> LoadAsync(Held held, CancellationToken ct)
    {
        var state = held.Edited ?? StateFiles.Read<State>(StatePath(held.Folder));
        var path = state?.Path ?? held.Path ?? throw AgentException.Say("unknown-film", ("film", Path.GetFileName(held.Folder)));
        // what was allowed when it was opened may not be any more: the configuration of today decides
        if (_gate.Film(path) != path)
        {
            throw AgentException.Say("path-not-allowed", ("path", Untrusted.Text(path, 300)));
        }

        var stamp = Stamp(path);
        if (state is not null && File.Exists(StepPath(held.Folder, state.Present)) && (state.FileStamp == stamp || state.Saved != state.Present))
        {
            return state;
        }

        return await OpenFileAsync(held, path, stamp, state, ct).ConfigureAwait(false);
    }

    /// <summary>Reads the film from its file, with the undo steps it was saved with.</summary>
    private async Task<State> OpenFileAsync(Held held, string path, string stamp, State? before, CancellationToken ct)
    {
        Project project;
        string? history = null;
        var guarded = new GuardedOpening(_gate.MayLook);
        try
        {
            if (ProjectPackage.OpensAsPackage(path))
            {
                var package = ProjectPackage.Open(path, _engine.CacheDir, guarded: guarded);
                if (package.HasMediaInside)
                {
                    // the agent cannot take them out: they go into folders of the person
                    throw AgentException.Say("film-packed", ("path", Untrusted.Text(path, 300)));
                }

                (project, history) = (package.Project, package.HistoryJson);
            }
            else
            {
                project = ProjectStore.LoadWithRecovery(path, guarded).Project;
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or ArgumentException)
        {
            throw ErrorCatalog.Error(ErrorCatalog.ProjectCode(ex), path, ex.Message);
        }

        _gate.CheckMedia(project);
        project = Retimer.Adopt(ProjectSections.Normalize(project));
        var present = JsonSerializer.SerializeToElement(project, RpcJson.Options);
        IReadOnlyList<JsonElement> past = Array.Empty<JsonElement>();
        IReadOnlyList<JsonElement> future = Array.Empty<JsonElement>();
        if (history is not null)
        {
            using var kept = JsonDocument.Parse(history);
            (past, future) = await _rules.UnpackHistoryAsync(present, kept.RootElement, ct).ConfigureAwait(false);
            // a step from outside the allowed folders is only refused if somebody goes back to it, but saving looks at the files of all of them
            past = past.Reverse().TakeWhile(CanBeKept).Reverse().ToList();
            future = future.TakeWhile(CanBeKept).ToList();
        }

        var last = before?.LastStep ?? 0;
        long Keep(JsonElement step)
        {
            StateFiles.Write(StepPath(held.Folder, ++last), step.GetRawText());
            return last;
        }

        var steps = past.Select(Keep).ToList();
        var now = Keep(present);
        var ahead = future.Select(Keep).ToList();
        var saved = now;
        if (await PutTogetherAsync(present, project, ct).ConfigureAwait(false) is { } made)
        {
            now = Keep(made);
        }

        var typed = before is null && RunningAction.HasWritten(path) ? TypedTexts.None.After(null, project, RunningAction.Given).Texts : before?.Typed;
        return held.Store(new State(path, (before?.Revision ?? 0) + 1, last, steps, now, ahead, saved, stamp, typed));
    }

    private bool CanBeKept(JsonElement step)
    {
        return _gate.MayName(step.Deserialize<Project>(RpcJson.Options)!);
    }

    /// <summary>The film, once it is sure that an edit made for <paramref name="revision"/> can go in.</summary>
    private OpenFilm Editable(string folder, State state, long revision)
    {
        var film = Current(folder, state);
        RequireEditable(film, revision);
        return film;
    }

    private OpenFilm Current(string folder, State state)
    {
        var (json, project) = ReadStep(folder, state.Present);
        _gate.CheckMedia(project);
        return new OpenFilm(Path.GetFileName(folder), state.Path, state.Revision, json, project, state.Past.Count, state.Future.Count, state.Saved != state.Present, state.FileStamp != Stamp(state.Path)) { Typed = new TypedTexts(state.Typed) };
    }

    private static (JsonElement Json, Project Project) ReadStep(string folder, long step)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(StepPath(folder, step)));
        var json = document.RootElement.Clone();
        return (json, json.Deserialize<Project>(RpcJson.Options)!);
    }

    /// <summary>What the engine leaves of an edit of a section: it validates it and fits its times, as the rule says.</summary>
    internal static async Task<JsonElement> FitAsync(Engine engine, RuleEdit edit, CancellationToken ct)
    {
        var kind = edit.Step.GetProperty("kind").GetString();
        if (kind == "none")
        {
            return edit.View;
        }

        var parameters = new Dictionary<string, object?> { ["project"] = edit.View, ["includePlan"] = false };
        // the options go as the rule gives them: one that the engine learns tomorrow needs nothing here
        var options = kind == "update" ? (edit.Step.TryGetProperty("options", out var o) ? o : default) : edit.Step;
        if (options.ValueKind == JsonValueKind.Object)
        {
            foreach (var option in options.EnumerateObject().Where(p => p.Name != "kind"))
            {
                parameters[option.Name] = option.Value;
            }
        }

        var reply = await engine.CallAsync(kind == "update" ? "project.update" : "project.retime", parameters, null, ct).ConfigureAwait(false);
        return reply.GetProperty("project");
    }

    private OpenFilm Push(Held held, State state, JsonElement next)
    {
        RunningAction.Require(AgentEffect.Edits, "an edit");
        // read before it is kept: a film with a file outside the allowed folders never becomes a step
        var project = next.Deserialize<Project>(RpcJson.Options)!;
        _gate.CheckMedia(project);
        var typed = new TypedTexts(state.Typed).After(ReadStep(held.Folder, state.Present).Project, project, RunningAction.Given).Texts;
        var step = state.LastStep + 1;
        StateFiles.Write(StepPath(held.Folder, held.Wrote(step)), next.GetRawText());
        return Current(held.Folder, held.Edit(state with { Revision = state.Revision + 1, LastStep = step, Past = state.Past.Append(state.Present).TakeLast(MaxSteps).ToList(), Present = step, Future = new List<long>(), Typed = typed }));
    }

    private async Task WriteAsync(string folder, State state, OpenFilm film, string target, CancellationToken ct, Action<string, JsonElement>? notify = null, bool media = false)
    {
        // the design beside the film goes into the file, and it may be a link to something else
        var cover = ProjectPackage.CoverPathFor(state.Path);
        if (PathGate.Exists(cover) && !_gate.MayLook(cover))
        {
            throw AgentException.Say("path-not-allowed", ("path", Untrusted.Text(cover, 300)));
        }

        var past = Nearest(folder, state.Past.AsEnumerable().Reverse());
        past.Reverse();
        var history = await _rules.PackHistoryAsync(past, film.Json, Nearest(folder, state.Future), ct).ConfigureAwait(false);
        try
        {
            await _engine.CallAsync("project.save", new { path = target, project = film.Json, history, source = state.Path, includeMedia = media, copy = media }, notify, ct).ConfigureAwait(false);
        }
        finally
        {
            await _engine.CallAsync("project.close", new { }, null, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>The nearest steps, as many as could be saved: which ones are is the rule's to say, and the rest would only be sent to be thrown away.</summary>
    private static List<JsonElement> Nearest(string folder, IEnumerable<long> steps)
    {
        var bytes = 0L;
        return steps.TakeWhile(s => (bytes += new FileInfo(StepPath(folder, s)).Length) <= MostHistoryBytes).Select(s => ReadStep(folder, s).Json).ToList();
    }

    private static string Stamp(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? $"{file.Length}:{file.LastWriteTimeUtc.Ticks}" : "missing";
    }

    private static string StatePath(string folder)
    {
        return Path.Combine(folder, "film.json");
    }

    private static string StepPath(string folder, long step)
    {
        return Path.Combine(folder, $"step-{step}.json");
    }
}
