using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;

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
        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            LogCrash("Main", ex);
            throw;
        }
    }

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

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
