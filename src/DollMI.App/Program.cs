using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media;
using DollMI.Core;
using DollMI.Core.Apply;
using DollMI.Core.Text;

namespace DollMI.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Crash logging: capture any fatal exception (incl. async-void UI handlers, which otherwise vanish
        // as a silent process exit) to crash.log so a repro is diagnosable from the stack, not guesswork.
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash("AppDomain", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { LogCrash("UnobservedTask", e.Exception); e.SetObserved(); };

        // Single instance: if the app is already running, hand this launch off to it over the pipe (which
        // activates its window) and exit before any UI is built. Only the primary continues into Avalonia.
        if (OperatingSystem.IsWindows() && !SingleInstance.TryClaimPrimary(args))
            return;
        // Before the application builds, so every window and thread reads it. The settings file is read only;
        // a missing or unreadable one follows the Windows display language, read before Apply replaces it.
        Catalog.Apply(Catalog.Initial(GameSettings.Load(LoaderPaths.DataRoot).Language, CultureInfo.CurrentUICulture));
        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            LogCrash("Main", ex);
            throw;
        }
        if (App.RestartRequested && CanRelaunch(Environment.ProcessPath))
        {
            // After the release, so the new copy takes the single-instance role instead of handing its launch
            // to this closing one.
            SingleInstance.Release();
            try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false })?.Dispose(); }
            catch (Exception ex) { LogCrash("Relaunch", ex); }
        }
    }

    /// <summary>Whether <paramref name="processPath"/> starts this app on its own: the app's executable. A
    /// missing path cannot, and neither can the shared <c>dotnet</c> host that runs <c>dotnet DollMI.App.dll</c>,
    /// which started bare would not open the app.</summary>
    internal static bool CanRelaunch(string? processPath) =>
        !string.IsNullOrEmpty(processPath)
        && !string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase);

    private static void LogCrash(string source, Exception? ex)
    {
        // Overwrite: keep only the latest crash, not an ever-growing log.
        var text = $"===== CRASH ({source}) {DateTime.Now:yyyy-MM-dd HH:mm:ss} =====\n{ex}\n";
        foreach (var path in CrashLogPaths())
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, text);
                Console.Error.WriteLine($"[crash logged to {path}]");
                return;
            }
            catch { /* try the next candidate */ }
        Console.Error.WriteLine(text);   // last resort: at least hit stderr
    }

    private static string[] CrashLogPaths() => new[]
    {
        Path.Combine(AppContext.BaseDirectory, "crash.log"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DollMI", "crash.log"),
        Path.Combine(Path.GetTempPath(), "dollmi_crash.log"),
    };

    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
        return ChineseFallback(Catalog.CurrentTag) is { } options ? builder.With(options) : builder;
    }

    /// <summary>The font fallback for this session, or null for none. Inter has no CJK glyphs, so Chinese
    /// comes from the system; naming Microsoft YaHei UI keeps English Windows from falling back to a
    /// Traditional face. In English the system's own fallback stays, which draws the symbols Inter lacks as the
    /// English UI always has.</summary>
    internal static FontManagerOptions? ChineseFallback(string uiTag) =>
        uiTag == Catalog.SimplifiedChinese
            ? new FontManagerOptions { FontFallbacks = [new FontFallback { FontFamily = new FontFamily("Microsoft YaHei UI") }] }
            : null;
}
