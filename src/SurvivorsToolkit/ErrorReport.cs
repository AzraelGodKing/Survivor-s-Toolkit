namespace SurvivorsToolkit;

/// <summary>
/// The last line of defence: an error no window expected is written to errors.log in the settings folder and shown as
/// a short, plain message instead of .NET's own crash dialog, and the app carries on where it can.
/// </summary>
static class ErrorReport
{
    public static string LogPath => Path.Combine(AppSettings.Folder, "errors.log");
    const long MaxLogBytes = 1024 * 1024;
    static bool _showing;

    /// <summary>Hooks every way an unexpected error can surface. Call before the first window is made.</summary>
    public static void Install()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Show(e.Exception);
        // A background thread's error ends the process whatever is done here; at least the reason is kept.
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception x) Write(x); };
        // A task nobody waited on: nothing broke on screen, so it is only logged.
        TaskScheduler.UnobservedTaskException += (_, e) => { Write(e.Exception); e.SetObserved(); };
    }

    static void Show(Exception e)
    {
        var logged = Write(e);
        // One message at a time: an error that repeats (a timer, say) is logged but doesn't stack dialogs.
        if (_showing) return;
        _showing = true;
        try
        {
            MessageBox.Show($"Something went wrong: {e.Message}\n\nSurvivor's Toolkit carries on. If it keeps happening, send the details to the author{(logged ? $":\n{LogPath}" : ".")}",
                "Survivor's Toolkit", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { _showing = false; }
    }

    /// <summary>Adds the error to errors.log (started again once it passes 1 MB). False when it couldn't be written.</summary>
    public static bool Write(Exception e)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.Folder);
            var info = new FileInfo(LogPath);
            if (info.Exists && info.Length > MaxLogBytes) info.Delete();
            File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  Survivor's Toolkit {UpdateCheck.CurrentVersion}{Environment.NewLine}{e}{Environment.NewLine}{Environment.NewLine}");
            return true;
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { return false; }
    }
}
