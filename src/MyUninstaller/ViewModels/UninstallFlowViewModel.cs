using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MyUninstaller.Converters;
using MyUninstaller.Models;
using MyUninstaller.Services;

namespace MyUninstaller.ViewModels;

public enum FlowStage { Confirm, Busy, Leftovers, Done }

public sealed class ResultItem(UninstallResult result)
{
    public InstalledProgram Program => result.Program;
    public UninstallOutcome Outcome => result.Outcome;

    public string StatusText => result.Outcome switch
    {
        UninstallOutcome.Removed => "Removed",
        UninstallOutcome.StillInstalled => "Still installed",
        UninstallOutcome.Skipped => result.Message ?? "Skipped",
        _ => result.Message ?? "Failed",
    };
}

/// <summary>
/// Confirm → (restore point) → run each uninstaller → scan for leftovers →
/// review and delete leftovers → summary.
/// </summary>
public sealed partial class UninstallFlowViewModel : ObservableObject
{
    private readonly Action<bool> _onClosed;
    private CancellationTokenSource? _skip;
    private long _leftoverBytesFreed;
    private IReadOnlyList<Leftover> _removedLeftovers = [];
    private HashSet<string> _installDirs = [];

    /// <param name="force">
    /// Skip the program's own uninstaller and go straight to removing its files and registry
    /// entries. For broken programs whose uninstaller is missing or fails.
    /// </param>
    public UninstallFlowViewModel(IReadOnlyList<InstalledProgram> programs, bool force, Action<bool> onClosed)
    {
        Programs = programs;
        IsForce = force;
        _onClosed = onClosed;
        TotalBytes = programs.Sum(p => p.SizeBytes);
        var settings = AppSettings.Current;
        QuietUninstall = programs.Count > 1 && settings.QuietForBatches;
        ScanLeftovers = settings.ScanLeftoversByDefault;
        CreateRestorePoint = settings.RestorePointByDefault && SystemInfo.IsAdmin;
    }

    public bool IsForce { get; }

    public IReadOnlyList<InstalledProgram> Programs { get; }
    public long TotalBytes { get; }

    // ---- Confirm ----

    public string ConfirmTitle => (IsForce ? "Force uninstall " : "Uninstall ") +
        (Programs.Count == 1 ? $"{Programs[0].Name}?" : $"{Programs.Count} programs?");

    public string ConfirmDetail
    {
        get
        {
            var how = IsForce
                ? "Skips the uninstaller and finds the program's files and registry entries directly. You review everything before it is deleted."
                : Programs.All(p => p.IsStoreApp)
                    ? "Windows removes it directly."
                    : Programs.Count == 1
                        ? "Its own uninstaller will open next."
                        : "Each program's own uninstaller will open, one after another.";
            // A broken entry's size is only the registry's old estimate, so force mode makes no promise.
            return TotalBytes > 0 && !IsForce ? $"Frees about {Format.Bytes(TotalBytes)}. {how}" : how;
        }
    }

    public string ConfirmAction => IsForce ? "Find files" : "Uninstall";

    public bool ShowScanOption => !IsForce && !Programs.All(p => p.IsStoreApp);

    public bool ShowQuietOption => !IsForce && Programs.Any(p => p.SupportsQuiet);

    public string QuietHint => Programs.Count(p => p.SupportsQuiet) switch
    {
        var n when n == Programs.Count => "No uninstaller windows to click through",
        var n => $"For {n} of {Programs.Count} programs that support it, the rest open as usual",
    };

    [ObservableProperty]
    public partial bool QuietUninstall { get; set; }

    [ObservableProperty]
    public partial bool ScanLeftovers { get; set; } = true;

    [ObservableProperty]
    public partial bool CreateRestorePoint { get; set; }

    public bool CanCreateRestorePoint => SystemInfo.IsAdmin;

    public string RestorePointHint => SystemInfo.IsAdmin
        ? "Lets you undo the changes from Windows System Restore"
        : "Needs the app to run as administrator";

    // ---- Busy (restore point, uninstalling, scanning, cleaning) ----

