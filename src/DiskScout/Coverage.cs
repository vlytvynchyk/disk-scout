namespace DiskScout;

/// <summary>The volume a scan ran on, read once when the scan ends.</summary>
public sealed record DriveSnapshot(string Name, string Format, long TotalBytes, long FreeBytes)
{
    public long UsedBytes => TotalBytes - FreeBytes;

    /// <summary>The drive that holds <paramref name="path"/>, or null if it can't be read.</summary>
    public static DriveSnapshot? TryCapture(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (string.IsNullOrEmpty(root)) return null;

            var drive = new DriveInfo(root);
            if (!drive.IsReady) return null;

            // TotalFreeSpace, not AvailableFreeSpace: a disk quota shouldn't count as used space.
            return new DriveSnapshot(drive.Name, drive.DriveFormat, drive.TotalSize, drive.TotalFreeSpace);
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>How much of what a scan should have seen it actually saw.</summary>
/// <param name="UsedBytes">Space in use on the drive; only set when the scan covered the whole drive.</param>
/// <param name="UnaccountedBytes">Used space the scan didn't count; only set with <paramref name="UsedBytes"/>.</param>
/// <param name="UnreadableFolders">Folders that couldn't be listed, shallowest first.</param>
/// <param name="CloudOnlyBytes">Reported size of cloud-only placeholders, left out of the scanned total.</param>
/// <param name="DriveFormat">The drive's file system (NTFS, ReFS, ext4, ...), if known.</param>
public sealed record CoverageReport(
    long ScannedBytes,
    long? UsedBytes,
    long? UnaccountedBytes,
    IReadOnlyList<string> UnreadableFolders,
    bool Elevated,
    long CloudOnlyBytes = 0,
    string? DriveFormat = null)
{
    public bool IsComplete => UnreadableFolders.Count == 0;

    /// <summary>
    /// ReFS (a Windows Dev Drive) can block-clone files: copies share disk space, so file sizes add
    /// up to more than the space they take.
    /// </summary>
    public bool SharesBlocks => string.Equals(DriveFormat, "ReFS", StringComparison.OrdinalIgnoreCase);
}

public static class Coverage
{
    /// <param name="isDriveRoot">The scan started at the root of <paramref name="drive"/>, so its total
    /// should match the drive's used space.</param>
    public static CoverageReport Compute(
        long scannedBytes,
        IReadOnlyList<string> unreadableFolders,
        DriveSnapshot? drive,
        bool isDriveRoot,
        bool elevated,
        long cloudOnlyBytes = 0)
    {
        long? used = isDriveRoot && drive != null ? drive.UsedBytes : null;
        long? unaccounted = used - scannedBytes;
        return new CoverageReport(scannedBytes, used, unaccounted, unreadableFolders, elevated,
            cloudOnlyBytes, drive?.Format);
    }

    /// <summary>True when <paramref name="scanPath"/> is the root of its drive (C:\, /).</summary>
    public static bool IsDriveRoot(string scanPath)
    {
        var full = Path.GetFullPath(scanPath);
        var root = Path.GetPathRoot(full);
        return !string.IsNullOrEmpty(root) &&
               string.Equals(
                   full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                   root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                   StringComparison.OrdinalIgnoreCase);
    }
}
