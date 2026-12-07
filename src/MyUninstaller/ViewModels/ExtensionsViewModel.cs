using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MyUninstaller.Models;
using MyUninstaller.Services;

namespace MyUninstaller.ViewModels;

public sealed partial class ExtensionsViewModel : ObservableObject
{
    private bool _loaded;

    public ObservableCollection<BrowserExtension> Items { get; } = [];

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial string? Error { get; set; }

    public string Summary
    {
        get
        {
            if (Items.Count == 0) return "";
            var browsers = Items.Select(i => i.Browser).Distinct().Count();
            return browsers == 1 ? Items[0].BrowserName : $"{browsers} browsers";
        }
    }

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

        var items = await Task.Run(BrowserExtensions.Scan);
        Items.Clear();
        foreach (var i in items) Items.Add(i);
        IsLoading = false;
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(IsEmpty));

        _ = Task.Run(() =>
        {
            foreach (var i in items)
                i.Icon = BrowserExtensions.LoadIcon(i.IconPath);
        });
    }

    [RelayCommand]
    private void Manage(BrowserExtension? e)
    {
        if (e is null) return;
        Error = BrowserExtensions.OpenManagePage(e);
    }
}
