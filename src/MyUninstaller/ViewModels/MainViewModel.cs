using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using MyUninstaller.Converters;
using MyUninstaller.Models;
using MyUninstaller.Services;

namespace MyUninstaller.ViewModels;

public enum Category { All, Recent, Large, StoreApps, Broken, Startup, Extensions, Monitor, History, Settings }

public enum SortColumn { Name, Size, Date }

public sealed partial class MainViewModel : ObservableObject
{
    private static long LargeThreshold => AppSettings.Current.LargeThresholdMb * 1024L * 1024;
    private static TimeSpan RecentWindow => TimeSpan.FromDays(AppSettings.Current.RecentDays);

    private readonly ObservableCollection<InstalledProgram> _programs = [];
    private readonly ListCollectionView _view;
    private readonly DispatcherTimer _searchDebounce;
    private CancellationTokenSource? _backgroundWork;
    private bool _suppressSelectionUpdates;

    public MainViewModel()
    {
        _view = (ListCollectionView)CollectionViewSource.GetDefaultView(_programs);
        _view.Filter = Matches;
        _view.CustomSort = new ProgramComparer(SortColumn.Name, descending: false);

        _searchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _searchDebounce.Tick += (_, _) =>
        {
            _searchDebounce.Stop();
            RefreshView();
        };

        AppSettings.Changed += RefreshView;
    }

    public ICollectionView Programs => _view;

    // ---- Tool pages ----

    public StartupViewModel Startup { get; } = new();
    public ExtensionsViewModel Extensions { get; } = new();
    public MonitorViewModel Monitor { get; } = new();
    public HistoryViewModel History { get; } = new();
    public SettingsViewModel Settings { get; } = new();

    /// <summary>The program list pages share the search box, list and action bar.</summary>
    public bool IsProgramPage => Category <= Category.Broken;

    // ---- Sidebar ----

    [ObservableProperty]
    public partial Category Category { get; set; } = Category.All;

    partial void OnCategoryChanged(Category value)
    {
        OnPropertyChanged(nameof(PageTitle));
        OnPropertyChanged(nameof(IsProgramPage));
        switch (value)
        {
            case Category.Startup: _ = Startup.EnsureLoadedAsync(); break;
            case Category.Extensions: _ = Extensions.EnsureLoadedAsync(); break;
            case Category.History: History.Refresh(); break;
            case Category.Settings: Settings.RefreshData(); break;
            default: RefreshView(); break;
        }
    }

    [ObservableProperty]
    public partial int AllCount { get; set; }

    [ObservableProperty]
    public partial int RecentCount { get; set; }

    [ObservableProperty]
    public partial int LargeCount { get; set; }

    [ObservableProperty]
    public partial int StoreCount { get; set; }

    [ObservableProperty]
    public partial int BrokenCount { get; set; }

    public string PageTitle => Category switch
    {
        Category.Recent => "Recently installed",
        Category.Large => "Large programs",
        Category.StoreApps => "Windows apps",
        Category.Broken => "Broken entries",
        Category.Startup => "Startup",
        Category.Extensions => "Browser extensions",
        Category.Monitor => "Install monitor",
        Category.History => "History",
        Category.Settings => "Settings",
        _ => "All programs",
    };

    // ---- Search and sort ----

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    partial void OnSearchTextChanged(string value)
    {
        _searchDebounce.Stop();
        _searchDebounce.Start();
    }

    [ObservableProperty]
    public partial SortColumn SortColumn { get; set; } = SortColumn.Name;

    [ObservableProperty]
    public partial bool SortDescending { get; set; }

    [RelayCommand]
    private void SortBy(SortColumn column)
    {
        if (SortColumn == column)
            SortDescending = !SortDescending;
        else
        {
            SortColumn = column;
            // Names read best A→Z, sizes and dates biggest / newest first.
            SortDescending = column != SortColumn.Name;
        }
        _view.CustomSort = new ProgramComparer(SortColumn, SortDescending);
    }

    // ---- State ----

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial int VisibleCount { get; set; }

    [ObservableProperty]
    public partial string EmptyText { get; set; } = "";

    [ObservableProperty]
    public partial int CheckedCount { get; set; }

    [ObservableProperty]
    public partial long CheckedBytes { get; set; }

    public bool HasChecked => CheckedCount > 0;

