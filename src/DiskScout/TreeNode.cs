namespace DiskScout;

public class TreeNode
{
    public string Name { get; set; } = "";
    public string FullPath { get; set; } = "";
    public bool IsDirectory { get; set; }
    public long OwnSizeBacking;

    /// <summary>
    /// Bytes of this directory's own files that are not child nodes. Large files are kept as
    /// child nodes and reach <see cref="TotalSize"/> through them instead.
    /// </summary>
    public long OwnSize
    {
        get => Interlocked.Read(ref OwnSizeBacking);
        set => Interlocked.Exchange(ref OwnSizeBacking, value);
    }
    public long TotalSize { get; set; }
    public int OwnFileCountBacking;
    public int OwnFileCount
    {
        get => Interlocked.CompareExchange(ref OwnFileCountBacking, 0, 0);
        set => Interlocked.Exchange(ref OwnFileCountBacking, value);
    }
    public int FileCount { get; set; }
    public int DirectoryCount { get; set; }
    public List<TreeNode> Children { get; set; } = [];
    public bool AccessDenied { get; set; }
    public bool IsSymlink { get; set; }

    /// <summary>
    /// The folder is at --depth: everything below it is counted in its sizes, but its subfolders
    /// and large files have no nodes of their own.
    /// </summary>
    public bool Truncated { get; set; }

    /// <summary>Subfolders of a <see cref="Truncated"/> folder: counted, but not kept as nodes.</summary>
    public int SummarizedDirectoryCount { get; set; }

    public long OwnCloudOnlySizeBacking;

    /// <summary>
    /// Reported size of this folder's own cloud-only placeholders (OneDrive "online-only" files).
    /// They take almost no space on the disk, so they are left out of <see cref="OwnSize"/>.
    /// </summary>
    public long OwnCloudOnlySize
    {
        get => Interlocked.Read(ref OwnCloudOnlySizeBacking);
        set => Interlocked.Exchange(ref OwnCloudOnlySizeBacking, value);
    }

    /// <summary><see cref="OwnCloudOnlySize"/> of this folder and everything below it.</summary>
    public long CloudOnlySize { get; set; }

    /// <summary>UTC ticks behind <see cref="OwnNewestWrite"/>; 0 when nothing was seen. Updated by the parallel scan.</summary>
    public long OwnNewestWriteTicks;

    /// <summary>
    /// The newest last-write time (UTC) of the files and subfolders directly in this folder (for a
    /// file node, its own). A folder's last-write time changes when entries are added, removed or
    /// renamed in it.
    /// </summary>
    public DateTime? OwnNewestWrite
    {
        get => Interlocked.Read(ref OwnNewestWriteTicks) is var ticks and > 0 ? new DateTime(ticks, DateTimeKind.Utc) : null;
        set => Interlocked.Exchange(ref OwnNewestWriteTicks, value?.Ticks ?? 0);
    }

    /// <summary>The newest last-write time (UTC) in this folder and everything below it; null when it holds nothing.</summary>
    public DateTime? NewestWrite { get; set; }

    /// <summary>Keeps <paramref name="utc"/> in <see cref="OwnNewestWrite"/> if it is newer. Safe to call from several threads.</summary>
    public void NoteWrite(DateTime utc)
    {
        var ticks = utc.Ticks;
        var current = Interlocked.Read(ref OwnNewestWriteTicks);
        while (ticks > current)
        {
            var seen = Interlocked.CompareExchange(ref OwnNewestWriteTicks, ticks, current);
            if (seen == current) return;
            current = seen;
        }
    }

    /// <summary>Bits of <see cref="Markers"/>; updated by the parallel scan.</summary>
    public int MarkersBacking;

    /// <summary>Marker files directly in this folder (pyvenv.cfg, Cargo.toml, a .csproj, ...).</summary>
    public FolderMarkers Markers
    {
        get => (FolderMarkers)Volatile.Read(ref MarkersBacking);
        set => Volatile.Write(ref MarkersBacking, (int)value);
    }

    public void AddMarkers(FolderMarkers markers)
    {
        if (markers != FolderMarkers.None)
            Interlocked.Or(ref MarkersBacking, (int)markers);
    }

    /// <summary>The folder this node is in; null for the scanned folder. Set by <see cref="ComputeTotals"/>.</summary>
    public TreeNode? Parent { get; set; }

    public Dictionary<string, long> FilesByExtension { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public void ComputeTotals()
    {
        foreach (var child in Children)
        {
            child.Parent = this;
            if (child.IsDirectory && !child.IsSymlink)
                child.ComputeTotals();
            else if (!child.IsDirectory)
                child.NewestWrite = child.OwnNewestWrite;
        }

        TotalSize = OwnSize;
        FileCount = OwnFileCount;
        DirectoryCount = SummarizedDirectoryCount;
        CloudOnlySize = OwnCloudOnlySize;
        NewestWrite = OwnNewestWrite;

        foreach (var child in Children)
        {
            if (child.IsSymlink) continue;

            if (child.NewestWrite > NewestWrite || (NewestWrite == null && child.NewestWrite != null))
                NewestWrite = child.NewestWrite;

            TotalSize += child.TotalSize;
            if (child.IsDirectory)
            {
                DirectoryCount += 1 + child.DirectoryCount;
                FileCount += child.FileCount;
                CloudOnlySize += child.CloudOnlySize;
            }

            // Merge extension stats upward
            foreach (var (ext, size) in child.FilesByExtension)
            {
                if (FilesByExtension.TryGetValue(ext, out var existing))
                    FilesByExtension[ext] = existing + size;
                else
                    FilesByExtension[ext] = size;
            }
        }
    }

    public void SortBySize()
    {
        Children.Sort((a, b) => b.TotalSize.CompareTo(a.TotalSize));
        foreach (var child in Children)
        {
            if (child.IsDirectory)
                child.SortBySize();
        }
    }

    /// <summary>
    /// Prune children smaller than the threshold to save memory.
    /// Pruned size is kept in a synthetic "[other]" node.
    /// </summary>
    public void Prune(long minSize)
    {
        if (!IsDirectory) return;

        long prunedSize = 0;
        int prunedCount = 0;
        var kept = new List<TreeNode>();

        foreach (var child in Children)
        {
            if (child.TotalSize >= minSize)
            {
                child.Prune(minSize);
                kept.Add(child);
            }
            else
            {
                prunedSize += child.TotalSize;
                prunedCount++;
            }
        }

        if (prunedCount > 0)
        {
            kept.Add(new TreeNode
            {
                Name = $"[{prunedCount} small items]",
                FullPath = FullPath,
                IsDirectory = false,
                TotalSize = prunedSize,
                OwnSize = prunedSize
            });
        }

        Children = kept;
    }
}
