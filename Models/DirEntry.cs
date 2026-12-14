namespace FolderTreeView.Models;

/// <summary>
/// One scanned directory. Sizes are totals including all files and subfolders below it.
/// The full path is rebuilt from the parent chain on demand to keep memory low on large drives.
/// </summary>
public sealed class DirEntry
{
    public DirEntry(string name, DirEntry? parent)
    {
        Name = name;
        Parent = parent;
    }

    public string Name { get; }
    public DirEntry? Parent { get; }

    /// <summary>Subfolders (sorted by size, descending, once the scan completes).</summary>
    public List<DirEntry> SubDirs { get; } = new();

    /// <summary>Bytes of the files directly inside this folder.</summary>
    public long OwnFilesSize { get; set; }

    /// <summary>Number of files directly inside this folder.</summary>
    public int OwnFileCount { get; set; }

    /// <summary>Total bytes of this folder including everything below it.</summary>
    public long TotalSize { get; set; }

    /// <summary>Total number of files including everything below it.</summary>
    public long TotalFileCount { get; set; }

    /// <summary>Total number of subfolders including everything below it.</summary>
    public long TotalFolderCount { get; set; }

    /// <summary>True when this folder (or part of it) could not be read.</summary>
    public bool AccessDenied { get; set; }

    /// <summary>True for junctions / symbolic links, which are not followed (avoids double counting).</summary>
    public bool IsReparsePoint { get; init; }

    public string FullPath
    {
        get
        {
            if (Parent is null) return Name;
            return Path.Combine(Parent.FullPath, Name);
        }
    }
}
