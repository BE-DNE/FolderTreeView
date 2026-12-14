using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FolderTreeView.Services;
using FolderTreeView.ViewModels;

namespace FolderTreeView;

public partial class MainWindow : Window
{
    private const int DefaultExpandCount = 5;

    private readonly ObservableCollection<TreeItemViewModel> _rootItems = new();
    private readonly DispatcherTimer _progressTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private CancellationTokenSource? _cts;
    private DriveScanner? _scanner;
    private Stopwatch _stopwatch = new();
    private FolderItemViewModel? _root;

    private sealed record DriveChoice(DriveInfo Drive, string Display);

    public MainWindow()
    {
        InitializeComponent();
        FolderTree.ItemsSource = _rootItems;
        _progressTimer.Tick += (_, _) => ShowProgress();

        // Keep the window usable when it is dragged to a screen with a different resolution / scale.
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, MonitorHelper.FitWindowToCurrentMonitor, this);
        SourceInitialized += (_, _) => MonitorHelper.FitWindowToCurrentMonitor(this);

        LoadDrives();
        Loaded += async (_, _) =>
        {
            if (DriveCombo.SelectedItem is not null)
                await StartScanAsync();
        };
    }

    private void LoadDrives()
    {
        var drives = new List<DriveChoice>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady) continue;
                string label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? d.DriveType.ToString() : d.VolumeLabel;
                string display = $"{d.Name.TrimEnd('\\')}  {label}  —  {SizeFormatter.Format(d.AvailableFreeSpace)} free of {SizeFormatter.Format(d.TotalSize)}";
                drives.Add(new DriveChoice(d, display));
            }
            catch (IOException) { /* drive went away */ }
            catch (UnauthorizedAccessException) { }
        }

        DriveCombo.ItemsSource = drives;

        // Optional command line argument, e.g. "FolderTreeView.exe D:"; default is the system drive (C:).
        string? wanted = Environment.GetCommandLineArgs().Skip(1).FirstOrDefault()
                         ?? Path.GetPathRoot(Environment.SystemDirectory);
        DriveCombo.SelectedItem =
            drives.FirstOrDefault(d => wanted != null &&
                d.Drive.Name.StartsWith(wanted.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            ?? drives.FirstOrDefault();
    }

    private void DriveCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DriveCombo.SelectedItem is not DriveChoice choice) return;
        try
        {
            var d = choice.Drive;
            long used = d.TotalSize - d.TotalFreeSpace;
            DriveSummary.Text = $"{d.Name}  {d.DriveFormat}   Used {SizeFormatter.Format(used)} of {SizeFormatter.Format(d.TotalSize)}  ({SizeFormatter.Format(d.TotalFreeSpace)} free)";
            DriveUsageBar.Value = d.TotalSize > 0 ? 100.0 * used / d.TotalSize : 0;
        }
        catch (IOException ex)
        {
            DriveSummary.Text = ex.Message;
        }
    }

    private async void Scan_Click(object sender, RoutedEventArgs e) => await StartScanAsync();

    private void Cancel_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private async Task StartScanAsync()
    {
        if (DriveCombo.SelectedItem is not DriveChoice choice || _cts is not null) return;

        _cts = new CancellationTokenSource();
        _scanner = new DriveScanner();
        _rootItems.Clear();
        _root = null;
        SetBusy(true);
        _stopwatch = Stopwatch.StartNew();
        _progressTimer.Start();

        try
        {
            var rootEntry = await _scanner.ScanAsync(choice.Drive.RootDirectory.FullName, _cts.Token);
            _stopwatch.Stop();

            _root = new FolderItemViewModel(rootEntry, null);
            _rootItems.Add(_root);
            _root.IsExpanded = true;
            _root.IsSelected = true;
            ExpandLargest(_root, DefaultExpandCount);

            var p = _scanner.Snapshot();
            StatusText.Text = $"Scanned {p.Folders:N0} folders, {p.Files:N0} files, {SizeFormatter.Format(p.Bytes)} in {_stopwatch.Elapsed:mm\\:ss}" +
                              (p.Errors > 0 ? $"  —  {p.Errors:N0} folders could not be read (run as administrator to include them)" : "");
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Scan cancelled.";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Scan failed: " + ex.Message;
        }
        finally
        {
            _progressTimer.Stop();
            _cts.Dispose();
            _cts = null;
            SetBusy(false);
        }
    }

    private void ShowProgress()
    {
        if (_scanner is null) return;
        var p = _scanner.Snapshot();
        StatusText.Text = $"Scanning… {p.Folders:N0} folders, {p.Files:N0} files, {SizeFormatter.Format(p.Bytes)}  ({_stopwatch.Elapsed:mm\\:ss})   {p.CurrentPath}";
    }

    private void SetBusy(bool busy)
    {
        BusyBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        ScanButton.IsEnabled = !busy;
        DriveCombo.IsEnabled = !busy;
        CancelButton.IsEnabled = busy;
        ExpandTopButton.IsEnabled = !busy && _root is not null;
        CollapseButton.IsEnabled = !busy && _root is not null;
        Cursor = busy ? Cursors.AppStarting : null;
    }

    /// <summary>Expands the <paramref name="count"/> largest subfolders of <paramref name="folder"/>.</summary>
    private static void ExpandLargest(FolderItemViewModel folder, int count)
    {
        folder.IsExpanded = true;
        folder.EnsureChildren();
        foreach (var child in folder.Children.OfType<FolderItemViewModel>()
                     .Where(c => c.Children.Count > 0 && !c.Entry.IsReparsePoint)
                     .Take(count))
        {
            child.IsExpanded = true;
        }
    }

    private void ExpandTop_Click(object sender, RoutedEventArgs e)
    {
        if (_root is not null) ExpandLargest(_root, DefaultExpandCount);
    }

    private void Collapse_Click(object sender, RoutedEventArgs e)
    {
        if (_root is null) return;
        foreach (var child in _root.Children) Collapse(child);

        static void Collapse(TreeItemViewModel item)
        {
            if (!item.IsExpanded) return;
            foreach (var c in item.Children) Collapse(c);
            item.IsExpanded = false;
        }
    }

    private TreeItemViewModel? Selected => FolderTree.SelectedItem as TreeItemViewModel;

    private void FolderTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (_cts is null && Selected is { } item && !string.IsNullOrEmpty(item.FullPath))
            StatusText.Text = $"{item.FullPath}   —   {item.SizeText}   ({item.Details})";
    }

    private void FolderTree_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Select the item under the mouse so the context menu acts on it.
        var source = e.OriginalSource as DependencyObject;
        while (source is not null and not TreeViewItem)
            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        if (source is TreeViewItem tvi)
        {
            tvi.IsSelected = true;
            tvi.Focus();
        }
    }

    private void FolderTree_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Double click on the "[files in this folder]" row opens the folder in Explorer.
        if (Selected is FilesItemViewModel files) OpenInExplorer(files.FullPath);
    }

    private void OpenInExplorer_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is { } item) OpenInExplorer(item.FullPath);
    }

    private static void OpenInExplorer(string path)
    {
        if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Open in Explorer", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void CopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is { } item && !string.IsNullOrEmpty(item.FullPath))
            Clipboard.SetText(item.FullPath);
    }

    private void ExpandSelectedTop_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is FolderItemViewModel folder) ExpandLargest(folder, DefaultExpandCount);
    }

    protected override void OnClosed(EventArgs e)
    {
        _cts?.Cancel();
        base.OnClosed(e);
    }
}
