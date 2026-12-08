using System.Collections.Concurrent;

namespace DiskScout;

/// <param name="MaxDepth">
/// How many levels of folders become tree nodes. Folders deeper than this are still read: their
/// files are added up into the deepest node above them (marked <see cref="TreeNode.Truncated"/>),
/// so totals are always complete, as with <c>du -d</c>.
/// </param>
public record ScanOptions(
    int MaxDepth = int.MaxValue,
    long MinimumSize = 0,
    HashSet<string>? ExcludeNames = null);

public class Scanner
{
    private const long LargeFileThreshold = 100 * 1024 * 1024; // 100 MB

    // Linux virtual filesystems that report fake sizes
    private static readonly HashSet<string> VirtualFsPaths = new(StringComparer.Ordinal)
    {
        "/proc", "/sys", "/dev", "/run", "/snap"
    };

    private readonly ScanOptions _options;
    private long _directoriesScanned;
    private long _lastProgressTicks;
    private readonly ParallelOptions _parallelOptions;
    private readonly ConcurrentBag<string> _unreadable = [];

    public long DirectoriesScanned => Interlocked.Read(ref _directoriesScanned);

    /// <summary>
    /// Folders that couldn't be listed (access denied, or an I/O error), shallowest first. Their
    /// contents are missing from every total. Includes folders below --depth, which have no nodes.
    /// </summary>
    public IReadOnlyList<string> UnreadableFolders => _unreadable
        .OrderBy(p => p.Count(c => c == Path.DirectorySeparatorChar))
        .ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
        .ToList();

    public event Action<long, string>? Progress;

