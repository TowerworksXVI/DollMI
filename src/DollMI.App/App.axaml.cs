using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using DollMI.App.ViewModels;
using DollMI.App.Views;

namespace DollMI.App;

public partial class App : Application
{
    private IClassicDesktopStyleApplicationLifetime? _desktop;

    /// <summary>Set when the user chose to restart into a new language; <see cref="Program"/> starts the app
    /// again once this one has shut down.</summary>
    public static bool RestartRequested;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _desktop = desktop;
            // A SECOND launch hands off over the single-instance pipe and exits; this brings the running
            // window to the front. Wired before any window is built; it drains anything already buffered.
            if (SingleInstance.IsPrimary) SingleInstance.SetForward(_ => ActivateMainWindow());

            desktop.MainWindow = new MainWindow { DataContext = new MainWindowViewModel() };
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Bring the running window to the front for a second launch. Marshalled to the UI thread — the
    /// pipe server calls this from a background thread.</summary>
    private void ActivateMainWindow()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_desktop?.MainWindow is not { } win) return;
            if (win.WindowState == WindowState.Minimized) win.WindowState = WindowState.Normal;
            win.Show();
            win.Activate();
            win.Topmost = true; win.Topmost = false;   // nudge past focus-stealing prevention, then release
        });
    }
}
