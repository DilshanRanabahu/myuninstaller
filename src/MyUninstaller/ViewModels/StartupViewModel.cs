using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MyUninstaller.Models;
using MyUninstaller.Services;

namespace MyUninstaller.ViewModels;

public sealed partial class StartupViewModel : ObservableObject
{
    private bool _loaded;
    private bool _reverting;

    public ObservableCollection<StartupItem> Items { get; } = [];

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial string? Error { get; set; }

    public int EnabledCount => Items.Count(i => i.IsEnabled);

    public string Summary => Items.Count == 0 ? "" : $"{EnabledCount} of {Items.Count} on";

    public bool IsEmpty => !IsLoading && Items.Count == 0;

    public async Task EnsureLoadedAsync()
    {
        if (_loaded) return;
        _loaded = true;
        await RefreshAsync();
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (IsLoading) return;
        IsLoading = true;
        Error = null;
        OnPropertyChanged(nameof(IsEmpty));

        var items = await Task.Run(StartupManager.Scan);
        foreach (var i in Items) i.PropertyChanged -= OnItemChanged;
        Items.Clear();
        foreach (var i in items)
        {
            i.PropertyChanged += OnItemChanged;
            Items.Add(i);
        }
        IsLoading = false;
        Changed();

        _ = Task.Run(() =>
        {
            foreach (var i in items)
                if (i.ExePath.Length > 0) i.Icon = IconLoader.FromFile(i.ExePath);
        });
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(StartupItem.IsEnabled) || _reverting || sender is not StartupItem item) return;

        var error = StartupManager.SetEnabled(item, item.IsEnabled);
        if (error is not null)
        {
            _reverting = true;
            item.IsEnabled = !item.IsEnabled;
            _reverting = false;
            Error = $"Could not change {item.Name}: {error}";
        }
        else Error = null;
        Changed();
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(EnabledCount));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(IsEmpty));
    }

    [RelayCommand]
    private static void OpenLocation(StartupItem? item)
    {
        if (item is not null) StartupManager.OpenLocation(item);
    }
}