    public Scanner(ScanOptions? options = null)
    {
        _options = options ?? new ScanOptions();
        _parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount * 2, 32)
        };
    }

    public Task<TreeNode> ScanAsync(string rootPath, CancellationToken ct = default)
    {
        // Long names, like the paths the listing gives for everything below the root.
        rootPath = PathNames.LongForm(Path.GetFullPath(rootPath));
        _parallelOptions.CancellationToken = ct;

        var root = new TreeNode
        {
            Name = rootPath,
            FullPath = rootPath,
            IsDirectory = true
        };

        try
        {
            ScanDirectoryRecursive(root, 0, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Parallel.ForEach throws once the token is cancelled. Keep what was scanned
            // so far: the caller shows it as partial results.
        }

        // Post-processing: compute totals and sort
        root.ComputeTotals();
        root.SortBySize();

        return Task.FromResult(root);
    }

    private void ScanDirectoryRecursive(TreeNode node, int depth, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;

        DirectoryInfo dirInfo;
        try
        {
            dirInfo = new DirectoryInfo(node.FullPath);
            if (!dirInfo.Exists)
            {
                node.AccessDenied = true;
                return;
            }
        }
        catch
        {
            node.AccessDenied = true;
            return;
        }

        // Subdirectories to read next: below MaxDepth each becomes a full subtree, at MaxDepth its
        // contents are only added up into its own node.
        List<(TreeNode Node, DirectoryInfo Dir, bool Summarize)> subdirs = [];

        try
        {
            foreach (var entry in dirInfo.EnumerateFileSystemInfos("*", ListOneFolder))
            {
                if (ct.IsCancellationRequested) return;

                try
                {
                    if (entry is DirectoryInfo subDir)
                    {
                        // Check for reparse points (junctions, symlinks)
                        bool isSymlink = (subDir.Attributes & FileAttributes.ReparsePoint) != 0;

                        // Linux virtual filesystems (fake sizes) and --exclude names are listed, not read
                        bool excluded = IsSkipped(subDir);

                        var child = new TreeNode
                        {
                            Name = subDir.Name,
                            FullPath = subDir.FullName,
                            IsDirectory = true,
                            IsSymlink = isSymlink
                        };

                        if (!isSymlink)
                            child.NoteWrite(subDir.LastWriteTimeUtc);

                        lock (node.Children) { node.Children.Add(child); }

                        if (!isSymlink && !excluded)
                        {
                            subdirs.Add((child, subDir, Summarize: depth + 1 >= _options.MaxDepth));
                        }
                    }
                    else if (entry is FileInfo file)
                    {
                        node.AddMarkers(FolderMarkerNames.FromFileName(file.Name));
                        AddFile(node, file, keepLargeFileNode: true);
                    }
                }
                catch (UnauthorizedAccessException) { }
                catch (IOException) { }
            }
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            MarkUnreadable(node);
            return;
        }

        CountDirectory(node.FullPath);

        // Recurse into subdirectories in parallel
        if (subdirs.Count > 0)
        {
            Parallel.ForEach(subdirs, _parallelOptions, item =>
            {
                if (item.Summarize)
                    SummarizeDirectory(item.Node, item.Dir, ct);
                else
                    ScanDirectoryRecursive(item.Node, depth + 1, ct);
            });
        }
    }

    /// <summary>
    /// Adds up everything below <paramref name="node"/> without creating nodes for it: the tree stops
    /// here (at --depth), the totals don't. Reparse points, virtual filesystems and --exclude names
    /// are skipped as in a full scan. Large files below this point don't get nodes either.
    /// </summary>
    private void SummarizeDirectory(TreeNode node, DirectoryInfo dir, CancellationToken ct)
    {
        node.Truncated = true;
        var pending = new Stack<DirectoryInfo>();
        pending.Push(dir);

        while (pending.Count > 0)
        {
            if (ct.IsCancellationRequested) return;

            var current = pending.Pop();
            var isOwnFolder = ReferenceEquals(current, dir);
            try
            {
                foreach (var entry in current.EnumerateFileSystemInfos("*", ListOneFolder))
                {
                    if (ct.IsCancellationRequested) return;

                    try
                    {
                        if (entry is DirectoryInfo subDir)
                        {
                            if ((subDir.Attributes & FileAttributes.ReparsePoint) != 0)
                                continue;

                            node.SummarizedDirectoryCount++;
                            node.NoteWrite(subDir.LastWriteTimeUtc);
                            if (!IsSkipped(subDir))
                                pending.Push(subDir);
                        }
                        else if (entry is FileInfo file)
                        {
                            // Markers deeper down belong to folders that get no node.
                            if (isOwnFolder)
                                node.AddMarkers(FolderMarkerNames.FromFileName(file.Name));
                            AddFile(node, file, keepLargeFileNode: false);
                        }
                    }
                    catch (UnauthorizedAccessException) { }
                    catch (IOException) { }
                }
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException)
            {
                if (isOwnFolder)
                    MarkUnreadable(node);
                else
                    _unreadable.Add(current.FullName);
                continue;
            }

            CountDirectory(current.FullName);
        }
    }

    // IgnoreInaccessible would also hide a folder that can't be opened at all: it would look empty
    // (0 B) instead of denied. Opening errors throw, and the callers record the folder as unreadable.
    private static readonly EnumerationOptions ListOneFolder = new()
    {
        IgnoreInaccessible = false,
        RecurseSubdirectories = false,
        AttributesToSkip = 0,
        ReturnSpecialDirectories = false
    };

    private void MarkUnreadable(TreeNode node)
    {
        node.AccessDenied = true;
        _unreadable.Add(node.FullPath);
    }

    private bool IsSkipped(DirectoryInfo dir) =>
        VirtualFsPaths.Contains(dir.FullName) ||
        (_options.ExcludeNames != null && _options.ExcludeNames.Contains(dir.Name));

    /// <summary>FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS; not in <see cref="FileAttributes"/>.</summary>
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;

    /// <summary>
    /// A placeholder whose data lives in the cloud (OneDrive "online-only" and other Cloud Files
    /// providers): it reports its full size but takes almost nothing on this disk.
    /// </summary>
    public static bool IsCloudOnly(FileAttributes attributes) =>
        (attributes & (RecallOnDataAccess | FileAttributes.Offline)) != 0;

    private static void AddFile(TreeNode node, FileInfo file, bool keepLargeFileNode)
    {
        long size;
        FileAttributes attributes;
        DateTime written;
        try { size = file.Length; attributes = file.Attributes; written = file.LastWriteTimeUtc; } catch { return; }

        Interlocked.Increment(ref node.OwnFileCountBacking);
        node.NoteWrite(written);

        if (IsCloudOnly(attributes))
        {
            // Counted as a file, but its size goes to its own total, not to the disk usage.
            Interlocked.Add(ref node.OwnCloudOnlySizeBacking, size);
            return;
        }

        var ext = file.Extension.ToLowerInvariant();
        if (string.IsNullOrEmpty(ext)) ext = "(no extension)";

        lock (node.FilesByExtension)
        {
            if (node.FilesByExtension.TryGetValue(ext, out var existing))
                node.FilesByExtension[ext] = existing + size;
            else
                node.FilesByExtension[ext] = size;
        }

        // Large files become child nodes (for drill-down, the largest-files list and file rules).
        // Their size reaches the directory total through that node, so it must not also go into
        // OwnSize, or it would be counted twice.
        if (keepLargeFileNode && size >= LargeFileThreshold)
        {
            var fileNode = new TreeNode
            {
                Name = file.Name,
                FullPath = file.FullName,
                IsDirectory = false,
                OwnSize = size,
                TotalSize = size,
                OwnNewestWrite = written,
            };
            lock (node.Children) { node.Children.Add(fileNode); }
        }
        else
        {
            Interlocked.Add(ref node.OwnSizeBacking, size);
        }
    }

    private void CountDirectory(string path)
    {
        var count = Interlocked.Increment(ref _directoriesScanned);
        var now = Environment.TickCount64;
        var last = Interlocked.Read(ref _lastProgressTicks);
        if (now - last > 100 && Interlocked.CompareExchange(ref _lastProgressTicks, now, last) == last)
        {
            Progress?.Invoke(count, path);
        }
    }

    public static IEnumerable<string> GetFixedDrives()
    {
        return DriveInfo.GetDrives()
            .Where(d => d.IsReady && d.DriveType == DriveType.Fixed)
            .Select(d => d.RootDirectory.FullName);
    }
}
