namespace Muninn.Analysis.Erase.Video;

/// <summary>Random access to the full-size RGB frames of the range being cleaned.</summary>
public interface IFrameStore
{
    int Count { get; }

    int Width { get; }

    int Height { get; }

    /// <summary>The frame as <c>Width x Height</c> RGB bytes. The caller must not change it.</summary>
    byte[] Read(int index);
}

/// <summary>Frames held in memory (tests and short clips).</summary>
public sealed class MemoryFrameStore : IFrameStore
{
    private readonly IReadOnlyList<byte[]> _frames;

    public MemoryFrameStore(int width, int height, IReadOnlyList<byte[]> frames)
    {
        Width = width;
        Height = height;
        _frames = frames;
    }

    public int Count => _frames.Count;

    public int Width { get; }

    public int Height { get; }

    public byte[] Read(int index)
    {
        return _frames[index];
    }
}

/// <summary>Raw RGB frames one after another in a file on disk (what ffmpeg writes with <c>-f rawvideo -pix_fmt rgb24</c>), so a long clip does not have to fit in memory.</summary>
public sealed class RawFrameStore : IFrameStore, IDisposable
{
    private readonly FileStream _file;
    private readonly object _gate = new();

    public RawFrameStore(string path, int width, int height, int count)
    {
        Width = width;
        Height = height;
        Count = count;
        _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
    }

    public int Count { get; }

    public int Width { get; }

    public int Height { get; }

    public byte[] Read(int index)
    {
        var size = Width * Height * 3;
        var data = new byte[size];
        lock (_gate)
        {
            _file.Seek((long)index * size, SeekOrigin.Begin);
            _file.ReadExactly(data, 0, size);
        }

        return data;
    }

    public void Dispose()
    {
        _file.Dispose();
    }
}

/// <summary>Two stores one after the other (the frames of the range, then the extra frames of the rest of the source).</summary>
public sealed class ConcatFrameStore : IFrameStore
{
    private readonly IFrameStore _first;
    private readonly IFrameStore _second;

    public ConcatFrameStore(IFrameStore first, IFrameStore second)
    {
        _first = first;
        _second = second;
    }

    public int Count => _first.Count + _second.Count;

    public int Width => _first.Width;

    public int Height => _first.Height;

    public byte[] Read(int index)
    {
        return index < _first.Count ? _first.Read(index) : _second.Read(index - _first.Count);
    }
}
