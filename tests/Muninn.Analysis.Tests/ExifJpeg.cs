using System.Text;
using SkiaSharp;

namespace Muninn.Analysis.Tests;

/// <summary>Small JPEGs with a hand-written EXIF block (make, model, body serial, capture date), so tests need no exiv2.</summary>
internal static class ExifJpeg
{
    private sealed record Entry(int Tag, int Type, int Count, byte[] Value);

    private static byte[] Ascii(string text)
    {
        return Encoding.ASCII.GetBytes(text + "\0");
    }

    private static Entry Text(int tag, string text)
    {
        var bytes = Ascii(text);
        return new Entry(tag, 2, bytes.Length, bytes);
    }

    private static void U16(Stream s, int v)
    {
        s.WriteByte((byte)(v >> 8));
        s.WriteByte((byte)v);
    }

    private static void U32(Stream s, long v)
    {
        U16(s, (int)(v >> 16) & 0xFFFF);
        U16(s, (int)(v & 0xFFFF));
    }

    /// <summary>One IFD (big endian) whose values that do not fit in four bytes follow it; <paramref name="start"/> is its offset from the TIFF header.</summary>
    private static byte[] Ifd(List<Entry> entries, int start)
    {
        var ordered = entries.OrderBy(e => e.Tag).ToList();
        var ms = new MemoryStream();
        U16(ms, ordered.Count);
        var data = new MemoryStream();
        var dataStart = start + 2 + ordered.Count * 12 + 4;
        foreach (var e in ordered)
        {
            U16(ms, e.Tag);
            U16(ms, e.Type);
            U32(ms, e.Count);
            if (e.Value.Length <= 4)
            {
                var padded = new byte[4];
                // a LONG of four bytes keeps its bytes, a short ASCII is left aligned
                Array.Copy(e.Value, padded, e.Value.Length);
                ms.Write(padded);
            }
            else
            {
                U32(ms, dataStart + data.Length);
                data.Write(e.Value);
                if (data.Length % 2 == 1)
                {
                    data.WriteByte(0);
                }
            }
        }

        U32(ms, 0);
        ms.Write(data.ToArray());
        return ms.ToArray();
    }

    private static byte[] Tiff(string? make, string? model, string? serial, DateTime? taken)
    {
        var exif = new List<Entry>();
        if (taken is { } t)
        {
            exif.Add(Text(0x9003, t.ToString("yyyy:MM:dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)));
        }

        if (serial is not null)
        {
            exif.Add(Text(0xA431, serial));
        }

        var ifd0 = new List<Entry>();
        if (make is not null)
        {
            ifd0.Add(Text(0x010F, make));
        }

        if (model is not null)
        {
            ifd0.Add(Text(0x0110, model));
        }

        byte[] first;
        if (exif.Count > 0)
        {
            ifd0.Add(new Entry(0x8769, 4, 1, new byte[4]));
            var size = Ifd(ifd0, 8).Length;
            var pointer = new MemoryStream();
            U32(pointer, 8 + size);
            ifd0[^1] = new Entry(0x8769, 4, 1, pointer.ToArray());
            first = Ifd(ifd0, 8).Concat(Ifd(exif, 8 + size)).ToArray();
        }
        else
        {
            first = Ifd(ifd0, 8);
        }

        var header = new MemoryStream();
        header.Write(Encoding.ASCII.GetBytes("MM"));
        U16(header, 42);
        U32(header, 8);
        return header.ToArray().Concat(first).ToArray();
    }

    /// <summary>Writes a JPEG. Without make, model, serial and date no EXIF is written; a date alone writes the date with no camera tags (a copied file).</summary>
    public static string Write(string path, string? make, string? model, string? serial = null, DateTime? taken = null, int seed = 0)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var bitmap = new SKBitmap(64, 48);
        bitmap.Erase(new SKColor((byte)(40 + seed * 20 % 200), (byte)(90 + seed * 7 % 100), 160));
        using var image = SKImage.FromBitmap(bitmap);
        var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 80).ToArray();
        if (make is null && model is null && serial is null && taken is null)
        {
            File.WriteAllBytes(path, jpeg);
            return path;
        }

        var tiff = Tiff(make, model, serial, taken);
        var app1 = new MemoryStream();
        app1.WriteByte(0xFF);
        app1.WriteByte(0xE1);
        U16(app1, 2 + 6 + tiff.Length);
        app1.Write(Encoding.ASCII.GetBytes("Exif\0\0"));
        app1.Write(tiff);
        // SOI, our APP1, then the rest of the file
        var all = new MemoryStream();
        all.Write(jpeg, 0, 2);
        all.Write(app1.ToArray());
        all.Write(jpeg, 2, jpeg.Length - 2);
        File.WriteAllBytes(path, all.ToArray());
        return path;
    }
}
