using System.Text;

namespace Muninn.Analysis.Audio;

/// <summary>Reads and writes the small PCM files the sound separation works with (16-bit and float WAV, and raw float32 from ffmpeg).</summary>
public static class WavFile
{
    /// <summary>Writes planar float samples (-1..1, clipped) as a 16-bit PCM WAV.</summary>
    public static void Write16(string path, float[][] channels, int sampleRate)
    {
        var count = channels.Length;
        var length = channels[0].Length;
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
        using var w = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: false);
        var dataBytes = length * count * 2;
        w.Write(Encoding.ASCII.GetBytes("RIFF"));
        w.Write(36 + dataBytes);
        w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        w.Write(16);
        w.Write((short)1);
        w.Write((short)count);
        w.Write(sampleRate);
        w.Write(sampleRate * count * 2);
        w.Write((short)(count * 2));
        w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data"));
        w.Write(dataBytes);
        var buffer = new byte[4096 * count * 2];
        for (var from = 0; from < length; from += 4096)
        {
            var n = Math.Min(4096, length - from);
            var o = 0;
            for (var i = 0; i < n; i++)
            {
                for (var c = 0; c < count; c++)
                {
                    var v = (short)Math.Clamp((int)MathF.Round(channels[c][from + i] * 32767f), -32768, 32767);
                    buffer[o++] = (byte)(v & 0xff);
                    buffer[o++] = (byte)((v >> 8) & 0xff);
                }
            }

            w.Write(buffer, 0, o);
        }
    }

    /// <summary>Reads a 16-bit PCM or 32-bit float WAV into planar floats.</summary>
    public static (float[][] Channels, int SampleRate) Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var channels = 0;
        var rate = 0;
        var bits = 0;
        var format = 0;
        var pos = 12;
        while (pos + 8 <= bytes.Length)
        {
            var id = Encoding.ASCII.GetString(bytes, pos, 4);
            var size = BitConverter.ToInt32(bytes, pos + 4);
            if (size < 0 && id != "data")
            {
                // a damaged chunk size would never move on (or move backwards)
                throw new InvalidDataException("The WAV file is damaged.");
            }

            if (id == "fmt ")
            {
                if (pos + 24 > bytes.Length)
                {
                    throw new InvalidDataException("The WAV file is damaged.");
                }

                format = BitConverter.ToInt16(bytes, pos + 8);
                channels = BitConverter.ToInt16(bytes, pos + 10);
                rate = BitConverter.ToInt32(bytes, pos + 12);
                bits = BitConverter.ToInt16(bytes, pos + 22);
            }
            else if (id == "data")
            {
                if (channels <= 0 || bits < 8 || rate <= 0)
                {
                    // data before its format, or a format with no channels: nothing to divide by
                    throw new InvalidDataException("The WAV file is damaged.");
                }

                var available = Math.Min(size < 0 ? int.MaxValue : size, bytes.Length - pos - 8);
                var bytesPerSample = bits / 8;
                var frames = available / (bytesPerSample * channels);
                var result = new float[channels][];
                for (var c = 0; c < channels; c++)
                {
                    result[c] = new float[frames];
                }

                var o = pos + 8;
                for (var i = 0; i < frames; i++)
                {
                    for (var c = 0; c < channels; c++)
                    {
                        if (format == 3 && bits == 32)
                        {
                            result[c][i] = BitConverter.ToSingle(bytes, o);
                        }
                        else if (bits == 16)
                        {
                            result[c][i] = BitConverter.ToInt16(bytes, o) / 32768f;
                        }
                        else
                        {
                            throw new NotSupportedException($"WAV format {format} with {bits} bits is not supported.");
                        }

                        o += bytesPerSample;
                    }
                }

                return (result, rate);
            }

            pos += 8 + size + (size & 1);
            if (pos < 0)
            {
                break;
            }
        }

        throw new InvalidDataException("No audio data in the WAV file.");
    }

    /// <summary>Reads interleaved float32 little-endian samples (<c>ffmpeg -f f32le</c>) into planar floats (streamed in pieces, so the file size is not limited to 2 GB).</summary>
    public static float[][] ReadRawFloat(string path, int channels)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        return ReadRawFloat(stream, channels, 0, stream.Length / (4L * channels));
    }

    /// <summary>Number of frames (samples per channel) in a raw float32 file.</summary>
    public static long RawFrames(string path, int channels)
    {
        return new FileInfo(path).Length / (4L * channels);
    }

    /// <summary>Reads <paramref name="count"/> frames from frame <paramref name="start"/> of a raw float32 file (fewer at the end of the file).</summary>
    public static float[][] ReadRawFloat(string path, int channels, long start, int count)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        var frames = Math.Max(0, Math.Min(count, (stream.Length / (4L * channels)) - start));
        return ReadRawFloat(stream, channels, start, frames);
    }

    private static float[][] ReadRawFloat(FileStream stream, int channels, long start, long frames)
    {
        var result = new float[channels][];
        for (var c = 0; c < channels; c++)
        {
            result[c] = new float[frames];
        }

        stream.Seek(start * 4L * channels, SeekOrigin.Begin);
        const int piece = 1 << 14;
        var bytes = new byte[piece * channels * 4];
        for (long done = 0; done < frames;)
        {
            var n = (int)Math.Min(piece, frames - done);
            stream.ReadExactly(bytes, 0, n * channels * 4);
            var span = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(bytes.AsSpan(0, n * channels * 4));
            for (var i = 0; i < n; i++)
            {
                for (var c = 0; c < channels; c++)
                {
                    result[c][done + i] = span[(i * channels) + c];
                }
            }

            done += n;
        }

        return result;
    }
}

