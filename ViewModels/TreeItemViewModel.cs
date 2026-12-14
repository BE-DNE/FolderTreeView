using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using FolderTreeView.Models;

namespace FolderTreeView.ViewModels;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }
}

/// <summary>Base class for every row in the tree.</summary>
public abstract class TreeItemViewModel : ObservableObject
{
    private bool _isExpanded;
    private bool _isSelected;

    protected TreeItemViewModel(FolderItemViewModel? parent, long size)
    {
        Parent = parent;
        Size = size;
        long parentSize = parent?.Size ?? size;
        PercentOfParent = parentSize > 0 ? 100.0 * size / parentSize : 0;
    }

    public FolderItemViewModel? Parent { get; }
    public abstract string Name { get; }
    public abstract string Icon { get; }
    public abstract string Details { get; }
    public abstract string FullPath { get; }
    public virtual bool HasWarning => false;

    public long Size { get; }
    public string SizeText => SizeFormatter.Format(Size);

    /// <summary>Share of the parent folder (0..100). Drives the bar.</summary>
    public double PercentOfParent { get; }
    public string PercentText => Parent is null ? "100 %" : $"{PercentOfParent:0.0} %";

    public ObservableCollection<TreeItemViewModel> Children { get; } = new();

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (Set(ref _isExpanded, value) && value) OnExpanded();
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    protected virtual void OnExpanded() { }
}

/// <summary>A folder. Its children are created only when it is expanded (lazy loading).</summary>
public sealed class FolderItemViewModel : TreeItemViewModel
{
    private static readonly TreeItemViewModel Placeholder = new PlaceholderItemViewModel();
    private bool _childrenLoaded;

    public FolderItemViewModel(DirEntry entry, FolderItemViewModel? parent)
        : base(parent, entry.TotalSize)
    {
        Entry = entry;
        if (entry.SubDirs.Count > 0 || entry.OwnFileCount > 0)
            Children.Add(Placeholder); // shows the expander arrow
    }

    public DirEntry Entry { get; }
    public override string Name => Entry.Name;
    public override string FullPath => Entry.FullPath;
    public override bool HasWarning => Entry.AccessDenied;

    public override string Icon => Entry.IsReparsePoint ? "🔗" : Parent is null ? "💽" : "📁";

    public override string Details
    {
        get
        {
            if (Entry.IsReparsePoint) return "link – not followed";
            var text = $"{Entry.TotalFileCount:N0} files, {Entry.TotalFolderCount:N0} folders";
            return Entry.AccessDenied ? text + "  ⚠ access denied" : text;
        }
    }

    protected override void OnExpanded() => EnsureChildren();

    public void EnsureChildren()
    {
        if (_childrenLoaded) return;
        _childrenLoaded = true;

        Children.Clear();
        var items = new List<TreeItemViewModel>(Entry.SubDirs.Count + 1);
        foreach (var dir in Entry.SubDirs)
            items.Add(new FolderItemViewModel(dir, this));
        if (Entry.OwnFileCount > 0)
            items.Add(new FilesItemViewModel(Entry, this));

        // Folders are already sorted; place the "files" row at its size position too.
        foreach (var item in items.OrderByDescending(i => i.Size))
            Children.Add(item);
    }
}

/// <summary>Represents the loose files directly inside a folder.</summary>
public sealed class FilesItemViewModel : TreeItemViewModel
{
    private readonly DirEntry _entry;

    public FilesItemViewModel(DirEntry entry, FolderItemViewModel parent) : base(parent, entry.OwnFilesSize)
        => _entry = entry;

    public override string Name => "[files in this folder]";
    public override string Icon => "📄";
    public override string Details => $"{_entry.OwnFileCount:N0} files";
    public override string FullPath => _entry.FullPath;
}

internal sealed class PlaceholderItemViewModel : TreeItemViewModel
{
    public PlaceholderItemViewModel() : base(null, 0) { }
    public override string Name => "Loading…";
    public override string Icon => "";
    public override string Details => "";
    public override string FullPath => "";
}

public static class SizeFormatter
{
    private static readonly string[] Units = { "B", "KB", "MB", "GB", "TB", "PB" };

    public static string Format(long bytes)
    {
        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes:N0} B" : $"{value:0.##} {Units[unit]}";
    }
}
