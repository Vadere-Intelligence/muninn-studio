namespace Muninn.Disc.Burning;

/// <summary>
/// The pure part of the Windows burner (no COM, so it is tested on every system): IMAPI2 media types, media state flags, drive profiles and error codes
/// turned into what <see cref="DriveMedia"/> and the user-facing messages use.
/// </summary>
public static class ImapiMapping
{
    /// <summary>Bytes per sector of a data disc.</summary>
    public const long SectorBytes = 2048;

    /// <summary>Sectors per second of a 1x Blu-ray (4.5 MB/s): IMAPI2 takes the write speed in sectors per second.</summary>
    public const int BluRaySectorsPerSecondAt1x = 2197;

    // IMAPI_MEDIA_PHYSICAL_TYPE
    private static readonly Dictionary<int, string> Kinds = new()
    {
        [1] = "CD-ROM", [2] = "CD-R", [3] = "CD-RW", [4] = "DVD-ROM", [5] = "DVD-RAM", [6] = "DVD+R", [7] = "DVD+RW", [8] = "DVD+R", [9] = "DVD-R", [10] = "DVD-RW",
        [11] = "DVD-R", [12] = null!, [13] = "DVD+RW", [14] = "HD DVD-ROM", [15] = "HD DVD-R", [16] = "HD DVD-RAM", [17] = "BD-ROM", [18] = "BD-R", [19] = "BD-RE",
    };

    // IMAPI_FORMAT2_DATA_MEDIA_STATE
    public const int StateBlank = 0x2;
    public const int StateAppendable = 0x4;
    public const int StateFinalSession = 0x8;
    public const int StateWriteProtected = 0x2000;
    public const int StateFinalized = 0x4000;
    public const int StateUnsupportedMedia = 0x8000;

    // MMC profiles of a drive that writes Blu-ray: BD-R sequential, BD-R random, BD-RE.
    private static readonly int[] BluRayWriteProfiles = { 0x41, 0x42, 0x43 };

    /// <summary>"BD-R", "DVD+R"... from IMAPI_MEDIA_PHYSICAL_TYPE; null when unknown. Dual-layer types keep the family name (the capacity says the rest).</summary>
    public static string? KindOf(int physicalType)
    {
        return Kinds.GetValueOrDefault(physicalType);
    }

    /// <summary>"blank", "appendable" or "complete" (the words <see cref="DriveMedia.State"/> uses) from IMAPI_FORMAT2_DATA_MEDIA_STATE flags.</summary>
    public static string StateOf(int flags)
    {
        if ((flags & StateBlank) != 0)
        {
            return "blank";
        }

        if ((flags & StateAppendable) != 0 && (flags & (StateFinalSession | StateFinalized)) == 0)
        {
            return "appendable";
        }

        return "complete";
    }

    /// <summary>
    /// The medium of a drive. A rewritable disc can be overwritten, so its whole size counts; any other disc offers its free sectors.
    /// IMAPI2 knows the real figure, so the capacity is not nominal.
    /// </summary>
    public static DriveMedia? ToMedia(int physicalType, int stateFlags, long freeSectors, long totalSectors)
    {
        var kind = KindOf(physicalType);
        if (kind is null && physicalType == 0)
        {
            return null;
        }

        var media = new DriveMedia(kind, StateOf(stateFlags), 0, false);
        var sectors = media.IsRewritable ? totalSectors : freeSectors;
        return media with { CapacityBytes = Math.Max(0, sectors) * SectorBytes };
    }

    public static bool WritesBluRay(IEnumerable<int> supportedProfiles)
    {
        return supportedProfiles.Any(p => BluRayWriteProfiles.Contains(p));
    }

    /// <summary>The write speed IMAPI2 wants (sectors per second) for a Blu-ray speed factor; -1 = let the drive choose.</summary>
    public static int WriteSpeed(int factor)
    {
        return factor > 0 ? factor * BluRaySectorsPerSecondAt1x : -1;
    }

    /// <summary>Drive letter as the app addresses it ("E:") from a volume path name ("E:\").</summary>
    public static string DrivePath(string volumePathName)
    {
        return volumePathName.TrimEnd('\\', '/');
    }

    /// <summary>The raw device a drive letter is read through to verify a burn: <c>\\.\E:</c>.</summary>
    public static string DevicePath(string drivePath)
    {
        return @"\\.\" + DrivePath(drivePath);
    }

    // IMAPI2 HRESULTs (imapi2error.h)
    public const uint RequestCancelled = 0xC0AA0002;
    public const uint NoMedia = 0xC0AA0402;
    public const uint MediaIncompatible = 0xC0AA0403;
    public const uint MediaUpsideDown = 0xC0AA0404;
    public const uint MediaBecomingReady = 0xC0AA0405;
    public const uint FormatInProgress = 0xC0AA0406;
    public const uint MediaBusy = 0xC0AA0407;
    public const uint RecorderLocked = 0xC0AA0409;
    public const uint WriteProtected = 0xC0AA040B;
    public const uint CommandTimeout = 0xC0AA040D;
    public const uint SpeedMismatch = 0xC0AA040F;

    /// <summary>A plain Spanish sentence for an IMAPI2 error code; a generic one (with the code) for the rest.</summary>
    public static string Describe(int hresult)
    {
        var code = unchecked((uint)hresult);
        return code switch
        {
            RequestCancelled => "La grabación se ha cancelado.",
            NoMedia => "No hay ningún disco en la grabadora.",
            MediaIncompatible => "La grabadora no puede grabar este tipo de disco.",
            MediaUpsideDown => "El disco está al revés. Dale la vuelta y vuelve a intentarlo.",
            MediaBecomingReady => "La grabadora aún está preparando el disco. Espera unos segundos y vuelve a intentarlo.",
            FormatInProgress => "La grabadora está formateando el disco. Espera a que termine.",
            MediaBusy => "La grabadora está ocupada con otra tarea. Cierra otros programas de grabación y vuelve a intentarlo.",
            RecorderLocked => "Otro programa está usando la grabadora. Ciérralo y vuelve a intentarlo.",
            WriteProtected => "El disco está protegido contra escritura.",
            CommandTimeout => "La grabadora no ha respondido a tiempo. Prueba con otro disco o con menos velocidad.",
            SpeedMismatch => "El disco no admite la velocidad elegida. Prueba con otra velocidad.",
            _ => $"Windows no ha podido grabar el disco (código 0x{code:X8}).",
        };
    }

    /// <summary>True for the code IMAPI2 returns when the write was cancelled on purpose.</summary>
    public static bool IsCancelled(int hresult)
    {
        return unchecked((uint)hresult) == RequestCancelled;
    }
}
