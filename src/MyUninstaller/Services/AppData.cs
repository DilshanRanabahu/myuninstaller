using System.IO;

namespace MyUninstaller.Services;

/// <summary>Where the app keeps its own files.</summary>
public static class AppData
{
    public static string Root { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyUninstaller");

    public static string Ensure(string subfolder)
    {
        var path = Path.Combine(Root, subfolder);
        Directory.CreateDirectory(path);
        return path;
    }
}
