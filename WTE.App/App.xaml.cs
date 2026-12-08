using System.IO;
using System.Windows;
using WTE.Core;

namespace WTE.App;

public partial class App : Application
{
    /// <summary>The Windows this runs on, and the theme patcher found on it.</summary>
    public static SystemInfo Machine { get; } = WindowsRelease.Current();
    public static PatcherStatus Patcher { get; set; } = Core.Patcher.Detect();
    public static Settings Settings { get; } = Core.Settings.Load();
    public static CreditStore Credits { get; } = CreditStore.Load();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        SystemTools.Elevate = ThemeActions.RunElevatedAsync; // tools in Program Files ask Windows through the app
        // "--install <staged folder>": the elevated copy of this app, started to write into C:\Windows\Resources\Themes.
        // "--install <staged folder> --restore-point": first a restore point, when the theme's instructions ask for one.
        if (e.Args is ["--install", var folder, ..] && (e.Args.Length == 2 || e.Args is [_, _, "--restore-point"]))
        {
            try
            {
                if (e.Args.Length == 3)
                {
                    var made = RestorePoint.Create("Before installing a theme (Theme Exchange)");
                    try { File.WriteAllText(folder + ".restore.txt", made ?? "ok"); } catch (Exception) { }
                }
                ThemePack.Install(folder, ThemeLibrary.SystemThemes);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                try { File.WriteAllText(folder + ".error.txt", ex.Message); } catch (Exception) { }
                Shutdown(1);
            }
            return;
        }
        // "--setup-patcher <result file>": the elevated copy that removes SecureUxTheme 3 and installs version 4. No window.
        if (e.Args is ["--setup-patcher", var resultFile])
        {
            var log = Path.Combine(Core.Settings.Folder, "logs", "patcher-setup.log");
            SetupResult result;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(log)!);
                File.WriteAllText(log, $"{DateTime.Now:u}\n");
                result = PatcherSetup.Run(line => File.AppendAllText(log, line + "\n"));
            }
            catch (Exception ex) { result = new SetupResult(false, ex.Message, false, false); }
            try { result.Save(resultFile); } catch (Exception) { }
            Shutdown(result.Ok ? 0 : 1);
            return;
        }
        // "--apply-pending": started by Windows after the restart that finishes SecureUxTheme's setup. No window.
        if (e.Args is ["--apply-pending"])
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = ApplyPendingThenExit();
            return;
        }
        // "--clean-themes <plan file>": the elevated copy that clears out Windows' themes folder, keeping Windows' own themes. No window.
        if (e.Args is ["--clean-themes", var cleanFile])
        {
            try { ThemeCleanup.Execute(RemovalPlan.Load(cleanFile), ThemeLibrary.SystemThemes); Shutdown(0); }
            catch (Exception ex) { try { File.WriteAllText(cleanFile + ".error.txt", ex.Message); } catch (Exception) { } Shutdown(1); }
            return;
        }
        // "--remove <plan file>": the elevated copy that deletes a theme from Windows' themes folder. No window.
        if (e.Args is ["--remove", var planFile])
        {
            try
            {
                ThemeRemover.Execute(RemovalPlan.Load(planFile), ThemeLibrary.SystemThemes, ThemeLibrary.UserThemes);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                try { File.WriteAllText(planFile + ".error.txt", ex.Message); } catch (Exception) { }
                Shutdown(1);
            }
            return;
        }
        // "--apply-kit <plan file>": the elevated copy that installs Windhawk mods and copies tool styles into Program Files. No window.
        if (e.Args is ["--apply-kit", var kitFile])
        {
            try { var plan = KitPlan.Load(kitFile); KitSteps.Apply(plan); plan.Save(kitFile); Shutdown(0); }
            catch (Exception ex) { try { File.WriteAllText(kitFile + ".error.txt", ex.Message); } catch (Exception) { } Shutdown(1); }
            return;
        }
        // "--system-tool <plan file>": the elevated copy that sets up or removes DWMBlurGlass or ExplorerBlurMica in Program Files. No window.
        if (e.Args is ["--system-tool", var toolFile])
        {
            try { var plan = SystemToolPlan.Load(toolFile); SystemTools.Run(plan); plan.Save(toolFile); Shutdown(0); }
            catch (Exception ex) { try { File.WriteAllText(toolFile + ".error.txt", ex.Message); } catch (Exception) { } Shutdown(1); }
            return;
        }
        // "--restore-kit <undo file>": the elevated copy that puts Windhawk mods back and deletes those copies. No window.
        if (e.Args is ["--restore-kit", var undoFile])
        {
            try { var undo = KitUndo.Load(undoFile); KitSteps.Undo(undo); undo.Save(undoFile); Shutdown(0); }
            catch (Exception ex) { try { File.WriteAllText(undoFile + ".error.txt", ex.Message); } catch (Exception) { } Shutdown(1); }
            return;
        }
        // "--windhawk-mods <switch file>": the elevated copy that turns Windhawk mods on or off from the Toolkit. No window.
        if (e.Args is ["--windhawk-mods", var switchFile])
        {
            try
            {
                var problems = KitSteps.SetModsEnabled(ToolControl.LoadModSwitches(switchFile),
                    System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value);
                if (problems.Count > 0) File.WriteAllText(switchFile + ".error.txt", string.Join("\n", problems));
                Shutdown(0);
            }
            catch (Exception ex) { try { File.WriteAllText(switchFile + ".error.txt", ex.Message); } catch (Exception) { } Shutdown(1); }
            return;
        }
        // "--switch-mode": started by Task Scheduler at the day and night times. Switches the look; no window.
        if (e.Args is ["--switch-mode"])
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = SwitchModeThenExit();
            return;
        }
        // "--sfc <progress file>": the elevated copy that runs Windows' System File Checker. No window.
        if (e.Args is ["--sfc", var progressFile])
        {
            Shutdown((int)SystemCheck.RunSfc(progressFile));
            return;
        }
        // SecureUxTheme set up since Windows started (by this app or any other way): it works after a restart.
        if (Patcher.CanLoadAftermarket && !Settings.RestartPending
            && Core.Patcher.NeedsRestart(Core.Patcher.HookWrittenAt(), Core.Patcher.BootTime))
        {
            Settings.PatcherSetupAt = DateTime.UtcNow;
            Settings.Save();
        }
        // "--uninstall": Settings › Apps › Uninstall. Undo what the app added, check Windows' files, then remove the app.
        if (e.Args is ["--uninstall", ..])
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var restore = new RestoreWindow(uninstalling: true);
            restore.ShowDialog();
            if (restore.Done)
            {
                AppSetup.Uninstall();
                if (restore.NeedsRestart) ThemeActions.AskRestart(null, "SecureUxTheme was removed. Windows needs a restart to finish.");
            }
            Shutdown(0);
            return;
        }

        var start = e.Args is ["--start", var page] ? page : null;
        if (!Settings.WelcomeDone)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var welcome = new WelcomeWindow();
            welcome.ShowDialog();
            Settings.WelcomeDone = true;
            Settings.Save();
            start = welcome.StartPage;
            // Installed just now: carry on in the installed copy, so this download can be deleted.
            if (welcome.InstalledExe is { } exe && !AppSetup.RunningInstalled)
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, $"--start {start}") { UseShellExecute = false });
                    Shutdown(0);
                    return;
                }
                catch (Exception) { }
            }
            ShutdownMode = ShutdownMode.OnMainWindowClose;
        }
        CatchProblems();
        try { Updater.AfterStart(); } catch (Exception ex) { LogProblem(ex); }
        var main = new MainWindow();
        MainWindow = main;
        main.Show();
        main.StartOn(start);
    }

    /// <summary>The log of problems nobody caught: %LocalAppData%\WTE\logs\errors.log.</summary>
    public static string ErrorLog => Path.Combine(Core.Settings.Folder, "logs", "errors.log");

    /// <summary>
    /// A slip somewhere in the window is written to the log and said in the app, instead of closing it with
    /// everything the user had open.
    /// </summary>
    void CatchProblems()
    {
        DispatcherUnhandledException += (_, e) =>
        {
            LogProblem(e.Exception);
            e.Handled = true;
            (MainWindow as MainWindow)?.Notify($"Something went wrong: {e.Exception.Message} It was noted in the log; the app carries on.", always: true);
        };
        TaskScheduler.UnobservedTaskException += (_, e) => { LogProblem(e.Exception); e.SetObserved(); };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception ex) LogProblem(ex); };
    }

    static void LogProblem(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ErrorLog)!);
            if (File.Exists(ErrorLog) && new FileInfo(ErrorLog).Length > 512 * 1024) File.Delete(ErrorLog); // keep it small
            File.AppendAllText(ErrorLog, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {Machine.Describe()}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception) { }
    }

    async Task SwitchModeThenExit()
    {
        try { if (Settings.DayNightOn) await DayNight.SwitchNowAsync(Settings); }
        catch (Exception) { }
        Shutdown(0);
    }

    async Task ApplyPendingThenExit()
    {
        try
        {
            // Give the desktop a moment to finish starting.
            await Task.Delay(TimeSpan.FromSeconds(5));
            await ThemeActions.ApplyPendingAsync();
        }
        catch (Exception) { }
        Shutdown(0);
    }
}
