using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MyUninstaller.Converters;
using MyUninstaller.Services;

namespace MyUninstaller.ViewModels;

public sealed class HistoryRow(HistoryEntry entry)
{
    public HistoryEntry Entry => entry;
    public string Name => entry.Name;
    public UninstallOutcome Outcome => entry.Outcome;
    public long FreedBytes => entry.FreedBytes;
    public string When => entry.Date.ToString("d MMM yyyy  HH:mm");

    public string Subtitle
    {
        get
        {
            var parts = new List<string>();
            if (entry.Publisher.Length > 0) parts.Add(entry.Publisher);
            if (entry.Forced) parts.Add("Force uninstall");
            if (entry.LeftoversRemoved > 0) parts.Add(entry.LeftoversRemoved == 1 ? "1 leftover" : $"{entry.LeftoversRemoved} leftovers");
            return string.Join(" · ", parts);
        }
    }

    public string StatusText => entry.Outcome switch
    {
        UninstallOutcome.Removed => "Removed",
        UninstallOutcome.StillInstalled => "Still installed",
        UninstallOutcome.Skipped => "Skipped",
        _ => "Failed",
    };
}

public sealed partial class HistoryViewModel : ObservableObject
{
    private readonly DispatcherTimer _disarm;

    public HistoryViewModel()
    {
        _disarm = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _disarm.Tick += (_, _) =>
        {
            _disarm.Stop();
            ClearArmed = false;
        };
    }

    public ObservableCollection<HistoryRow> Items { get; } = [];

    [ObservableProperty]
    public partial string TotalFreed { get; set; } = "";

    [ObservableProperty]
    public partial string TotalDetail { get; set; } = "";

    /// <summary>First click on Clear arms it, the second clears. Disarms by itself after a few seconds.</summary>
    [ObservableProperty]
    public partial bool ClearArmed { get; set; }

    public bool IsEmpty => Items.Count == 0;

    [RelayCommand]
    public void Refresh()
    {
        Items.Clear();
        foreach (var e in HistoryLog.Read()) Items.Add(new HistoryRow(e));

        var removed = Items.Where(i => i.Outcome == UninstallOutcome.Removed).ToList();
        TotalFreed = Format.Bytes(Items.Sum(i => i.FreedBytes));
        TotalDetail = removed.Count == 1 ? "freed by 1 uninstall" : $"freed by {removed.Count} uninstalls";
        if (Items.Count > 0)
            TotalDetail += $" since {Items[^1].Entry.Date:d MMM yyyy}";
        OnPropertyChanged(nameof(IsEmpty));
    }

    [RelayCommand]
    private void Clear()
    {
        if (!ClearArmed)
        {
            ClearArmed = true;
            _disarm.Start();
            return;
        }
        _disarm.Stop();
        ClearArmed = false;
        HistoryLog.Clear();
        Refresh();
    }
}
