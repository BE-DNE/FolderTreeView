using System.IO.Enumeration;
using FolderTreeView.Models;

namespace FolderTreeView.Services;

public sealed record ScanProgress(long Folders, long Files, long Bytes, long Errors, string CurrentPath);

/// <summary>
/// Walks a drive (or folder) and builds a <see cref="DirEntry"/> tree with aggregated sizes.
/// Top levels are scanned in parallel; junctions / symlinks are not followed.
/// </summary>
public sealed class DriveScanner
{
    private const int ParallelDepth = 2;

    private static readonly EnumerationOptions Options = new()
    {
        IgnoreInaccessible = false, // only the folder itself is opened; we catch and flag access errors
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
        AttributesToSkip = 0, // include hidden and system files, they take space too
    };

    private long _folders;
    private long _files;
    private long _bytes;
    private long _errors;
    private volatile string _currentPath = string.Empty;

    public ScanProgress Snapshot() =>
        new(Interlocked.Read(ref _folders), Interlocked.Read(ref _files),
            Interlocked.Read(ref _bytes), Interlocked.Read(ref _errors), _currentPath);

    public Task<DirEntry> ScanAsync(string rootPath, CancellationToken ct) =>
        Task.Run(() =>
        {
            var root = new DirEntry(rootPath, null);
            ScanDirectory(root, rootPath, 0, ct);
            return root;
        }, ct);

    private void ScanDirectory(DirEntry node, string path, int depth, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _currentPath = path;
        Interlocked.Increment(ref _folders);

        long ownSize = 0;
        int ownCount = 0;

        try
        {
            var entries = new FileSystemEnumerable<(string Name, bool IsDir, long Length, bool IsReparse)>(
                path,
                (ref FileSystemEntry e) => (
                    e.FileName.ToString(),
                    e.IsDirectory,
                    e.IsDirectory ? 0L : e.Length,
                    (e.Attributes & FileAttributes.ReparsePoint) != 0),
                Options);

            foreach (var entry in entries)
            {
                if (entry.IsDir)
                {
                    node.SubDirs.Add(new DirEntry(entry.Name, node) { IsReparsePoint = entry.IsReparse });
                }
                else
                {
                    ownSize += entry.Length;
                    ownCount++;
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            node.AccessDenied = true;
            Interlocked.Increment(ref _errors);
        }

        node.OwnFilesSize = ownSize;
        node.OwnFileCount = ownCount;
        Interlocked.Add(ref _files, ownCount);
        Interlocked.Add(ref _bytes, ownSize);

        // Junctions / symlinks (e.g. "Documents and Settings", OneDrive links) are listed but not followed.
        var toScan = node.SubDirs.Where(d => !d.IsReparsePoint).ToList();

        if (depth < ParallelDepth && toScan.Count > 1)
        {
            Parallel.ForEach(toScan,
                new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Environment.ProcessorCount },
                child => ScanDirectory(child, Path.Combine(path, child.Name), depth + 1, ct));
        }
        else
        {
            foreach (var child in toScan)
                ScanDirectory(child, Path.Combine(path, child.Name), depth + 1, ct);
        }

        // Aggregate totals bottom-up and sort children largest first.
        long total = ownSize, files = ownCount, folders = node.SubDirs.Count;
        foreach (var child in node.SubDirs)
        {
            total += child.TotalSize;
            files += child.TotalFileCount;
            folders += child.TotalFolderCount;
        }
        node.TotalSize = total;
        node.TotalFileCount = files;
        node.TotalFolderCount = folders;
        node.SubDirs.Sort((a, b) => b.TotalSize.CompareTo(a.TotalSize));
        node.SubDirs.TrimExcess();
    }
}
