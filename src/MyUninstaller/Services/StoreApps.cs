using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MyUninstaller.Models;
using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace MyUninstaller.Services;

/// <summary>Windows Store (MSIX / AppX) apps installed for the current user.</summary>
public static class StoreApps
{
    private static readonly PackageManager Manager = new();

    /// <summary>
    /// Store-signed apps that Windows or other apps depend on. Removing these breaks the
    /// Store, winget, or Windows Security, so they are never listed.
    /// </summary>
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft.WindowsStore",
        "Microsoft.StorePurchaseApp",
        "Microsoft.DesktopAppInstaller",
        "Microsoft.SecHealthUI",
        "Microsoft.Winget.Source",
        "Microsoft.WindowsAppRuntime.CBS",
        "Microsoft.ApplicationCompatibilityEnhancements",
        "Microsoft.HEIFImageExtension",
        "Microsoft.HEVCVideoExtension",
        "Microsoft.VP9VideoExtensions",
        "Microsoft.WebMediaExtensions",
        "Microsoft.WebpImageExtension",
        "Microsoft.RawImageExtension",
        "Microsoft.AV1VideoExtension",
        "Microsoft.MPEG2VideoExtension",
        "Microsoft.AVCEncoderVideoExtension",
    };

    public static List<InstalledProgram> Scan()
    {
        var list = new List<InstalledProgram>();
        IEnumerable<Package> packages;
        try
        {
            packages = Manager.FindPackagesForUserWithPackageTypes(string.Empty, PackageTypes.Main);
        }
        catch
        {
            return list;
        }

        foreach (var package in packages)
        {
            try
            {
                if (package.IsFramework || package.IsResourcePackage || package.IsStub) continue;
                if (package.SignatureKind is not (PackageSignatureKind.Store or PackageSignatureKind.Developer or PackageSignatureKind.Enterprise)) continue;
                if (Protected.Contains(package.Id.Name)) continue;

                var name = package.DisplayName?.Trim();
                if (string.IsNullOrEmpty(name) || name.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)) continue;

                var v = package.Id.Version;
                string location;
                try { location = package.InstalledPath ?? ""; } catch { location = ""; }

                list.Add(new InstalledProgram
                {
                    Kind = ProgramKind.StoreApp,
                    Name = name,
                    Publisher = package.PublisherDisplayName?.Trim() ?? "",
                    Version = $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}",
                    InstallDate = package.InstalledDate.LocalDateTime is var d && d.Year > 2000 ? d : null,
                    InstallLocation = location,
                    LogoPath = ResolveLogo(package),
                    PackageFullName = package.Id.FullName,
                    KeyName = package.Id.FullName,
                    Hive = Microsoft.Win32.RegistryHive.CurrentUser,
                    View = Microsoft.Win32.RegistryView.Registry64,
                });
            }
            catch
            {
                // A package that can't be read (being updated, corrupt manifest) is skipped.
            }
        }

        // An app installed in several versions shows once.
        return list.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
    }

    public static bool IsGone(InstalledProgram program)
    {
        try { return Manager.FindPackageForUser(string.Empty, program.PackageFullName) is null; }
        catch { return false; }
    }

    public static async Task<UninstallResult> RemoveAsync(InstalledProgram program)
    {
        try
        {
            var result = await Manager.RemovePackageAsync(program.PackageFullName).AsTask();
            if (IsGone(program)) return new(program, UninstallOutcome.Removed);
            return new(program, UninstallOutcome.Failed, string.IsNullOrWhiteSpace(result.ErrorText) ? "Windows did not remove the app" : result.ErrorText.Trim());
        }
        catch (Exception ex)
        {
            return new(program, UninstallOutcome.Failed, ex.Message.Split('\n')[0].Trim());
        }
    }

    public static ImageSource? LoadLogo(string path)
    {
        if (path.Length == 0 || !File.Exists(path)) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path);
            image.DecodePixelWidth = 64;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// The manifest names "Assets\StoreLogo.png", but the file on disk is usually a scaled
    /// variant like "StoreLogo.scale-200.png". Pick the closest one.
    /// </summary>
    private static string ResolveLogo(Package package)
    {
        try
        {
            var logo = package.Logo?.LocalPath;
            if (string.IsNullOrEmpty(logo)) return "";
            if (File.Exists(logo)) return logo;

            var dir = Path.GetDirectoryName(logo);
            if (dir is null || !Directory.Exists(dir)) return "";
            var stem = Path.GetFileNameWithoutExtension(logo);
            var ext = Path.GetExtension(logo);
            string[] preferred = ["scale-200", "scale-150", "scale-125", "scale-100", "scale-400", "targetsize-48", "targetsize-64", "targetsize-32"];
            foreach (var q in preferred)
            {
                var candidate = Path.Combine(dir, $"{stem}.{q}{ext}");
                if (File.Exists(candidate)) return candidate;
            }
            return Directory.EnumerateFiles(dir, stem + ".*" + ext).FirstOrDefault() ?? "";
        }
        catch
        {
            return "";
        }
    }
}