/// <summary>Writes a 16-bit PCM WAV piece by piece (the header is completed when it is disposed), so a long recording never has to be in memory.</summary>
public sealed class Wav16Writer : IDisposable
{
    private readonly FileStream _stream;
    private readonly int _channels;
    private long _frames;

    public Wav16Writer(string path, int channels, int sampleRate)
    {
        _channels = channels;
        _stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
        using var header = new MemoryStream();
        using (var w = new BinaryWriter(header, Encoding.ASCII, leaveOpen: true))
        {
            w.Write(Encoding.ASCII.GetBytes("RIFF"));
            w.Write(36);
            w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            w.Write(16);
            w.Write((short)1);
            w.Write((short)channels);
            w.Write(sampleRate);
            w.Write(sampleRate * channels * 2);
            w.Write((short)(channels * 2));
            w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data"));
            w.Write(0);
        }

        _stream.Write(header.ToArray());
    }

    public long Frames => _frames;

    /// <summary>Appends <paramref name="count"/> frames of the planar samples from <paramref name="from"/> (clipped to 16 bits).</summary>
    public void Write(float[][] channels, int from, int count)
    {
        var buffer = new byte[4096 * _channels * 2];
        for (var offset = 0; offset < count; offset += 4096)
        {
            var n = Math.Min(4096, count - offset);
            var o = 0;
            for (var i = 0; i < n; i++)
            {
                for (var c = 0; c < _channels; c++)
                {
                    var v = (short)Math.Clamp((int)MathF.Round(channels[c][from + offset + i] * 32767f), -32768, 32767);
                    buffer[o++] = (byte)(v & 0xff);
                    buffer[o++] = (byte)((v >> 8) & 0xff);
                }
            }

            _stream.Write(buffer, 0, o);
        }

        _frames += count;
    }

    public void Dispose()
    {
        var dataBytes = (int)Math.Min(int.MaxValue - 36, _frames * _channels * 2);
        _stream.Seek(4, SeekOrigin.Begin);
        _stream.Write(BitConverter.GetBytes(36 + dataBytes));
        _stream.Seek(40, SeekOrigin.Begin);
        _stream.Write(BitConverter.GetBytes(dataBytes));
        _stream.Dispose();
    }
}