    [ObservableProperty]
    public partial FlowStage Stage { get; set; } = FlowStage.Confirm;

    partial void OnStageChanged(FlowStage value) => OnPropertyChanged(nameof(DialogWidth));

    public double DialogWidth => Stage == FlowStage.Leftovers ? 640 : 480;

    [ObservableProperty]
    public partial InstalledProgram? Current { get; set; }

    [ObservableProperty]
    public partial string BusyTitle { get; set; } = "";

    [ObservableProperty]
    public partial string BusyDetail { get; set; } = "";

    [ObservableProperty]
    public partial bool CanSkip { get; set; }

    // ---- Leftovers ----

    public ObservableCollection<Leftover> FileLeftovers { get; } = [];
    public ObservableCollection<Leftover> RegistryLeftovers { get; } = [];

    public bool HasFileLeftovers => FileLeftovers.Count > 0;
    public bool HasRegistryLeftovers => RegistryLeftovers.Count > 0;

    public string FileLeftoversHeader => $"Files and folders · {FileLeftovers.Count}";
    public string RegistryLeftoversHeader => $"Registry keys · {RegistryLeftovers.Count}";

    public string LeftoverTitle => (FileLeftovers.Count + RegistryLeftovers.Count, IsForce) switch
    {
        (1, true) => "1 item found",
        (var n, true) => $"{n} items found",
        (1, false) => "1 leftover found",
        (var n, false) => $"{n} leftovers found",
    };

    [ObservableProperty]
    public partial string LeftoverSelection { get; set; } = "";

    [ObservableProperty]
    public partial bool HasSelectedLeftovers { get; set; }

    // ---- Done ----

    public ObservableCollection<ResultItem> Results { get; } = [];

    [ObservableProperty]
    public partial string SummaryTitle { get; set; } = "";

    [ObservableProperty]
    public partial string SummaryDetail { get; set; } = "";

    [ObservableProperty]
    public partial string LeftoverSummary { get; set; } = "";

    [ObservableProperty]
    public partial string? Note { get; set; }

    [ObservableProperty]
    public partial string? BackupFolder { get; set; }

    public ObservableCollection<CleanFailure> CleanFailures { get; } = [];

    public bool HasCleanFailures => CleanFailures.Count > 0;

    // ---- Steps ----

    [RelayCommand]
    private async Task StartAsync()
    {
        Stage = FlowStage.Busy;

        RestorePoint? restorePoint = null;
        if (CreateRestorePoint && CanCreateRestorePoint)
        {
            ShowBusy("Creating a restore point", "This can take a minute", program: null, canSkip: false);
            var names = Programs.Count == 1 ? Programs[0].Name : $"{Programs.Count} programs";
            var (point, error) = await RestorePoint.BeginAsync($"Before uninstalling {names}");
            restorePoint = point;
            if (error is not null) Note = error + ". Continued without a restore point.";
        }

        if (IsForce)
        {
            if (restorePoint is not null) await restorePoint.EndAsync();
            ShowBusy("Looking for the program's files", "Checking program folders, AppData, shortcuts and the registry", program: null, canSkip: false);
            ShowLeftovers(await FindLeftoversAsync(Programs.ToList()));
            return;
        }

        try
        {
            for (var i = 0; i < Programs.Count; i++)
            {
                var program = Programs[i];
                var counter = Programs.Count == 1 ? "" : $"{i + 1} of {Programs.Count} · ";
                var quiet = QuietUninstall && program.SupportsQuiet;
                var detail = program.IsStoreApp ? "Windows is removing the app"
                    : quiet ? "Uninstalling quietly"
                    : "Finish the steps in the uninstaller window";
                ShowBusy(program.Name, counter + detail, program, canSkip: !program.IsStoreApp);

                _skip = new CancellationTokenSource();
                var result = await UninstallRunner.RunAsync(program, quiet, _skip.Token);
                _skip.Dispose();
                _skip = null;
                Results.Add(new ResultItem(result));
            }
        }
        finally
        {
            if (restorePoint is not null) await restorePoint.EndAsync();
        }

        var removed = Results.Where(r => r.Outcome == UninstallOutcome.Removed).Select(r => r.Program).ToList();
        if (ScanLeftovers && removed.Count > 0)
        {
            ShowBusy("Looking for leftovers", "Checking program folders, AppData, shortcuts and the registry", program: null, canSkip: false);
            var leftovers = await FindLeftoversAsync(removed);
            if (leftovers.Count > 0)
            {
                ShowLeftovers(leftovers);
                return;
            }
            LeftoverSummary = "No leftovers found";
        }

        Finish();
    }

