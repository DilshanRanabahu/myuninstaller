using System.Windows;
using MyUninstaller.Services;

namespace MyUninstaller;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ThemeService.Initialize();
        new MainWindow().Show();
    }
}
