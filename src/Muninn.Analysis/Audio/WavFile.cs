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
            if (id == "fmt ")
            {
                format = BitConverter.ToInt16(bytes, pos + 8);
                channels = BitConverter.ToInt16(bytes, pos + 10);
                rate = BitConverter.ToInt32(bytes, pos + 12);
                bits = BitConverter.ToInt16(bytes, pos + 22);
            }
            else if (id == "data")
            {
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
        }

        throw new InvalidDataException("No audio data in the WAV file.");
    }

    /// <summary>Reads interleaved float32 little-endian samples (<c>ffmpeg -f f32le</c>) into planar floats.</summary>
    public static float[][] ReadRawFloat(string path, int channels)
    {
        var bytes = File.ReadAllBytes(path);
        var frames = bytes.Length / (4 * channels);
        var result = new float[channels][];
        for (var c = 0; c < channels; c++)
        {
            result[c] = new float[frames];
        }

        var span = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(bytes.AsSpan(0, frames * channels * 4));
        for (var i = 0; i < frames; i++)
        {
            for (var c = 0; c < channels; c++)
            {
                result[c][i] = span[(i * channels) + c];
            }
        }

        return result;
    }
}
