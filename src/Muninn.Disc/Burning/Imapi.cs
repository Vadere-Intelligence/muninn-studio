using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;
using Microsoft.CSharp.RuntimeBinder;
using Muninn.Core.Localization;

namespace Muninn.Disc.Burning;

/// <summary>
/// IMAPI2 (the disc burning service of Windows) through late-bound COM: <c>MsftDiscMaster2</c> lists the drives, <c>MsftDiscRecorder2</c> is one drive,
/// <c>MsftDiscFormat2Data</c> writes an image stream, <c>MsftFileSystemImage</c> (IMAPI2FS) builds a UDF image from a folder.
/// Not exercised on real drives by the automated tests (the runners have none): <see cref="ImapiMapping"/> holds what is testable.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class Imapi
{
    public static bool IsAvailable()
    {
        try
        {
            return OperatingSystem.IsWindows() && Type.GetTypeFromProgID("IMAPI2.MsftDiscMaster2") is not null;
        }
        catch (COMException)
        {
            return false;
        }
    }

    public static dynamic Create(string progId)
    {
        var type = Type.GetTypeFromProgID(progId) ?? throw new InvalidOperationException(Loc.T("disc.burn.win.noImapi"));
        return Activator.CreateInstance(type)!;
    }

    public static void Release(params object?[] objects)
    {
        foreach (var o in objects)
        {
            if (o is not null && Marshal.IsComObject(o))
            {
                Marshal.FinalReleaseComObject(o);
            }
        }
    }

    /// <summary>The recorders' unique ids.</summary>
    public static List<string> RecorderIds()
    {
        var ids = new List<string>();
        dynamic master = Create("IMAPI2.MsftDiscMaster2");
        try
        {
            int count = master.Count;
            for (var i = 0; i < count; i++)
            {
                ids.Add((string)master[i]);
            }
        }
        finally
        {
            Release(master);
        }

        return ids;
    }

    /// <summary>An initialised recorder (shared access) of a drive path such as "E:"; null when no recorder has that volume.</summary>
    public static dynamic? OpenRecorder(string drivePath)
    {
        foreach (var id in RecorderIds())
        {
            dynamic recorder = Create("IMAPI2.MsftDiscRecorder2");
            recorder.InitializeDiscRecorder(id);
            if (VolumePaths((object)recorder).Any(v => string.Equals(ImapiMapping.DrivePath(v), ImapiMapping.DrivePath(drivePath), StringComparison.OrdinalIgnoreCase)))
            {
                return recorder;
            }

            Release(recorder);
        }

        return null;
    }

    public static List<string> VolumePaths(object target)
    {
        dynamic recorder = target;
        var list = new List<string>();
        object? names = recorder.VolumePathNames;
        if (names is Array array)
        {
            foreach (var n in array)
            {
                list.Add(Convert.ToString(n) ?? string.Empty);
            }
        }

        return list;
    }

    public static List<int> Profiles(object target)
    {
        dynamic recorder = target;
        var list = new List<int>();
        try
        {
            object? profiles = recorder.SupportedProfiles;
            if (profiles is Array array)
            {
                foreach (var p in array)
                {
                    list.Add(Convert.ToInt32(p, System.Globalization.CultureInfo.InvariantCulture));
                }
            }
        }
        catch (Exception ex) when (ex is COMException or RuntimeBinderException)
        {
        }

        return list;
    }

    /// <summary>A read-only <see cref="IStream"/> over a file (64-bit sizes), the form IMAPI2 takes an image in.</summary>
    public static IStream OpenFileStream(string path)
    {
        const uint ReadShareDenyWrite = 0x20;
        var hr = SHCreateStreamOnFileEx(path, ReadShareDenyWrite, 0, false, IntPtr.Zero, out var stream);
        if (hr != 0)
        {
            Marshal.ThrowExceptionForHR(hr);
        }

        return stream;
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateStreamOnFileEx(string file, uint mode, uint attributes, [MarshalAs(UnmanagedType.Bool)] bool create, IntPtr template, out IStream stream);
}

/// <summary>Dispatch interface of <c>DDiscFormat2DataEvents</c>: IMAPI2 calls <see cref="Update"/> while it writes.</summary>
[ComImport, Guid("2735413C-7F64-5B0F-8F00-5D77AFBE261E"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
internal interface IDiscFormat2DataEvents
{
    [DispId(0x200)]
    void Update([In, MarshalAs(UnmanagedType.IDispatch)] object sender, [In, MarshalAs(UnmanagedType.IDispatch)] object progress);
}

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
[SupportedOSPlatform("windows")]
internal sealed class DataWriteEvents : IDiscFormat2DataEvents
{
    private readonly Action<double> _progress;

    public DataWriteEvents(Action<double> progress)
    {
        _progress = progress;
    }

    public void Update(object sender, object progress)
    {
        try
        {
            dynamic p = progress;
            long start = p.StartLba;
            long count = p.SectorCount;
            long written = p.LastWrittenLba;
            int action = p.CurrentAction;
            // IMAPI_FORMAT2_DATA_WRITE_ACTION: 5 = writing data, 6 = finalising, 7 = completed
            if (action == 5 && count > 0)
            {
                _progress(Math.Clamp((double)(written - start) / count, 0, 0.99));
            }
            else if (action >= 6)
            {
                _progress(0.99);
            }
        }
        catch (Exception ex) when (ex is COMException or RuntimeBinderException)
        {
            // a progress report that cannot be read is skipped; the write itself goes on
        }
    }
}

/// <summary>Writes an image to the disc in a drive with IMAPI2 (<c>MsftDiscFormat2Data.Write</c>), reporting progress and honouring cancellation.</summary>
[SupportedOSPlatform("windows")]
public sealed class ImapiBurnRunner : IBurnRunner
{
    public Task RunAsync(BurnCommand command, Action<double> progress, CancellationToken ct)
    {
        var args = command.Arguments;
        string Arg(string name)
        {
            var i = args.ToList().IndexOf(name);
            return i >= 0 && i + 1 < args.Count ? args[i + 1] : string.Empty;
        }

        var device = Arg("--device");
        var image = Arg("--image");
        _ = int.TryParse(Arg("--speed"), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var speed);
        return Task.Factory.StartNew(() => Burn(device, image, speed, progress, ct), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    private static void Burn(string device, string image, int speed, Action<double> progress, CancellationToken ct)
    {
        dynamic? recorder = Imapi.OpenRecorder(device) ?? throw new InvalidOperationException(Loc.T("disc.burn.win.noRecorder"));
        dynamic? format = null;
        IStream? stream = null;
        IConnectionPoint? point = null;
        var cookie = 0;
        var exclusive = false;
        try
        {
            recorder.AcquireExclusiveAccess(true, "Muninn");
            exclusive = true;
            format = Imapi.Create("IMAPI2.MsftDiscFormat2Data");
            format.Recorder = recorder;
            format.ClientName = "Muninn";
            // Close the disc so any player reads it; a rewritable disc is overwritten.
            format.ForceMediaToBeClosed = true;
            format.ForceOverwrite = true;
            if (ImapiMapping.WriteSpeed(speed, (int)format.CurrentPhysicalMediaType) is var sectors and > 0)
            {
                format.SetWriteSpeed(sectors, false);
            }

            var container = (IConnectionPointContainer)format;
            var iid = typeof(IDiscFormat2DataEvents).GUID;
            container.FindConnectionPoint(ref iid, out point);
            point.Advise(new DataWriteEvents(progress), out cookie);

            stream = Imapi.OpenFileStream(image);
            using var registration = ct.Register(() =>
            {
                try
                {
                    format.CancelWrite();
                }
                catch (Exception ex) when (ex is COMException or RuntimeBinderException)
                {
                }
            });
            ct.ThrowIfCancellationRequested();
            format.Write(stream);
        }
        catch (COMException ex)
        {
            if (ImapiMapping.IsCancelled(ex.HResult) || ct.IsCancellationRequested)
            {
                throw new OperationCanceledException(ct);
            }

            throw new InvalidOperationException(ImapiMapping.Describe(ex.HResult), ex);
        }
        finally
        {
            if (point is not null && cookie != 0)
            {
                try
                {
                    point.Unadvise(cookie);
                }
                catch (COMException)
                {
                }
            }

            if (exclusive)
            {
                try
                {
                    recorder.ReleaseExclusiveAccess();
                }
                catch (COMException)
                {
                }
            }

            Imapi.Release(stream, point, format, recorder);
        }

        progress(1);
    }
}

/// <summary>Builds a UDF 2.50 image from a folder with IMAPI2FS (<c>MsftFileSystemImage</c>): the AVCHD image on Windows, where there is no genisoimage.</summary>
[SupportedOSPlatform("windows")]
public static class WindowsIsoImage
{
    private const int FileSystemUdf = 4;

    public static void Create(string folder, string volume, string isoPath, CancellationToken ct)
    {
        dynamic image = Imapi.Create("IMAPI2FS.MsftFileSystemImage");
        object? result = null;
        object? root = null;
        try
        {
            image.FileSystemsToCreate = FileSystemUdf;
            image.UDFRevision = 0x250;
            image.VolumeName = volume;
            // Room for the largest disc, so the image is never refused for size.
            image.FreeMediaBlocks = 0x7FFFFFFF;
            root = image.Root;
            ((dynamic)root).AddTree(folder, false);
            result = image.CreateResultImage();
            var stream = (IStream)((dynamic)result).ImageStream;
            long total = ((dynamic)result).TotalBlocks * 2048L;
            using var output = new FileStream(isoPath, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
            var buffer = new byte[1 << 20];
            var readPtr = Marshal.AllocHGlobal(sizeof(int));
            try
            {
                long written = 0;
                while (written < total)
                {
                    ct.ThrowIfCancellationRequested();
                    stream.Read(buffer, buffer.Length, readPtr);
                    var n = Marshal.ReadInt32(readPtr);
                    if (n <= 0)
                    {
                        break;
                    }

                    output.Write(buffer, 0, n);
                    written += n;
                }
            }
            finally
            {
                Marshal.FreeHGlobal(readPtr);
                Imapi.Release(stream);
            }
        }
        catch (COMException ex)
        {
            throw new InvalidOperationException(Loc.T("disc.burn.win.imageFailed", ("detail", ex.Message)), ex);
        }
        finally
        {
            Imapi.Release(result, root, image);
        }
    }
}
