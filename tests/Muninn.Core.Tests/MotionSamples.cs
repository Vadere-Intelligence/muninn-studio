using System.Text;
using Muninn.Core.Processing;

namespace Muninn.Core.Tests;

/// <summary>
/// Synthetic motion photos built at test time (nothing binary is committed): a small JPEG and a small MP4 made with ffmpeg, glued the way each phone does it.
/// </summary>
internal static class MotionSamples
{
    public static bool HasFfmpeg()
    {
        try
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ffmpeg", "-version") { RedirectStandardOutput = true, RedirectStandardInput = true, UseShellExecute = false });
            p!.WaitForExit(5000);
            return p.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    /// <summary>A JPEG with a gradient and some text-like detail (320x240 by default).</summary>
    public static async Task<byte[]> JpegAsync(string dir, int width = 320, int height = 240)
    {
        var file = Path.Combine(dir, $"still-{width}x{height}.jpg");
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".jpg";
        if (!File.Exists(file))
        {
            await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", $"testsrc2=s={width}x{height}:r=1:d=1", "-frames:v", "1", "-q:v", "3", temp });
            lock (Gate)
            {
                if (!File.Exists(file))
                {
                    File.Move(temp, file);
                }
            }

            File.Delete(temp);
        }

        return File.ReadAllBytes(file);
    }

    private static readonly object Gate = new();

    /// <summary>
    /// A short MP4. <paramref name="kind"/>: <c>moving</c> (a bright block crosses the picture), <c>static</c> (nothing changes), <c>shaky</c> (the whole picture jitters),
    /// <c>pan</c> (the whole picture drifts one way).
    /// </summary>
    public static async Task<string> VideoAsync(string dir, string kind = "moving", double seconds = 3, bool audio = true, int width = 320, int height = 240)
    {
        var file = Path.Combine(dir, $"clip-{kind}-{seconds:0.0}-{(audio ? "a" : "n")}-{width}x{height}.mp4");
        lock (Gate)
        {
            if (File.Exists(file))
            {
                return file;
            }
        }

        var s = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var wide = kind == "pan" ? width * 2 : width + 16;
        var big = Path.Combine(dir, $"big-{wide}x{height + 16}-{Guid.NewGuid():N}.png");
        await ProcessRunner.RunCheckedAsync("ffmpeg", new[] { "-v", "error", "-y", "-f", "lavfi", "-i", $"testsrc2=s={wide}x{height + 16}:r=1:d=1", "-frames:v", "1", big });
        var args = new List<string> { "-v", "error", "-y" };
        var filter = kind switch
        {
            "static" => $"[0]crop={width}:{height}:8:8[v]",
            "shaky" => $"[0]crop={width}:{height}:'8+4*sin(n*2.9)':'8+4*cos(n*3.7)'[v]",
            "pan" => $"[0]crop={width}:{height}:'n*{(width / (seconds * 15 * 1.2)).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}':8[v]",
            _ => $"[0]crop={width}:{height}:8:8[bg];[bg][1]overlay=x='20+t*80':y='80+20*sin(t*6)':shortest=1[v]",
        };
        args.AddRange(new[] { "-loop", "1", "-framerate", "15", "-t", s, "-i", big });
        if (kind == "moving")
        {
            args.AddRange(new[] { "-f", "lavfi", "-t", s, "-i", "color=c=white:s=60x60:r=15" });
        }

        if (audio)
        {
            args.AddRange(new[] { "-f", "lavfi", "-t", s, "-i", $"sine=f=440" });
        }

        args.AddRange(new[] { "-filter_complex", filter, "-map", "[v]" });
        if (audio)
        {
            args.AddRange(new[] { "-map", kind == "moving" ? "2:a" : "1:a", "-c:a", "aac", "-b:a", "64k" });
        }

        var temp = file + "." + Guid.NewGuid().ToString("N") + ".mp4";
        args.AddRange(new[] { "-c:v", "libx264", "-pix_fmt", "yuv420p", "-g", "15", "-t", s, "-movflags", "+faststart", temp });
        try
        {
            await ProcessRunner.RunCheckedAsync("ffmpeg", args);
            lock (Gate)
            {
                if (!File.Exists(file))
                {
                    File.Move(temp, file);
                }
            }
        }
        finally
        {
            File.Delete(big);
            File.Delete(temp);
        }

        return file;
    }

    /// <summary>The photo with an XMP packet right after the SOI marker.</summary>
    public static byte[] WithXmp(byte[] jpeg, string xmp)
    {
        var header = Encoding.ASCII.GetBytes("http://ns.adobe.com/xap/1.0/\0");
        var payload = header.Concat(Encoding.UTF8.GetBytes(xmp)).ToArray();
        var length = payload.Length + 2;
        var result = new List<byte> { 0xFF, 0xD8, 0xFF, 0xE1, (byte)(length >> 8), (byte)(length & 0xFF) };
        result.AddRange(payload);
        result.AddRange(jpeg.Skip(2));
        return result.ToArray();
    }

    public static string XmpPacket(string body)
    {
        return "<?xpacket begin=\"\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?><x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">"
            + body + "</rdf:RDF></x:xmpmeta><?xpacket end=\"w\"?>";
    }

    /// <summary>Google «MVIMG»: MicroVideo XMP, the MP4 after the picture.</summary>
    public static byte[] GoogleMicroVideo(byte[] jpeg, byte[] mp4, long? presentationUs = 1_000_000, long? offsetOverride = null)
    {
        var xmp = XmpPacket(
            "<rdf:Description xmlns:GCamera=\"http://ns.google.com/photos/1.0/camera/\" GCamera:MicroVideo=\"1\" GCamera:MicroVideoVersion=\"1\" "
            + $"GCamera:MicroVideoOffset=\"{offsetOverride ?? mp4.Length}\"{(presentationUs is { } us ? $" GCamera:MicroVideoPresentationTimestampUs=\"{us}\"" : string.Empty)}/>");
        return WithXmp(jpeg, xmp).Concat(mp4).ToArray();
    }