    public string SelectionText => CheckedCount switch
    {
        0 => "Select programs to uninstall them together",
        1 => "1 selected",
        _ => $"{CheckedCount} selected",
    };

    public string SelectionBytesText => CheckedBytes > 0 ? Format.Bytes(CheckedBytes) : "";

    /// <summary>Header checkbox: true when every visible row is checked, null when some are.</summary>
    public bool? AllVisibleChecked
    {
        get
        {
            int visible = 0, checkedVisible = 0;
            foreach (InstalledProgram p in _view)
            {
                visible++;
                if (p.IsChecked) checkedVisible++;
            }
            return checkedVisible == 0 ? false : checkedVisible == visible ? true : null;
        }
        set
        {
            var check = value == true;
            _suppressSelectionUpdates = true;
            foreach (InstalledProgram p in _view)
                p.IsChecked = check;
            _suppressSelectionUpdates = false;
            UpdateSelection();
        }
    }

    [ObservableProperty]
    public partial UninstallFlowViewModel? Flow { get; set; }

    // ---- Loading ----

    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (IsLoading) return;
        IsLoading = true;

        _backgroundWork?.Cancel();
        _backgroundWork = new CancellationTokenSource();
        var token = _backgroundWork.Token;

        var previouslyChecked = _programs.Where(p => p.IsChecked).Select(p => p.KeyName).ToHashSet();
        var desktop = Task.Run(ProgramScanner.Scan);
        var store = Task.Run(StoreApps.Scan);
        var scanned = (await desktop).Concat(await store).ToList();

        foreach (var p in _programs) p.PropertyChanged -= OnProgramChanged;
        _programs.Clear();
        foreach (var p in scanned)
        {
            p.IsChecked = previouslyChecked.Contains(p.KeyName);
            p.PropertyChanged += OnProgramChanged;
            _programs.Add(p);
        }

        UpdateSizes();
        RefreshView();
        UpdateSelection();
        IsLoading = false;