    private static async Task<List<Leftover>> FindLeftoversAsync(List<InstalledProgram> removed) => await Task.Run(() =>
    {
        var removedKeys = removed.Select(p => p.KeyName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var remaining = ProgramScanner.Scan().Where(p => !removedKeys.Contains(p.KeyName));
        var scanner = new LeftoverScanner(remaining);

        var all = new List<Leftover>();
        foreach (var program in removed)
            all.AddRange(scanner.Scan(program, CancellationToken.None));

        // Two removed programs can point at the same leftover.
        return all.DistinctBy(l => l.Path, StringComparer.OrdinalIgnoreCase).ToList();
    });

    private void ShowLeftovers(List<Leftover> leftovers)
    {
        foreach (var l in leftovers.Where(l => !l.IsRegistry).OrderByDescending(l => l.SizeBytes))
        {
            l.PropertyChanged += OnLeftoverChanged;
            FileLeftovers.Add(l);
        }
        foreach (var l in leftovers.Where(l => l.IsRegistry).OrderBy(l => l.Path, StringComparer.OrdinalIgnoreCase))
        {
            l.PropertyChanged += OnLeftoverChanged;
            RegistryLeftovers.Add(l);
        }

        OnPropertyChanged(nameof(HasFileLeftovers));
        OnPropertyChanged(nameof(HasRegistryLeftovers));
        OnPropertyChanged(nameof(FileLeftoversHeader));
        OnPropertyChanged(nameof(RegistryLeftoversHeader));
        OnPropertyChanged(nameof(LeftoverTitle));
        UpdateLeftoverSelection();
        Current = null;
        Stage = FlowStage.Leftovers;
    }

    private void OnLeftoverChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Leftover.IsChecked)) UpdateLeftoverSelection();
    }

    private void UpdateLeftoverSelection()
    {
        var selected = FileLeftovers.Concat(RegistryLeftovers).Where(l => l.IsChecked).ToList();
        var bytes = selected.Sum(l => l.SizeBytes);
        HasSelectedLeftovers = selected.Count > 0;
        LeftoverSelection = selected.Count == 0
            ? "Nothing selected"
            : bytes > 0 ? $"{selected.Count} selected · {Format.Bytes(bytes)}" : $"{selected.Count} selected";
    }

    [RelayCommand]
    private async Task DeleteLeftoversAsync()
    {
        var selected = FileLeftovers.Concat(RegistryLeftovers).Where(l => l.IsChecked).ToList();
        if (selected.Count == 0) return;

        Stage = FlowStage.Busy;
        ShowBusy("Removing leftovers", "Files go to the Recycle Bin, registry keys are backed up first", program: null, canSkip: false);

        var result = await LeftoverCleaner.CleanAsync(selected);

        // Force mode: the program counts as removed once its entry is gone. Needed before the byte count below.
        if (IsForce) AddForceResults();

        // A removed program's size estimate already covers its install folder, don't count it twice.
        var installDirs = Results.Where(r => r.Outcome == UninstallOutcome.Removed)
            .Select(r => LeftoverScanner.Normalize(r.Program.InstallLocation))
            .Where(p => p.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        _removedLeftovers = result.Removed;
        _installDirs = installDirs;
        // Force mode never counts the registry's size estimate, so its install folder counts here.
        _leftoverBytesFreed = result.Removed.Where(l => IsForce || !installDirs.Contains(l.Path)).Sum(l => l.SizeBytes);

        BackupFolder = result.BackupFolder;
        foreach (var f in result.Failures) CleanFailures.Add(f);
        OnPropertyChanged(nameof(HasCleanFailures));

        var noun = IsForce ? "item" : "leftover";
        LeftoverSummary = result.Removed.Count switch
        {
            0 => $"No {noun}s were removed",
            1 => $"1 {noun} removed",
            var n => $"{n} {noun}s removed",
        };
        if (result.Failures.Count > 0)
            LeftoverSummary += $", {result.Failures.Count} could not be removed";

        Finish();
    }

    [RelayCommand]
    private void KeepLeftovers()
    {
        if (IsForce) AddForceResults();
        LeftoverSummary = IsForce ? "Nothing was deleted" : "Leftovers kept";
        Finish();
    }

    private void AddForceResults()
    {
        foreach (var p in Programs)
            Results.Add(new ResultItem(ProgramScanner.IsGone(p)
                ? new UninstallResult(p, UninstallOutcome.Removed)
                : new UninstallResult(p, UninstallOutcome.StillInstalled)));
    }

    private void Finish()
    {
        var removed = Results.Where(r => r.Outcome == UninstallOutcome.Removed).ToList();
        var freed = removed.Sum(r => EstimatedFreed(r.Program)) + _leftoverBytesFreed;

        SummaryTitle = removed.Count switch
        {
            0 => "Nothing was removed",
            1 when Programs.Count == 1 => $"{removed[0].Program.Name} removed",
            _ => $"{removed.Count} of {Programs.Count} programs removed",
        };
        SummaryDetail = removed.Count == 0
            ? "The uninstaller was closed or cancelled before it finished."
            : freed > 0 ? $"{Format.Bytes(freed)} freed" : "";

        Current = null;
        Stage = FlowStage.Done;
        LogHistory();
    }

    private void LogHistory()
    {
        var now = DateTime.Now;
        HistoryLog.Append(Results.Select(r =>
        {
            var mine = _removedLeftovers.Where(l => l.ProgramName == r.Program.Name).ToList();
            var removed = r.Outcome == UninstallOutcome.Removed;
            return new HistoryEntry
            {
                Date = now,
                Name = r.Program.Name,
                Publisher = r.Program.Publisher,
                Version = r.Program.Version,
                IsStoreApp = r.Program.IsStoreApp,
                Forced = IsForce,
                Outcome = r.Outcome,
                FreedBytes = (removed ? EstimatedFreed(r.Program) : 0) +
                             mine.Where(l => IsForce || !_installDirs.Contains(l.Path)).Sum(l => l.SizeBytes),
                LeftoversRemoved = mine.Count,
            };
        }));
    }

    /// <summary>
    /// The registry's size estimate counts as freed only when the uninstaller really removed the
    /// install folder. Force mode counts only what was deleted (measured), never the estimate:
    /// a broken entry's folder is often long gone.
    /// </summary>
    private long EstimatedFreed(InstalledProgram p)
    {
        if (IsForce) return 0;
        var dir = LeftoverScanner.Normalize(p.InstallLocation);
        return dir.Length > 3 && System.IO.Directory.Exists(dir) ? 0 : p.SizeBytes;
    }

    private void ShowBusy(string title, string detail, InstalledProgram? program, bool canSkip)
    {
        BusyTitle = title;
        BusyDetail = detail;
        Current = program;
        CanSkip = canSkip;
    }

    /// <summary>Stop waiting for the current uninstaller. It keeps running on its own.</summary>
    [RelayCommand]
    private void Skip() => _skip?.Cancel();

    [RelayCommand]
    private void OpenBackupFolder()
    {
        if (BackupFolder is not null)
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{BackupFolder}\"") { UseShellExecute = true });
    }

    [RelayCommand]
    private void Close()
    {
        if (Stage is FlowStage.Busy or FlowStage.Leftovers) return;
        _onClosed(Results.Any(r => r.Outcome == UninstallOutcome.Removed));
    }
}