    /// <summary>Motion Photo format 1.0 (Pixel): the container directory lists the items, the video is the last one.</summary>
    public static byte[] GoogleContainer(byte[] jpeg, byte[] mp4, long presentationUs = 1_500_000, long? lengthOverride = null)
    {
        var xmp = XmpPacket(
            "<rdf:Description xmlns:GCamera=\"http://ns.google.com/photos/1.0/camera/\" xmlns:Container=\"http://ns.google.com/photos/1.0/container/\" xmlns:Item=\"http://ns.google.com/photos/1.0/container/item/\" "
            + $"GCamera:MotionPhoto=\"1\" GCamera:MotionPhotoVersion=\"1\" GCamera:MotionPhotoPresentationTimestampUs=\"{presentationUs}\"><Container:Directory><rdf:Seq>"
            + "<rdf:li rdf:parseType=\"Resource\"><Container:Item Item:Mime=\"image/jpeg\" Item:Semantic=\"Primary\" Item:Length=\"0\" Item:Padding=\"0\"/></rdf:li>"
            + $"<rdf:li rdf:parseType=\"Resource\"><Container:Item Item:Mime=\"video/mp4\" Item:Semantic=\"MotionPhoto\" Item:Length=\"{lengthOverride ?? mp4.Length}\" Item:Padding=\"0\"/></rdf:li>"
            + "</rdf:Seq></Container:Directory></rdf:Description>");
        return WithXmp(jpeg, xmp).Concat(mp4).ToArray();
    }

    /// <summary>
    /// Samsung: the picture, the <c>MotionPhoto_Data</c> entry (two 16-bit numbers, the length of the name, the name, the MP4), then the SEF directory
    /// (<c>SEFH</c>, version, count, entries of type / distance back / size), its length and <c>SEFT</c>.
    /// </summary>
    public static byte[] Samsung(byte[] jpeg, byte[] mp4, bool withDirectory = true, bool extraEntries = true)
    {
        var entries = new List<(ushort Type, byte[] Data)>();
        if (extraEntries)
        {
            entries.Add((0x0A01, Entry(0x0A01, "Image_UTC_Data", Encoding.ASCII.GetBytes("1705227810123"))));
        }

        entries.Add((0x0A30, Entry(0x0A30, "MotionPhoto_Data", mp4)));
        using var output = new MemoryStream();
        output.Write(jpeg);
        var starts = new List<long>();
        foreach (var entry in entries)
        {
            starts.Add(output.Length);
            output.Write(entry.Data);
        }

        if (!withDirectory)
        {
            return output.ToArray();
        }

        var sefhStart = output.Length;
        output.Write(Encoding.ASCII.GetBytes("SEFH"));
        output.Write(BitConverter.GetBytes(107u));
        output.Write(BitConverter.GetBytes((uint)entries.Count));
        for (var i = 0; i < entries.Count; i++)
        {
            output.Write(BitConverter.GetBytes((ushort)0));
            output.Write(BitConverter.GetBytes(entries[i].Type));
            output.Write(BitConverter.GetBytes((uint)(sefhStart - starts[i])));
            output.Write(BitConverter.GetBytes((uint)entries[i].Data.Length));
        }

        output.Write(BitConverter.GetBytes((uint)(output.Length - sefhStart)));
        output.Write(Encoding.ASCII.GetBytes("SEFT"));
        return output.ToArray();
    }

    private static byte[] Entry(ushort type, string name, byte[] payload)
    {
        var bytes = new List<byte>();
        bytes.AddRange(BitConverter.GetBytes((ushort)0));
        bytes.AddRange(BitConverter.GetBytes(type));
        bytes.AddRange(BitConverter.GetBytes((uint)name.Length));
        bytes.AddRange(Encoding.ASCII.GetBytes(name));
        bytes.AddRange(payload);
        return bytes.ToArray();
    }

    /// <summary>The photo with the clip appended and nothing that says so (a plain file with junk after it).</summary>
    public static byte[] Appended(byte[] jpeg, byte[] tail)
    {
        return jpeg.Concat(tail).ToArray();
    }
}
