namespace Photostory.Core.Directing;

/// <summary>Seeded mulberry32 PRNG: identical output for the same seed on every platform.</summary>
public sealed class Prng
{
    private uint _state;

    public Prng(long seed)
    {
        _state = unchecked((uint)(seed ^ (seed >> 32)));
    }

    public uint NextUInt()
    {
        unchecked
        {
            _state += 0x6D2B79F5u;
            var t = _state;
            t = (t ^ (t >> 15)) * (t | 1u);
            t ^= t + ((t ^ (t >> 7)) * (t | 61u));
            return t ^ (t >> 14);
        }
    }

    /// <summary>Uniform double in [0, 1).</summary>
    public double NextDouble()
    {
        return NextUInt() / 4294967296.0;
    }

    public double NextDouble(double min, double max)
    {
        return min + (NextDouble() * (max - min));
    }

    /// <summary>Uniform integer in [min, max] (both inclusive).</summary>
    public int NextInt(int min, int max)
    {
        if (max <= min)
        {
            return min;
        }

        return min + (int)(NextDouble() * (max - min + 1));
    }

    public T Pick<T>(IReadOnlyList<T> items)
    {
        return items[NextInt(0, items.Count - 1)];
    }
}
