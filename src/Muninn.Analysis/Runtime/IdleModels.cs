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
    private readonly Func<T> _create;
    private T? _value;
    private int _users;
    private long _lastUsed = Environment.TickCount64;

    public IdleModel(Func<T> create)
    {
        _create = create;
        IdleModels.Register(this);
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
        lock (_gate)
        {
            if (_value is null || _users > 0 || Environment.TickCount64 - _lastUsed < idle.TotalMilliseconds)
            {
                return false;
            }

            _value.Dispose();
            _value = null;
            return true;
        }
    }

    private void Return()
    {
        lock (_gate)
        {
            _users--;
            _lastUsed = Environment.TickCount64;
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
