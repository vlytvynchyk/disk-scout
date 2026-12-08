using System.Runtime.InteropServices;
using System.Text;

namespace DiskScout;

/// <summary>
/// One spelling per path. Windows can name a folder by its 8.3 short name (C:\Users\VLYTVY~1, which
/// %TEMP% often holds), but listing a folder gives the long names of what is in it. A scan rooted at
/// a short name would hold paths spelled two ways, and a path given one way wouldn't be found the other.
/// </summary>
public static partial class PathNames
{
    /// <summary>The path with any 8.3 short names expanded; unchanged elsewhere, or when it doesn't exist.</summary>
    public static string LongForm(string path)
    {
        if (!OperatingSystem.IsWindows() || !path.Contains('~'))
            return path;

        var buffer = new StringBuilder(path.Length + 260);
        var length = GetLongPathName(path, buffer, (uint)buffer.Capacity);
        if (length > buffer.Capacity)
        {
            buffer.EnsureCapacity((int)length);
            length = GetLongPathName(path, buffer, (uint)buffer.Capacity);
        }
        return length > 0 && length <= buffer.Capacity ? buffer.ToString() : path;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetLongPathNameW")]
#pragma warning disable SYSLIB1054 // LibraryImport would need unsafe code for the buffer
    private static extern uint GetLongPathName(string shortPath, StringBuilder longPath, uint bufferLength);
#pragma warning restore SYSLIB1054
}