        // Icons and missing sizes fill in after the list is already on screen.
        _ = IconLoader.LoadAsync(scanned, token);
        _ = MeasureMissingSizesAsync(scanned, token);
    }

    private async Task MeasureMissingSizesAsync(List<InstalledProgram> programs, CancellationToken token)
    {
        var missing = programs.Where(p => p.SizeBytes == 0 && p.InstallLocation.Length > 0).ToList();
        if (missing.Count == 0) return;

        try
        {
            await Task.Run(() => Parallel.ForEach(missing,
                new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = token },
                p => p.SizeBytes = ProgramScanner.MeasureFolder(p.InstallLocation, token)), token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        UpdateSizes();
        RefreshView();
        UpdateSelection();
    }

    private void UpdateSizes()
    {
        var max = _programs.Count == 0 ? 0 : _programs.Max(p => p.SizeBytes);
        foreach (var p in _programs)
            p.SizeRatio = max > 0 ? (double)p.SizeBytes / max : 0;
    }

    private void RefreshView()
    {
        var cutoff = DateTime.Now - RecentWindow;
        AllCount = _programs.Count(p => p.IsDesktop);
        RecentCount = _programs.Count(p => p.IsDesktop && p.InstallDate >= cutoff);
        LargeCount = _programs.Count(p => p.IsDesktop && p.SizeBytes >= LargeThreshold);
        StoreCount = _programs.Count(p => p.IsStoreApp);
        BrokenCount = _programs.Count(p => p.IsBroken);

        _view.Refresh();
        VisibleCount = _view.Count;
        EmptyText = SearchText.Trim().Length > 0
            ? $"No programs match “{SearchText.Trim()}”"
            : Category switch
            {
                Category.Recent => AppSettings.Current.RecentDays == 1
                    ? "Nothing was installed in the last day"
                    : $"Nothing was installed in the last {AppSettings.Current.RecentDays} days",
                Category.Large => $"No programs larger than {Format.Bytes(LargeThreshold)}",
                Category.StoreApps => "No removable Windows apps found",
                Category.Broken => "No broken entries. Every program has its uninstaller",
                _ => "No programs found",
            };
        OnPropertyChanged(nameof(AllVisibleChecked));
    }

    private bool Matches(object item)
    {
        var p = (InstalledProgram)item;
        if ((Category == Category.StoreApps) != p.IsStoreApp) return false;
        switch (Category)
        {
            case Category.Recent when !(p.InstallDate >= DateTime.Now - RecentWindow):
            case Category.Large when p.SizeBytes < LargeThreshold:
            case Category.Broken when !p.IsBroken:
                return false;
        }

        var q = SearchText.Trim();
        return q.Length == 0 ||
               p.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
               p.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    private void OnProgramChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(InstalledProgram.IsChecked) && !_suppressSelectionUpdates)
            UpdateSelection();
    }

    private void UpdateSelection()
    {
        CheckedCount = _programs.Count(p => p.IsChecked);
        CheckedBytes = _programs.Where(p => p.IsChecked).Sum(p => p.SizeBytes);
        OnPropertyChanged(nameof(HasChecked));
        OnPropertyChanged(nameof(SelectionText));
        OnPropertyChanged(nameof(SelectionBytesText));
        OnPropertyChanged(nameof(AllVisibleChecked));
    }

    // ---- Uninstall ----

    [RelayCommand]
    private void UninstallChecked()
    {
        var targets = _programs.Where(p => p.IsChecked).ToList();
        if (targets.Count == 0) return;
        // A batch of only broken entries can't run any uninstaller, so go straight to force.
        OpenFlow(targets, force: targets.All(p => p.IsBroken));
    }

    [RelayCommand]
    private void UninstallOne(InstalledProgram? program)
    {
        if (program is not null) OpenFlow([program], force: program.IsBroken);
    }

    [RelayCommand(CanExecute = nameof(CanForceUninstall))]
    private void ForceUninstall(InstalledProgram? program)
    {
        if (program is not null) OpenFlow([program], force: true);
    }

    private static bool CanForceUninstall(InstalledProgram? program) => program is { IsDesktop: true };

    private static bool IsDesktopProgram(InstalledProgram? program) => program is { IsDesktop: true };

    private static bool HasFolder(InstalledProgram? program) => program is { InstallLocation.Length: > 0, IsDesktop: true };

    private void OpenFlow(IReadOnlyList<InstalledProgram> programs, bool force)
    {
        if (Flow is not null) return;
        Flow = new UninstallFlowViewModel(programs, force, async anyRemoved =>
        {
            Flow = null;
            if (Category == Category.History) History.Refresh();
            if (anyRemoved) await RefreshAsync();
        });
    }

    // ---- Row menu ----

    [RelayCommand(CanExecute = nameof(HasFolder))]
    private static void OpenFolder(InstalledProgram? p)
    {
        if (p is null || !Directory.Exists(p.InstallLocation)) return;
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{p.InstallLocation}\"") { UseShellExecute = true });
    }

    [RelayCommand(CanExecute = nameof(IsDesktopProgram))]
    private static void OpenInRegistry(InstalledProgram? p)
    {
        if (p is null) return;
        try
        {
            // Regedit opens at the last key it showed, so set that first.
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Applets\Regedit");
            key.SetValue("LastKey", "Computer\\" + p.RegistryPath);
            Process.Start(new ProcessStartInfo("regedit.exe") { UseShellExecute = true });
        }
        catch (Win32Exception) { /* UAC declined */ }
    }

    [RelayCommand]
    private static void SearchWeb(InstalledProgram? p)
    {
        if (p is null) return;
        var url = "https://www.google.com/search?q=" + Uri.EscapeDataString(p.Name);
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    [RelayCommand]
    private static void CopyName(InstalledProgram? p)
    {
        if (p is null) return;
        try { Clipboard.SetText(p.Name); } catch { /* clipboard busy */ }
    }

    private sealed class ProgramComparer(SortColumn column, bool descending) : IComparer
    {
        public int Compare(object? x, object? y)
        {
            var a = (InstalledProgram)x!;
            var b = (InstalledProgram)y!;
            var result = column switch
            {
                SortColumn.Size => a.SizeBytes.CompareTo(b.SizeBytes),
                SortColumn.Date => Nullable.Compare(a.InstallDate, b.InstallDate),
                _ => 0,
            };
            if (descending) result = -result;
            // Ties (and the Name column) fall back to A→Z, or Z→A when sorting by name descending.
            if (result == 0)
            {
                result = string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
                if (descending && column == SortColumn.Name) result = -result;
            }
            return result;
        }
    }
}
