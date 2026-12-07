using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace MyUninstaller.Models;

public enum BrowserKind { Chrome, Edge, Brave, Firefox }

public sealed partial class BrowserExtension : ObservableObject
{
    public required BrowserKind Browser { get; init; }
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Version { get; init; } = "";
    public string Description { get; init; } = "";
    public bool IsTheme { get; init; }
    public bool IsEnabled { get; init; } = true;

    /// <summary>Profile name as the browser shows it ("Person 1", "Work").</summary>
    public string Profile { get; init; } = "";

    /// <summary>Chromium profile folder ("Default", "Profile 2"), for --profile-directory.</summary>
    public string ProfileDirectory { get; init; } = "";

    /// <summary>Folder holding the extension's files.</summary>
    public string Folder { get; init; } = "";

    /// <summary>PNG icon from the extension folder, loaded later.</summary>
    public string IconPath { get; init; } = "";

    [ObservableProperty]
    public partial ImageSource? Icon { get; set; }

    public string BrowserName => Browser switch
    {
        BrowserKind.Chrome => "Chrome",
        BrowserKind.Edge => "Edge",
        BrowserKind.Brave => "Brave",
        _ => "Firefox",
    };

    public string Subtitle
    {
        get
        {
            var parts = new List<string> { BrowserName };
            if (Profile.Length > 0) parts.Add(Profile);
            if (IsTheme) parts.Add("Theme");
            if (!IsEnabled) parts.Add("Turned off");
            return string.Join(" · ", parts);
        }
    }
}
