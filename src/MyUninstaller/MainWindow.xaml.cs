using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using MyUninstaller.Models;
using MyUninstaller.Services;
using MyUninstaller.ViewModels;

namespace MyUninstaller;

public partial class MainWindow : Window
{
    private const string ArrowUp = "";
    private const string ArrowDown = "";

    private readonly MainViewModel _vm = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;

        _vm.PropertyChanged += OnViewModelChanged;
        SourceInitialized += (_, _) => ThemeService.ApplyWindowFrame(this);
        StateChanged += (_, _) => UpdateMaximized();
        Loaded += async (_, _) =>
        {
            UpdateSortArrows();
            ShowAdminState();
            await _vm.RefreshAsync();
        };
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.SortColumn):
            case nameof(MainViewModel.SortDescending):
                UpdateSortArrows();
                break;
            case nameof(MainViewModel.VisibleCount):
            case nameof(MainViewModel.IsLoading):
                EmptyState.Visibility = !_vm.IsLoading && _vm.VisibleCount == 0 ? Visibility.Visible : Visibility.Collapsed;
                break;
            case nameof(MainViewModel.Flow):
                if (_vm.Flow is not null)
                    Dispatcher.BeginInvoke(() => ConfirmButton.Focus(), System.Windows.Threading.DispatcherPriority.Input);
                else
                    List.Focus();
                break;
        }
    }

    private void UpdateSortArrows()
    {
        var arrow = _vm.SortDescending ? ArrowDown : ArrowUp;
        SortName.Text = _vm.SortColumn == SortColumn.Name ? arrow : "";
        SortSize.Text = _vm.SortColumn == SortColumn.Size ? arrow : "";
        SortDate.Text = _vm.SortColumn == SortColumn.Date ? arrow : "";
    }

    private void ShowAdminState()
    {
        if (SystemInfo.IsAdmin) return;
        AdminDot.Fill = (System.Windows.Media.Brush)FindResource("Brush.Warning");
        AdminText.Text = "Not running as administrator";
        AdminText.ToolTip = "Uninstallers will ask for permission on their own. Leftovers in Program Files and HKLM can't be removed.";
    }

    // ---- Keyboard ----

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // Esc closes the dialog when it is safe to: before starting, or on the summary.
        if (e.Key == Key.Escape && _vm.Flow is { Stage: FlowStage.Confirm or FlowStage.Done } flow)
        {
            flow.CloseCommand.Execute(null);
            e.Handled = true;
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    private void OnFind(object sender, ExecutedRoutedEventArgs e)
    {
        if (!_vm.IsProgramPage) return;
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (List.SelectedItem is not InstalledProgram program) return;
        switch (e.Key)
        {
            case Key.Delete:
                _vm.UninstallOneCommand.Execute(program);
                e.Handled = true;
                break;
            case Key.Space:
                program.IsChecked = !program.IsChecked;
                e.Handled = true;
                break;
        }
    }

    private void OnListDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Double-click toggles the checkbox, so picking several programs is quick.
        if (e.OriginalSource is FrameworkElement { DataContext: InstalledProgram program })
            program.IsChecked = !program.IsChecked;
    }

    // ---- Window chrome ----

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximize(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void UpdateMaximized()
    {
        // A maximized borderless window hangs over the screen edge by the resize border.
        var maximized = WindowState == WindowState.Maximized;
        var b = SystemParameters.WindowResizeBorderThickness;
        Root.Margin = maximized ? new Thickness(b.Left + 4, b.Top + 4, b.Right + 4, b.Bottom + 4) : new Thickness(0);
        MaxButton.Content = maximized ? "" : "";
        MaxButton.ToolTip = maximized ? "Restore" : "Maximize";
    }
}
