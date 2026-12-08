namespace DiskScout;

/// <summary>
/// Files whose presence says what a folder is. The scanner records them while listing the folder,
/// so rules can ask a node (or its <see cref="TreeNode.Parent"/>) instead of reading the disk.
/// </summary>
[Flags]
public enum FolderMarkers
{
    None = 0,

    /// <summary><c>pyvenv.cfg</c>: the folder is a Python virtual environment.</summary>
    PyVenvCfg = 1 << 0,

    /// <summary><c>CACHEDIR.TAG</c>: the folder is a cache its tool can rebuild (https://bford.info/cachedir/).</summary>
    CacheDirTag = 1 << 1,

    /// <summary>A <c>.csproj</c>, <c>.fsproj</c> or <c>.vbproj</c> file: a .NET project.</summary>
    DotNetProject = 1 << 2,

    /// <summary><c>Cargo.toml</c>: a Rust project.</summary>
    CargoToml = 1 << 3,

    /// <summary><c>package.json</c>: a JavaScript project.</summary>
    PackageJson = 1 << 4,

    /// <summary><c>build.gradle</c> or <c>build.gradle.kts</c>: a Gradle project.</summary>
    GradleBuild = 1 << 5,

    /// <summary><c>.git</c> as a file, not a folder: a git worktree or submodule checkout.</summary>
    GitFile = 1 << 6,
}

public static class FolderMarkerNames
{
    /// <summary>The marker a file of this name stands for; None for any other file.</summary>
    public static FolderMarkers FromFileName(string name)
    {
        if (name.Equals("pyvenv.cfg", StringComparison.OrdinalIgnoreCase)) return FolderMarkers.PyVenvCfg;
        if (name.Equals("CACHEDIR.TAG", StringComparison.Ordinal)) return FolderMarkers.CacheDirTag;
        if (name.Equals("Cargo.toml", StringComparison.Ordinal)) return FolderMarkers.CargoToml;
        if (name.Equals("package.json", StringComparison.Ordinal)) return FolderMarkers.PackageJson;
        if (name.Equals("build.gradle", StringComparison.Ordinal) || name.Equals("build.gradle.kts", StringComparison.Ordinal))
            return FolderMarkers.GradleBuild;
        if (name.Equals(".git", StringComparison.Ordinal)) return FolderMarkers.GitFile;
        if (name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase))
            return FolderMarkers.DotNetProject;
        return FolderMarkers.None;
    }
}
