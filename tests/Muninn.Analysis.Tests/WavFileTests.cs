using System.Text;
using Muninn.Analysis.Audio;
using Xunit;

namespace Muninn.Analysis.Tests;

/// <summary>Damaged WAV headers end with an error, never hang or divide by zero.</summary>
public sealed class WavFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "muninn-wav-" + Guid.NewGuid().ToString("N"));

    public WavFileTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        TestFiles.DeleteDirectory(_dir);
    }

    private string Write(params (string Id, int Size, byte[] Body)[] chunks)
    {
        using var memory = new MemoryStream();
        using (var w = new BinaryWriter(memory, Encoding.ASCII, leaveOpen: true))
        {
            w.Write(Encoding.ASCII.GetBytes("RIFF"));
            w.Write(0);
            w.Write(Encoding.ASCII.GetBytes("WAVE"));
            foreach (var (id, size, body) in chunks)
            {
                w.Write(Encoding.ASCII.GetBytes(id));
                w.Write(size);
                w.Write(body);
            }
        }

        var path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".wav");
        File.WriteAllBytes(path, memory.ToArray());
        return path;
    }

    [Theory]
    [InlineData(-8)]
    [InlineData(-9)]
    public void ANegativeChunkSizeIsAnError(int size)
    {
        var path = Write(("LIST", size, new byte[16]), ("data", 4, new byte[4]));
        var read = Task.Run(() => WavFile.Read(path));
        Assert.True(Task.WaitAny(new Task[] { read }, TimeSpan.FromSeconds(10)) == 0, "the reader must not loop for ever");
        Assert.Throws<InvalidDataException>(() => read.GetAwaiter().GetResult());
    }

    [Fact]
    public void DataBeforeItsFormatIsAnError()
    {
        var path = Write(("data", 8, new byte[8]));
        Assert.Throws<InvalidDataException>(() => WavFile.Read(path));
    }
}
