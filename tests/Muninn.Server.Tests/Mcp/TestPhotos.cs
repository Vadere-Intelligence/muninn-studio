using System.Buffers.Binary;

namespace Muninn.Server.Tests.Mcp;

/// <summary>Photos with what a camera writes in them, without a program that writes it: not every computer has one.</summary>
internal static class TestPhotos
{
    /// <summary>Writes in a JPEG where it was taken.</summary>
    public static void Locate(string jpeg, double lat, double lon)
    {
        var tiff = new byte[138];
        void Degrees(int at, double value)
        {
            var seconds = (uint)Math.Round(Math.Abs(value) * 3600);
            foreach (var (part, i) in new[] { seconds / 3600, seconds / 60 % 60, seconds % 60 }.Select((p, i) => (p, i)))
            {
                Long(tiff, at + (i * 8), part);
                Long(tiff, at + (i * 8) + 4, 1);
            }
        }

        Start(tiff, 0x8825);
        Short(tiff, 26, 4);
        Entry(tiff, 28, 1, 2, 2, lat < 0 ? 'S' : 'N');
        Entry(tiff, 40, 2, 5, 3, 88);
        Entry(tiff, 52, 3, 2, 2, lon < 0 ? 'W' : 'E');
        Entry(tiff, 64, 4, 5, 3, 112);
        Degrees(88, lat);
        Degrees(112, lon);
        Add(jpeg, tiff);
    }

    /// <summary>Writes in a JPEG when it was taken, as <c>yyyy:MM:dd HH:mm:ss</c>.</summary>
    public static void Date(string jpeg, string taken)
    {
        var tiff = new byte[64];
        Start(tiff, 0x8769);
        Short(tiff, 26, 1);
        Entry(tiff, 28, 0x9003, 2, 20, 44);
        System.Text.Encoding.ASCII.GetBytes(taken).CopyTo(tiff, 44);
        Add(jpeg, tiff);
    }

    /// <summary>The header, and a first directory with the pointer to the only other one, that comes behind.</summary>
    private static void Start(byte[] tiff, int pointer)
    {
        tiff[0] = tiff[1] = (byte)'I';
        Short(tiff, 2, 42);
        Long(tiff, 4, 8);
        Short(tiff, 8, 1);
        Entry(tiff, 10, pointer, 4, 1, 26);
    }

    private static void Entry(byte[] tiff, int at, int tag, int type, uint count, uint value)
    {
        Short(tiff, at, tag);
        Short(tiff, at + 2, type);
        Long(tiff, at + 4, count);
        Long(tiff, at + 8, value);
    }

    private static void Short(byte[] tiff, int at, int value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(at), (ushort)value);
    }

    private static void Long(byte[] tiff, int at, uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(at), value);
    }

    private static void Add(string jpeg, byte[] tiff)
    {
        var photo = File.ReadAllBytes(jpeg);
        var segment = new byte[] { 0xFF, 0xE1, 0, (byte)(2 + 6 + tiff.Length), (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0 };
        File.WriteAllBytes(jpeg, photo[..2].Concat(segment).Concat(tiff).Concat(photo[2..]).ToArray());
    }
}
