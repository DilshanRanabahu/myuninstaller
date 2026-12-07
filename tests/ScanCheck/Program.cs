using System.IO;
using Microsoft.Win32;
using MyUninstaller.Models;
using MyUninstaller.Services;

var all = ProgramScanner.Scan();

// Simulate one removed program: ScanCheck --simulate "<name>" "<publisher>" "<install folder>"
if (args.Length >= 4 && args[0] == "--simulate")
{
    var removed = new InstalledProgram
    {
        Name = args[1], Publisher = args[2], InstallLocation = args[3],
        KeyName = "simulated", Hive = RegistryHive.CurrentUser, View = RegistryView.Registry64,
    };
    Console.WriteLine($"## simulate '{removed.Name}'  base='{Naming.BaseName(removed.Name)}'  key='{Naming.Key(Naming.BaseName(removed.Name))}'");
    var holders = all.Where(p => p.InstallLocation.Length > 0 &&
        (Norm(p.InstallLocation).Equals(Norm(removed.InstallLocation), StringComparison.OrdinalIgnoreCase) ||
         Inside(Norm(removed.InstallLocation), Norm(p.InstallLocation)) ||
         Inside(Norm(p.InstallLocation), Norm(removed.InstallLocation))));
    foreach (var h in holders) Console.WriteLine($"   protected by installed program: {h.Name} -> {h.InstallLocation}");
    foreach (var l in new LeftoverScanner(all).Scan(removed, CancellationToken.None))
        Console.WriteLine($"   {l.Kind,-12} {l.Path}");
    return;
}

var total = 0;
foreach (var program in all.OrderBy(p => p.Name))
{
    var others = all.Where(p => !ReferenceEquals(p, program));
    var found = new LeftoverScanner(others).Scan(program, CancellationToken.None);
    // The program's own Uninstall entry is always listed while it is still installed; skip it here.
    found = found.Where(l => !l.Path.Contains(@"\CurrentVersion\Uninstall\", StringComparison.OrdinalIgnoreCase)).ToList();
    if (found.Count == 0) continue;
    total += found.Count;
    Console.WriteLine($"## {program.Name}  [{program.Publisher}]  base='{Naming.BaseName(program.Name)}'");
    foreach (var l in found)
        Console.WriteLine($"   {l.Kind,-12} {l.Path}");
}
Console.WriteLine($"-- {all.Count} programs, {total} items");

static string Norm(string p) => string.IsNullOrWhiteSpace(p) ? "" : Path.GetFullPath(Environment.ExpandEnvironmentVariables(p.Trim().Trim('"'))).TrimEnd('\\');
static bool Inside(string path, string folder) => path.Length > folder.Length + 1 && path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && path[folder.Length] == '\\';
