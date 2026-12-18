using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using RustTune.Core;

namespace RustTune.App;

public partial class App : Application
{
    private Mutex? _singleInstance;

    private static bool Ru => new[] { "ru", "uk", "be", "kk" }.Contains(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);

    protected override void OnStartup(StartupEventArgs e)
    {
        // Two copies editing the same files at once would fight each other.
        _singleInstance = new Mutex(true, @"Local\RustTune.SingleInstance", out bool first);
        if (!first)
        {
            MessageBox.Show(Ru ? "RustTune уже открыт." : "RustTune is already open.", "RustTune",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, ex) =>
        {
            Log(ex.Exception);
            MessageBox.Show(
                (Ru ? "Что-то пошло не так, но ваши настройки в порядке: перед любым изменением делается бэкап.\n\n"
                    : "Something went wrong, but your settings are safe: a backup is made before every change.\n\n")
                + ex.Exception.Message + "\n\n" + (Ru ? "Подробности: " : "Details: ") + AppPaths.ErrorLog,
                "RustTune", MessageBoxButton.OK, MessageBoxImage.Warning);
            ex.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) => Log(ex.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, ex) => { Log(ex.Exception); ex.SetObserved(); };

        base.OnStartup(e);
        MainWindow = new MainWindow();
        MainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    public static void Log(Exception? ex)
    {
        if (ex is null) return;
        try
        {
            Directory.CreateDirectory(AppPaths.DataRoot);
            var fi = new FileInfo(AppPaths.ErrorLog);
            if (fi.Exists && fi.Length > 512 * 1024) fi.Delete(); // keep the log small
            File.AppendAllText(AppPaths.ErrorLog, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch { /* logging must never crash the app */ }
    }
}
