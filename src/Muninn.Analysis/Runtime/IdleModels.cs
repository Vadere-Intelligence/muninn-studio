namespace Muninn.Analysis.Runtime;

/// <summary>A model holder that can give back its memory (graphics memory first of all) when nobody has used it for a while.</summary>
public interface IIdleReleasable
{
    /// <summary>Frees the model when it is loaded, not in use and unused for at least <paramref name="idle"/>; true when something was freed.</summary>
    bool ReleaseIfIdle(TimeSpan idle);
}

/// <summary>
/// The interactive models (erase, select, upscale, slow motion) are loaded on first use and would otherwise stay on the graphics card until the
/// app exits, leaving no room for the analysis. Every holder registers here; the server starts a timer that frees what has been idle for
/// <see cref="IdleAfter"/>, and frees everything idle before an export or an analysis.
/// </summary>
public static class IdleModels
{
    private static readonly object Gate = new();
    private static readonly List<WeakReference<IIdleReleasable>> Holders = new();
    private static Timer? _timer;

    /// <summary>How long a model may stay loaded without being used.</summary>
    public static TimeSpan IdleAfter { get; set; } = TimeSpan.FromMinutes(3);

    public static void Register(IIdleReleasable holder)
    {
        lock (Gate)
        {
            Holders.RemoveAll(w => !w.TryGetTarget(out _));
            Holders.Add(new WeakReference<IIdleReleasable>(holder));
        }
    }

    /// <summary>
    /// Frees every registered model unused for at least <paramref name="idle"/> (zero: every model not in use right now), except <paramref name="keep"/>
    /// (the model about to run, so it is not loaded again). Returns how many were freed.
    /// </summary>
    public static int ReleaseIdle(TimeSpan idle, IIdleReleasable? keep = null)
    {
        List<IIdleReleasable> alive;
        lock (Gate)
        {
            alive = Holders.Select(w => w.TryGetTarget(out var h) ? h : null).OfType<IIdleReleasable>().ToList();
        }

        var freed = 0;
        foreach (var holder in alive)
        {
            if (ReferenceEquals(holder, keep))
            {
                continue;
            }

            try
            {
                if (holder.ReleaseIfIdle(idle))
                {
                    freed++;
                }
            }
            catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
            {
                // a holder that is shutting down
            }
        }

        return freed;
    }

    /// <summary>Starts the periodic check (once per process; the server calls it).</summary>
    public static void Start(TimeSpan? every = null)
    {
        lock (Gate)
        {
            var period = every ?? TimeSpan.FromSeconds(30);
            _timer ??= new Timer(_ => ReleaseIdle(IdleAfter), null, period, period);
        }
    }
}

/// <summary>One lazily loaded model that is freed after a while without use (see <see cref="IdleModels"/>); never while a lease is held.</summary>
public sealed class IdleModel<T> : IIdleReleasable
    where T : class, IDisposable
{
    private readonly object _gate = new();
    private readonly Func<T>? _createOnCpu;
    private readonly List<T> _retired = new();
    private Func<T> _create;
    private T? _value;
    private int _users;
    private long _lastUsed = Environment.TickCount64;

    /// <param name="create">Loads the model (on the graphics card when it can).</param>
    /// <param name="createOnCpu">Loads it on the processor: used by <see cref="Run{TResult}"/> when the card runs out of memory. Null = no such fallback.</param>
    public IdleModel(Func<T> create, Func<T>? createOnCpu = null)
    {
        _create = create;
        _createOnCpu = createOnCpu;
        IdleModels.Register(this);
    }

    /// <summary>True once the model was moved to the processor because the graphics card ran out of memory.</summary>
    public bool OnCpu { get; private set; }

    /// <summary>
    /// Runs <paramref name="work"/> with the model. When the graphics card runs out of memory (loading or running), the other idle models give
    /// their memory back and the work is tried again; when the card is still full, the model is loaded on the processor for good and the work is
    /// tried a last time, so the job finishes (slower) instead of failing.
    /// </summary>
    public TResult Run<TResult>(Func<T, TResult> work)
    {
        try
        {
            using var lease = Use();
            return work(lease.Value);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && Muninn.Core.Processing.Failures.IsGpuOutOfMemory(ex))
        {
            IdleModels.ReleaseIdle(TimeSpan.Zero, keep: this);
        }

        try
        {
            using var lease = Use();
            return work(lease.Value);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && _createOnCpu is not null && !OnCpu && Muninn.Core.Processing.Failures.IsGpuOutOfMemory(ex))
        {
            Console.Error.WriteLine($"[onnx] {typeof(T).Name}: no room on the graphics card, running on the CPU");
        }

        using (var lease = FallBackToCpu())
        {
            return work(lease.Value);
        }
    }

    /// <summary>
    /// From now on the model runs on the processor (see the constructor): the graphics card copy is freed as soon as nobody uses it. Returns a lease
    /// of the processor copy. Without a processor loader it is the same as <see cref="Use"/>.
    /// </summary>
    public Lease FallBackToCpu()
    {
        lock (_gate)
        {
            if (_createOnCpu is not null && !OnCpu)
            {
                OnCpu = true;
                _create = _createOnCpu;
                if (_value is not null)
                {
                    if (_users == 0)
                    {
                        _value.Dispose();
                    }
                    else
                    {
                        _retired.Add(_value);
                    }

                    _value = null;
                }
            }
        }

        return Use();
    }

    public bool Loaded
    {
        get
        {
            lock (_gate)
            {
                return _value is not null;
            }
        }
    }

    /// <summary>The model, loaded if needed, kept loaded until the lease is disposed.</summary>
    public Lease Use()
    {
        lock (_gate)
        {
            _value ??= _create();
            _users++;
            return new Lease(this, _value);
        }
    }

    public bool ReleaseIfIdle(TimeSpan idle)
    {
        // Never waits: a holder busy loading is not idle, and a model that frees the others while it loads must not wait for one that does the same.
        if (!Monitor.TryEnter(_gate))
        {
            return false;
        }

        try
        {
            if (_value is null || _users > 0 || Environment.TickCount64 - _lastUsed < idle.TotalMilliseconds)
            {
                return false;
            }

            _value.Dispose();
            _value = null;
            return true;
        }
        finally
        {
            Monitor.Exit(_gate);
        }
    }

    private void Return()
    {
        lock (_gate)
        {
            _users--;
            _lastUsed = Environment.TickCount64;
            if (_users == 0 && _retired.Count > 0)
            {
                foreach (var old in _retired)
                {
                    old.Dispose();
                }

                _retired.Clear();
            }
        }
    }

    /// <summary>Holds the model loaded while in scope.</summary>
    public sealed class Lease : IDisposable
    {
        private IdleModel<T>? _owner;

        internal Lease(IdleModel<T> owner, T value)
        {
            _owner = owner;
            Value = value;
        }

        public T Value { get; }

        public void Dispose()
        {
            Interlocked.Exchange(ref _owner, null)?.Return();
        }
    }
}
