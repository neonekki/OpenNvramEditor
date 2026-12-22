using System.IO;
using System.Windows;
using System.Windows.Threading;
using NvramEditor.Core;

namespace NvramEditor;

public partial class App : Application
{
    private bool _reportingCrash;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (BiosWorker.TryRun(e.Args, out var exitCode))
        {
            Shutdown(exitCode);
            return;
        }

        DispatcherUnhandledException += OnUnhandledException;

        try
        {
            Theme.Refresh();
            MainWindow = new MainWindow(e.Args.FirstOrDefault());
            MainWindow.Show();
        }
        catch (Exception ex)
        {
            // Without a window the process would stay alive with nothing on screen.
            var log = WriteCrashLog(ex);
            MessageBox.Show($"OpenNVRAM Editor could not start.\n\n{ex.Message}\n\n{log}", "OpenNVRAM Editor");
            Shutdown(1);
        }
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        var log = WriteCrashLog(e.Exception);
        if (_reportingCrash) return; // the error dialog itself failed, or errors repeat while it is open

        _reportingCrash = true;
        try
        {
            AppDialog.Info(MainWindow, "Something went wrong",
                "The last action failed. Your document is still open. Save it under a new name before you continue.",
                $"{e.Exception.Message}\n\n{log}", isError: true);
        }
        catch
        {
            MessageBox.Show($"The last action failed.\n\n{e.Exception.Message}\n\n{log}", "OpenNVRAM Editor");
        }
        finally
        {
            _reportingCrash = false;
        }
    }

    private static string WriteCrashLog(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(ScewinRunner.DataDir);
            var path = Path.Combine(ScewinRunner.DataDir, "crash.log");
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\n{ex}\n\n");
            return $"Details: {path}";
        }
        catch (Exception logError)
        {
            return $"crash.log could not be written: {logError.Message}";
        }
    }
}
