using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MyUninstaller.Converters;
using MyUninstaller.Services;

namespace MyUninstaller.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly DispatcherTimer _disarm;

    public SettingsViewModel()
    {
        var s = AppSettings.Current;
        Theme = s.Theme;
        RestorePointByDefault = s.RestorePointByDefault;
        ScanLeftoversByDefault = s.ScanLeftoversByDefault;
        QuietForBatches = s.QuietForBatches;
        RecentDays = s.RecentDays;
        LargeThresholdMb = s.LargeThresholdMb;

        _disarm = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _disarm.Tick += (_, _) =>
        {
            _disarm.Stop();
            DeleteBackupsArmed = false;
        };
    }

    // ---- Preferences: every change is saved right away ----

    [ObservableProperty]
    public partial ThemeChoice Theme { get; set; }

    [ObservableProperty]
    public partial bool RestorePointByDefault { get; set; }

    [ObservableProperty]
    public partial bool ScanLeftoversByDefault { get; set; }

    [ObservableProperty]
    public partial bool QuietForBatches { get; set; }

    [ObservableProperty]
    public partial int RecentDays { get; set; }

    [ObservableProperty]
    public partial int LargeThresholdMb { get; set; }

    partial void OnThemeChanged(ThemeChoice value) => Save(s => s.Theme = value);
    partial void OnRestorePointByDefaultChanged(bool value) => Save(s => s.RestorePointByDefault = value);
    partial void OnScanLeftoversByDefaultChanged(bool value) => Save(s => s.ScanLeftoversByDefault = value);
    partial void OnQuietForBatchesChanged(bool value) => Save(s => s.QuietForBatches = value);
    partial void OnRecentDaysChanged(int value) => Save(s => s.RecentDays = value);
    partial void OnLargeThresholdMbChanged(int value) => Save(s => s.LargeThresholdMb = value);

    private static void Save(Action<AppSettings> change)
    {
        change(AppSettings.Current);
        AppSettings.Save();
    }

    public bool IsAdmin => SystemInfo.IsAdmin;

    public string RestorePointHint => SystemInfo.IsAdmin
        ? "Ticks the option in the uninstall dialog"
        : "Only works when the app runs as administrator";

    // ---- Data the app keeps ----

    [ObservableProperty]
    public partial string BackupsText { get; set; } = "";

    [ObservableProperty]
    public partial bool HasBackups { get; set; }

    [ObservableProperty]
    public partial bool DeleteBackupsArmed { get; set; }

    [ObservableProperty]
    public partial string HistoryText { get; set; } = "";

    [ObservableProperty]
    public partial string RecordsText { get; set; } = "";

    public string DataFolder => AppData.Root;

    public string VersionText
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return $"Version {v?.Major}.{v?.Minor}.{v?.Build} · .NET {Environment.Version.Major}";
        }
    }

    public void RefreshData()
    {
        var root = LeftoverCleaner.BackupRoot;
        var folders = Directory.Exists(root) ? Directory.GetDirectories(root) : [];
        long bytes = 0;
        foreach (var f in folders)
        {
            try { bytes += Directory.EnumerateFiles(f, "*", SearchOption.AllDirectories).Sum(x => new FileInfo(x).Length); }
            catch (IOException) { }
        }
        HasBackups = folders.Length > 0;
        BackupsText = folders.Length switch
        {
            0 => "None",
            1 => $"1 backup · {Format.Bytes(bytes)}",
            var n => $"{n} backups · {Format.Bytes(bytes)}",
        };

        var history = HistoryLog.Read().Count;
        HistoryText = history switch { 0 => "Empty", 1 => "1 uninstall", var n => $"{n} uninstalls" };

        var records = InstallMonitor.Load().Count;
        RecordsText = records switch { 0 => "None", 1 => "1 recorded install", var n => $"{n} recorded installs" };
    }

    [RelayCommand]
    private void OpenBackups()
    {
        var root = LeftoverCleaner.BackupRoot;
        Directory.CreateDirectory(root);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{root}\"") { UseShellExecute = true });
    }

    [RelayCommand]
    private void OpenDataFolder()
    {
        Directory.CreateDirectory(AppData.Root);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppData.Root}\"") { UseShellExecute = true });
    }

    /// <summary>Two clicks: the first arms the button, the second deletes every registry backup.</summary>
    [RelayCommand]
    private void DeleteBackups()
    {
        if (!DeleteBackupsArmed)
        {
            DeleteBackupsArmed = true;
            _disarm.Start();
            return;
        }
        _disarm.Stop();
        DeleteBackupsArmed = false;
        try
        {
            if (Directory.Exists(LeftoverCleaner.BackupRoot))
                Directory.Delete(LeftoverCleaner.BackupRoot, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        RefreshData();
    }
}
