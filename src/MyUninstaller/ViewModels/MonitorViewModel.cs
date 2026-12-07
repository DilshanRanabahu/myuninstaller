using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using MyUninstaller.Models;
using MyUninstaller.Services;

namespace MyUninstaller.ViewModels;

public enum MonitorStage { Idle, Busy, Watching, Result }

/// <summary>One item in the monitor result, with a checkbox.</summary>
public sealed partial class RecordItemRow(RecordItem item) : ObservableObject
{
    public RecordItem Item => item;

    private readonly Leftover _view = new()
    {
        Kind = item.Kind,
        Path = item.Path,
        ProgramName = "",
    };

    public string Path => item.Path;
    public string DisplayPath => _view.DisplayPath;
    public string Glyph => _view.Glyph;

    [ObservableProperty]
    public partial bool IsChecked { get; set; } = true;
}

public sealed class RecordRow(InstallRecord record)
{
    public InstallRecord Record => record;
    public string Name => record.Name.Length > 0 ? record.Name : "Unnamed install";
    public string When => record.Date.ToString("d MMM yyyy  HH:mm");
    public string Detail => record.Items.Count == 1 ? "1 item" : $"{record.Items.Count} items";
}

public sealed partial class MonitorViewModel : ObservableObject
{
    private SystemSnapshot? _before;
    private InstallRecord? _result;
    private CancellationTokenSource? _cts;

    public MonitorViewModel() => LoadRecords();

    [ObservableProperty]
    public partial MonitorStage Stage { get; set; } = MonitorStage.Idle;

    [ObservableProperty]
    public partial string BusyText { get; set; } = "";

    [ObservableProperty]
    public partial string? Error { get; set; }

    // ---- Result ----

    public ObservableCollection<RecordItemRow> ResultItems { get; } = [];

    [ObservableProperty]
    public partial string ResultName { get; set; } = "";

    partial void OnResultNameChanged(string value) => OnPropertyChanged(nameof(CanSave));

    [ObservableProperty]
    public partial string ResultTitle { get; set; } = "";

    [ObservableProperty]
    public partial string ResultDetail { get; set; } = "";

    public bool HasResultItems => ResultItems.Count > 0;

    public bool CanSave => ResultName.Trim().Length > 0 && ResultItems.Any(i => i.IsChecked);

    // ---- Saved records ----

    public ObservableCollection<RecordRow> Records { get; } = [];

    public bool HasRecords => Records.Count > 0;

    private void LoadRecords()
    {
        Records.Clear();
        foreach (var r in InstallMonitor.Load()) Records.Add(new RecordRow(r));
        OnPropertyChanged(nameof(HasRecords));
    }

    // ---- Steps ----

    [RelayCommand]
    private async Task StartAsync()
    {
        Error = null;
        Stage = MonitorStage.Busy;
        BusyText = "Taking a snapshot of folders, shortcuts and the registry";
        _cts = new CancellationTokenSource();
        try
        {
            _before = await Task.Run(() => InstallMonitor.Take(_cts.Token));
            Stage = MonitorStage.Watching;
        }
        catch (OperationCanceledException)
        {
            Stage = MonitorStage.Idle;
        }
    }

    [RelayCommand]
    private void RunInstaller()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose an installer",
            Filter = "Installers (*.exe;*.msi)|*.exe;*.msi|All files (*.*)|*.*",
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            Process.Start(new ProcessStartInfo(dialog.FileName)
            {
                UseShellExecute = true,
                WorkingDirectory = System.IO.Path.GetDirectoryName(dialog.FileName) ?? "",
            });
            Error = null;
        }
        catch (Win32Exception ex)
        {
            Error = ex.NativeErrorCode == 1223 ? null : ex.Message;   // 1223: UAC declined
        }
    }

    [RelayCommand]
    private async Task FinishAsync()
    {
        if (_before is null) return;
        Stage = MonitorStage.Busy;
        BusyText = "Comparing with the first snapshot";
        var before = _before;
        var after = await Task.Run(() => InstallMonitor.Take(CancellationToken.None));
        _result = InstallMonitor.Diff(before, after);
        _before = null;

        foreach (var row in ResultItems) row.PropertyChanged -= OnRowChanged;
        ResultItems.Clear();
        foreach (var item in _result.Items)
        {
            var row = new RecordItemRow(item);
            row.PropertyChanged += OnRowChanged;
            ResultItems.Add(row);
        }

        ResultName = _result.Name;
        var n = _result.Items.Count;
        ResultTitle = n == 0 ? "Nothing new found"
            : _result.Name.Length > 0 ? $"{_result.Name} added {(n == 1 ? "1 item" : $"{n} items")}"
            : n == 1 ? "1 new item found" : $"{n} new items found";
        ResultDetail = n == 0
            ? "No new folders, shortcuts or registry keys appeared. The installer may not have finished, or it only changed existing ones."
            : _result.Name.Length > 0
                ? "Untick anything that is not part of this program. Saved items are offered for removal when you uninstall it."
                : "No uninstall entry appeared, so name this install yourself. Untick anything that is not part of it.";

        OnPropertyChanged(nameof(HasResultItems));
        OnPropertyChanged(nameof(CanSave));
        Stage = MonitorStage.Result;
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RecordItemRow.IsChecked)) OnPropertyChanged(nameof(CanSave));
    }

    [RelayCommand]
    private void Save()
    {
        if (_result is null || !CanSave) return;
        var record = _result with
        {
            Name = ResultName.Trim(),
            Items = ResultItems.Where(r => r.IsChecked).Select(r => r.Item).ToList(),
        };
        try
        {
            InstallMonitor.Save(record);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = "Could not save: " + ex.Message;
            return;
        }
        Reset();
    }

    [RelayCommand]
    private void Cancel()
    {
        _cts?.Cancel();
        Reset();
    }

    private void Reset()
    {
        _before = null;
        _result = null;
        ResultItems.Clear();
        ResultName = "";
        Error = null;
        Stage = MonitorStage.Idle;
        LoadRecords();
    }

    [RelayCommand]
    private void DeleteRecord(RecordRow? row)
    {
        if (row is null) return;
        InstallMonitor.Delete(row.Record);
        LoadRecords();
    }
}
