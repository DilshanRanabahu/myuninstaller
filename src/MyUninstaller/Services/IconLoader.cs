using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MyUninstaller.Models;
using MyUninstaller.Native;

namespace MyUninstaller.Services;

/// <summary>Extracts program icons off the UI thread and caches them.</summary>
public static class IconLoader
{
    private const int IconSize = 32;
    private static readonly ConcurrentDictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static Task LoadAsync(IReadOnlyList<InstalledProgram> programs, CancellationToken token) =>
        Task.Run(() =>
        {
            var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount), CancellationToken = token };
            try
            {
                Parallel.ForEach(programs, options, p =>
                {
                    if (p.Icon is null)
                        p.Icon = Load(p);
                });
            }
            catch (OperationCanceledException) { }
        }, token);

    private static ImageSource? Load(InstalledProgram p)
    {
        if (p.IsStoreApp) return StoreApps.LoadLogo(p.LogoPath);

        if (TryParse(p.DisplayIcon, out var file, out var index) && Get(file, index) is { } icon)
            return icon;

        // No usable DisplayIcon: fall back to the uninstaller's own icon when it isn't a system tool.
        var exe = UninstallCommand.ExtractExecutable(p.UninstallString);
        if (exe is not null && !exe.Contains(@"\Windows\", StringComparison.OrdinalIgnoreCase))
            return Get(exe, 0);

        return null;
    }

    private static bool TryParse(string displayIcon, out string file, out int index)
    {
        file = "";
        index = 0;
        if (string.IsNullOrWhiteSpace(displayIcon)) return false;

        var value = displayIcon.Trim();
        var comma = value.LastIndexOf(',');
        if (comma > 0 && int.TryParse(value.AsSpan(comma + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i))
        {
            index = i;
            value = value[..comma];
        }

        file = Environment.ExpandEnvironmentVariables(value.Trim().Trim('"'));
        return file.Length > 0 && File.Exists(file);
    }

    /// <summary>Icon of any file (exe, dll, ico), cached.</summary>
    public static ImageSource? FromFile(string file, int index = 0) => Get(file, index);

    private static ImageSource? Get(string file, int index) =>
        Cache.GetOrAdd(file + "," + index.ToString(CultureInfo.InvariantCulture), _ => Extract(file, index));

    private static ImageSource? Extract(string file, int index)
    {
        if (!File.Exists(file)) return null;

        var handles = new IntPtr[1];
        try
        {
            var count = NativeMethods.PrivateExtractIcons(file, index, IconSize, IconSize, handles, null, 1, 0);
            if (count == 0 || count == uint.MaxValue || handles[0] == IntPtr.Zero) return null;

            var source = Imaging.CreateBitmapSourceFromHIcon(handles[0], Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (handles[0] != IntPtr.Zero) NativeMethods.DestroyIcon(handles[0]);
        }
    }
}
