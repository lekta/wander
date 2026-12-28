using System.IO;
using System.Windows;
using Wander.App.Diagnostics;
using Wander.App.Dialogs;
using Wander.App.Resources;
using Wander.App.Util;
using Wander.App.Views;
using Wander.Core;
using Wander.Core.Actions;
using Wander.Core.Diagnostics;
using Wander.Core.Localization;
using Wander.Core.Logging;
using Wander.Core.Navigation;
using Wander.Core.Operations;
using Wander.Core.Persistence;
using Wander.Platform.Windows;
using Wander.Platform.Windows.Logging;

namespace Wander.App;

public partial class App : Application {
    /// <summary>
    /// How long the same fault has to wait before it may offer a crash
    /// bundle again. A dispatcher fault repeating on every frame used to
    /// put the dialog up sixty times a second; one report of it is one
    /// report, and the log already says it is still happening.
    /// </summary>
    private static readonly TimeSpan _offerInterval = TimeSpan.FromMinutes(1);

    /// <summary>How long a dying process gives its operations to let go of their files.</summary>
    private static readonly TimeSpan _crashWait = TimeSpan.FromSeconds(3);

    /// <summary>The code Windows records for a process the runtime ended on an unhandled exception.</summary>
    private const int UnhandledExceptionExitCode = unchecked((int)0xE0434352);

    /// <summary>How much of the previous session's log is read for its last line.</summary>
    private const int LogTailBytes = 64 * 1024;

    private static string _lastOfferSignature = "";
    private static DateTime _lastOfferUtc = DateTime.MinValue;

    /// <summary>Why the session ends, set before it does (<see cref="SessionEnd"/>); null - the window was closed, or a restart.</summary>
    private static string? _endReason;

    private static int _sessionEnded;


    /// <summary>
    /// Started with <c>--smoke</c>: come up, draw a frame, go away, and say
    /// through the exit code whether that worked. It is what
    /// <c>tools\check.bat run</c> asks for — everything the check is really
    /// after (the XAML parses, the resources resolve, the services register,
    /// the window renders) happens with or without anybody looking at it, so
    /// the window stays off-screen and nothing on the desktop moves.
    /// </summary>
    public static bool IsSmokeRun { get; private set; }

    /// <summary>
    /// The window stays off-screen, takes no focus, and neither reads nor
    /// writes its geometry. True for a smoke run and for the test harness,
    /// which sets it before constructing the window.
    /// </summary>
    public static bool Headless { get; internal set; }

    /// <summary>
    /// The application itself is ending the session: a smoke countdown, the
    /// harness, a crash, Windows logging off. WPF closes every window then
    /// with a cancelled close ignored, so the main window must neither ask
    /// nor put the exit off - see <see cref="ShutdownWithoutAsking"/>.
    /// </summary>
    internal static bool IsShuttingDown { get; private set; }

    /// <summary>
    /// Wander starts again once this session is over (<see cref="Restart"/>).
    /// A close the user calls off - the question about running operations -
    /// calls the restart off with it.
    /// </summary>
    internal static bool RestartRequested { get; set; }


    protected override void OnStartup(StartupEventArgs e) {
        IsSmokeRun = e.Args.Any(arg => string.Equals(arg, "--smoke", StringComparison.OrdinalIgnoreCase));
        // Turned on here, never off. The harness sets it before the
        // application object exists and there is no command line to say so;
        // assigning IsSmokeRun to it cleared that, and the harness window
        // came up on the real desktop and took the focus off whoever was
        // working there.
        Headless |= IsSmokeRun;
        // First: a fault anywhere below is a line in the log - when there is
        // one - and a message, not a process that is simply gone (audit
        // 2026-11-18, P7). The handlers find the logger when they write -
        // before the bootstrap there is none.
        HookCrashLogging();
        try {
            // Where state.json, logs and caches live - decided before the
            // logger opens its file, since the logger is the first thing the
            // bootstrapper builds.
            AppPaths.Resolve(e.Args);
            // The folder to start in, when the command line names one - a test
            // run does, to list a folder of its own.
            StartFolder.Resolve(e.Args);
            // Before anything formats a number, and before the thread pool has
            // been handed any work that might: the culture set here is the one
            // background passes inherit.
            NumberFormat.Install();
            PlatformBootstrapper.RegisterDefaults();
            // The interface language, read from the settings before the first
            // string is: every window takes its text when it is built. The
            // theme before the first window too, so none starts light and turns.
            var settings = ServiceLocator.Get<IAppStateStore>().Load().Settings;
            InterfaceLanguage.Apply(settings.Language);
            InterfaceTheme.Apply(settings.Theme);
            // The string table lives in this assembly, so Core cannot reach it
            // directly. Registering the source here — before anything builds a
            // menu — is what makes ContextMenuCatalog and PathSafety speak the
            // interface language instead of returning resource keys.
            ServiceLocator.Register<ITextSource>(new AppTextSource());
            // Every modal question goes through this seam; the harness swaps
            // in a scripted answerer before it builds the view model.
            ServiceLocator.Register<IDialogs>(new WpfDialogs());
            // The compare window, for the conflict window's pairs.
            ServiceLocator.Register<Conflict.IPairViewer>(new Views.CompareWindow.Viewer());
            // WPF answers an unrefused session end with Shutdown.
            SessionEnding += (_, _) => {
                IsShuttingDown = true;
                _endReason = SessionEnd.SessionEnding;
            };
            WatchWindowsWhenHeadless();
            // Yesterday's scratch copies of archive entries. Swept on the way in
            // rather than on the way out: a crash is precisely when the tidy-up
            // on exit would not have run.
            SweepTempCopies();
            WarnIfLastSessionDied();
            SweepLogs();
        } catch (Exception ex) {
            // Anywhere in the bootstrap, not only before the log: a fault
            // here went to the dispatcher's handler, which answers "offer a
            // report and go on" - and with no window yet, went on as a
            // process with nothing on screen.
            DieOnStartup(ex);
        }
        base.OnStartup(e);
    }


    protected override void OnExit(ExitEventArgs e) {
        // An instrument's notes do not outlive the window.
        Preview.SfzVoices.StopAll();
        if (RestartRequested && Environment.ProcessPath is { } exe) {
            var start = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false };
            foreach (string arg in Environment.GetCommandLineArgs().Skip(1)) {
                start.ArgumentList.Add(arg);
            }
            try {
                System.Diagnostics.Process.Start(start)?.Dispose();
                Log.Info($"Restart: {exe} started again");
            } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) {
                Log.Error($"Restart: {exe} did not start", ex);
            }
        }
        base.OnExit(e);
        EndSession(_endReason ?? (RestartRequested ? SessionEnd.Restart : SessionEnd.Close), e.ApplicationExitCode);
    }


    /// <summary>
    /// The session's last line (<see cref="SessionEnd"/>), once, and the log
    /// flushed behind it. Not closed: finalizers and the domain's handler
    /// may still have something to say.
    /// </summary>
    private static void EndSession(string reason, int exitCode) {
        if (Interlocked.Exchange(ref _sessionEnded, 1) != 0) {
            return;
        }

        TimeSpan up;
        using (var self = System.Diagnostics.Process.GetCurrentProcess()) {
            up = DateTime.Now - self.StartTime;
        }
        Log.Info(SessionEnd.Line(reason, exitCode, up));
        ServiceLocator.TryGet<ILogFile>()?.Flush();
    }


    /// <summary>
    /// Keeps a window off the real desktop while <see cref="Headless"/> is
    /// on: parked outside the virtual screen, never activated, not in the
    /// taskbar. Every window the app can open calls this in its constructor,
    /// before it is shown. Relying on <c>CenterOwner</c> is not enough: WPF
    /// centres a dialog on an owner it cannot see by putting it at (0, 0) -
    /// on the desktop of whoever is working there, with the focus - which is
    /// what the progress dialog did on every paste of a harness run
    /// (2026-09-02).
    /// </summary>
    internal static void ParkIfHeadless(Window window) {
        if (!Headless) {
            return;
        }

        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -32000;
        window.Top = -32000;
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
    }


    /// <summary>
    /// <see cref="Application.Shutdown(int)"/> for callers that end the
    /// session themselves. Marks it first, so the main window stops the
    /// operations on the spot instead of asking a question whose "no" WPF
    /// would ignore anyway.
    /// </summary>
    internal static void ShutdownWithoutAsking(int exitCode) {
        IsShuttingDown = true;
        Current.Shutdown(exitCode);
    }


    /// <summary>
    /// Closes the window the ordinary way - running operations asked about,
    /// the state saved - and starts Wander again with the same command line
    /// once the process is on its way out (2026-10-22: the language is read
    /// at start). Never under <see cref="Headless"/>: a harness run must not
    /// leave a real window behind.
    /// </summary>
    internal static void Restart() {
        if (Headless) {
            return;
        }

        RestartRequested = true;
        Current.MainWindow?.Close();
    }


    /// <summary>
    /// Stops the operations without waiting for them, from any thread: each
    /// window cancels its token, and the programs the custom actions started
    /// are killed. For an exit that cannot wait on them.
    /// </summary>
    internal static void AbandonOperations() {
        ProgressDialog.CancelAll();
        // TryGet: called from the crash handler too, where a startup that
        // died before the platform registered is exactly the case.
        ServiceLocator.TryGet<IProcessRunner>()?.KillAll();
    }


    /// <summary>
    /// Says which windows and popups actually came up while
    /// <see cref="Headless"/> is on: one line per window as it loads (WARN
    /// when it is on the virtual screen rather than parked), one per
    /// context menu or tooltip (always a WARN - WPF keeps a popup on the
    /// screen whatever its owner's position). The answer to "something
    /// flickered for a frame" that the person at the desk cannot give: one
    /// window, one frame, during six harness runs on 2026-09-16, and no
    /// way to say which. Class handlers, so an unparked window is caught
    /// too - the parked ones are the ones that call ParkIfHeadless. Called
    /// by both hosts that construct windows: the app and the harness.
    /// </summary>
    internal static void WatchWindowsWhenHeadless() {
        WatchBindingsWhenHeadless();
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) => {
            if (!Headless || sender is not Window window) {
                return;
            }

            string line = $"HEADLESS window {window.GetType().Name} at ({window.Left:F0}, {window.Top:F0}), active={window.IsActive}";
            if (window.Left <= -20000 && window.Top <= -20000) {
                Log.Info(line);
            } else {
                Log.Warn(line + " - ON SCREEN");
            }
        }));
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ContextMenu), System.Windows.Controls.ContextMenu.OpenedEvent,
            new RoutedEventHandler((sender, _) => WarnPopup("context menu", sender)));
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ToolTip), System.Windows.Controls.ToolTip.OpenedEvent,
            new RoutedEventHandler((sender, _) => WarnPopup("tooltip", sender)));

        static void WarnPopup(string what, object sender) {
            if (Headless) {
                Log.Warn($"HEADLESS {what} opened ({sender.GetType().Name}) - ON SCREEN");
            }
        }
    }


    private static bool _bindingsWatched;
    private static int _bindingErrors;

    /// <summary>
    /// Binding errors seen since the start, while <see cref="Headless"/> is
    /// on. A smoke run that saw one exits non-zero (MainWindow's countdown).
    /// </summary>
    internal static int BindingErrors => _bindingErrors;

    /// <summary>
    /// Puts WPF's binding errors into the log while <see cref="Headless"/>
    /// is on - a line "BINDING ..." each. A mistyped path in a binding
    /// compiles, throws nothing and shows as an empty label; outside a
    /// debugger WPF tells nobody. Only under smoke and the harness: a
    /// user's session pays nothing for it. INFO, not WARN: a container
    /// being recycled can report a source it has just lost, and the
    /// scenarios' "no errors" must not go red on that - the smoke run
    /// judges by the count, the harness report lists the lines.
    /// </summary>
    private static void WatchBindingsWhenHeadless() {
        if (!Headless || _bindingsWatched) {
            return;
        }

        _bindingsWatched = true;
        System.Diagnostics.PresentationTraceSources.Refresh();
        var source = System.Diagnostics.PresentationTraceSources.DataBindingSource;
        source.Switch.Level = System.Diagnostics.SourceLevels.Error;
        source.Listeners.Add(new BindingErrorListener());
    }

    private sealed class BindingErrorListener : System.Diagnostics.TraceListener {
        public override void TraceEvent(
            System.Diagnostics.TraceEventCache? eventCache, string source, System.Diagnostics.TraceEventType eventType, int id,
            string? format, params object?[]? args) {
            Report(args is { Length: > 0 } && format is not null ? string.Format(System.Globalization.CultureInfo.InvariantCulture, format, args) : format);
        }

        public override void TraceEvent(
            System.Diagnostics.TraceEventCache? eventCache, string source, System.Diagnostics.TraceEventType eventType, int id, string? message) {
            Report(message);
        }

        public override void Write(string? message) {
        }

        public override void WriteLine(string? message) {
        }

        private static void Report(string? message) {
            Interlocked.Increment(ref _bindingErrors);
            Log.Info("BINDING " + (message ?? "").ReplaceLineEndings(" "));
        }
    }


    /// <summary>
    /// The web view's profile in the place the setting moved away from
    /// is removed on the pool once the settings are read, as the
    /// scratch copies are swept. Not while another Wander runs: it may be
    /// the one using it.
    /// </summary>
    internal static void SweepUnusedWebViewProfile() {
        string unused = AppPaths.UseSystemTemp ? AppPaths.DataWebView2 : AppPaths.SystemWebView2;
        _ = Task.Run(() => {
            if (!Directory.Exists(unused) || OtherInstanceRunning()) {
                return;
            }

            try {
                Directory.Delete(unused, recursive: true);
                Log.Info($"WebView2: the profile left in {unused} removed - the setting keeps it elsewhere now");
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                Log.Info($"WebView2: the profile left in {unused} not removed ({ex.Message})");
            }
        });
    }

    private static bool OtherInstanceRunning() {
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        var others = System.Diagnostics.Process.GetProcessesByName(self.ProcessName);
        try {
            return others.Any(p => p.Id != self.Id);
        } finally {
            foreach (var process in others) {
                process.Dispose();
            }
        }
    }

    private static void SweepTempCopies() {
        // Both roots, whichever the setting picks today: the copies may
        // have been made under the other one before it was switched.
        var now = DateTime.UtcNow;
        int removed = TempFiles.Sweep(now, AppPaths.DataTmp) + TempFiles.Sweep(now, AppPaths.SystemTmp);
        if (removed > 0) {
            Log.Info($"Temporary copies: {removed} folder(s) swept");
        }
    }


    /// <summary>
    /// Caps how many session logs and crash bundles the data folder keeps.
    /// On the pool: it is a directory listing and a pile of deletes, and
    /// nothing on the way to the first frame needs the answer.
    /// </summary>
    private static void SweepLogs() {
        string? current = ServiceLocator.TryGet<ILogFile>()?.FilePath;
        _ = Task.Run(() => {
            var (logs, crashes) = LogFolders.Sweep(AppPaths.Logs, AppPaths.Crashes, current);
            if (logs > 0 || crashes > 0) {
                Log.Info($"Log retention: removed {logs} logs, {crashes} crash bundles");
            }
        });
    }


    /// <summary>
    /// The newest session log but this one, read for its last line: none -
    /// that session died without a word, and its pid is what the Windows
    /// event log knows it by. A second Wander still running writes into the
    /// same folder; its log has no end yet, and is no news. On the pool.
    /// </summary>
    private static void WarnIfLastSessionDied() {
        string? current = ServiceLocator.TryGet<ILogFile>()?.FilePath;
        _ = Task.Run(() => {
            try {
                var last = new DirectoryInfo(AppPaths.Logs).EnumerateFiles("session-*.log")
                    .Where(f => !string.Equals(f.FullName, current, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(f => f.LastWriteTimeUtc)
                    .FirstOrDefault();
                if (last is null || SessionEnd.IsIn(TailOf(last.FullName))) {
                    return;
                }

                int? pid = SessionEnd.PidOf(last.Name);
                if (pid is { } id && IsWanderRunning(id)) {
                    return;
                }
                Log.Warn($"Previous session ended without a word: pid {pid?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?"}, " +
                    $"last written {last.LastWriteTime:yyyy-MM-dd HH:mm:ss} ({last.Name})");
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                // No folder yet, or the log held shut: nothing to say.
            }
        });
    }

    private static string TailOf(string path) {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        stream.Seek(Math.Max(0, stream.Length - LogTailBytes), SeekOrigin.Begin);
        using var reader = new StreamReader(stream);

        return reader.ReadToEnd();
    }

    private static bool IsWanderRunning(int pid) {
        try {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            using var self = System.Diagnostics.Process.GetCurrentProcess();

            return string.Equals(process.ProcessName, self.ProcessName, StringComparison.OrdinalIgnoreCase);
        } catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) {
            // Not running.
            return false;
        }
    }


    /// <summary>
    /// Whether this fault may raise the crash-report dialog now. The fatal
    /// handler does not ask: that process is going down, and its one report
    /// is the only one there will be.
    /// </summary>
    private static bool ShouldOffer(string message, Exception ex, DateTime nowUtc) {
        string signature = RepeatCollapser.Signature("ERROR", message, ex);
        if (signature == _lastOfferSignature && nowUtc - _lastOfferUtc < _offerInterval) {
            return false;
        }
        _lastOfferSignature = signature;
        _lastOfferUtc = nowUtc;

        return true;
    }


    /// <summary>
    /// The process is going down on an exception: the operations are
    /// stopped and get <see cref="_crashWait"/> to close their files, so a
    /// half-written copy is not left locked and an encoder is not left
    /// running. Blocking, and nothing goes through the dispatcher - it may
    /// be the thing that died.
    /// </summary>
    private static void StopOperationsBeforeDying() {
        try {
            AbandonOperations();
            // TryGet: a fault before the bootstrap has no tracker yet.
            if (ServiceLocator.TryGet<OperationTracker>() is { } tracker && !tracker.WhenIdleAsync(_crashWait).Result) {
                Log.Current.Warn($"Crash: operation(s) still running after {_crashWait.TotalSeconds:F0} s");
            }
        } catch (Exception ex) {
            Log.Current.Error("Crash: stopping the operations failed", ex);
        }
    }


    /// <summary>
    /// The bootstrap failed - before the log was open, or after: the log
    /// has the line when it got that far, and the session its end; the
    /// person gets a message box - in the system's language when the
    /// settings were not read yet - and a smoke run the exit code alone,
    /// nobody is there to dismiss a box.
    /// </summary>
    private static void DieOnStartup(Exception ex) {
        Log.Current.Error("Startup failed", ex);
        EndSession(SessionEnd.Fatal, 1);
        if (!Headless) {
            try {
                MessageBox.Show(
                    string.Format(Strings.CrashStartupFailed, ex.GetType().Name, ex.Message),
                    Strings.CrashTitle, MessageBoxButton.OK, MessageBoxImage.Error);
            } catch {
                // Not even a message box: the exit code is what is left.
            }
        }
        Environment.Exit(1);
    }


    /// <summary>
    /// Last-resort exception logging. A file manager dying silently mid-batch
    /// is the worst possible failure mode — at minimum the session log must
    /// record what happened, and recoverable UI-thread faults should not take
    /// the whole process down.
    /// </summary>
    private void HookCrashLogging() {
        // Log.Current at the moment of writing, never kept: the hooks go on
        // before the bootstrap, when there is no logger yet.
        DispatcherUnhandledException += (_, args) => {
            Log.Current.Error("Unhandled dispatcher exception", args.Exception);
            switch (UiFault.Answer(IsShuttingDown, Dispatcher.HasShutdownStarted, Headless)) {
                case UiFaultAnswer.Exit:
                    // On the way out: swallowed, it left a process with no
                    // window for hours (audit L3). No report - the window
                    // is gone; the log has the stack.
                    args.Handled = true;
                    StopOperationsBeforeDying();
                    EndSession(SessionEnd.ExitCrash, 1);
                    Environment.Exit(1);

                    return;

                case UiFaultAnswer.ShutDown:
                    // No dialog under --smoke: nobody is there to dismiss it,
                    // and a check that hangs on a message box is worse than
                    // one that fails. The exit code carries the news instead.
                    args.Handled = true;
                    StopOperationsBeforeDying();
                    _endReason = SessionEnd.Fatal;
                    ShutdownWithoutAsking(1);

                    return;

                default:
                    if (ShouldOffer("Unhandled dispatcher exception", args.Exception, DateTime.UtcNow)) {
                        CrashReporter.Offer(args.Exception, fatal: false);
                    }
                    args.Handled = true;

                    return;
            }
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) => {
            // Process is going down — flush what we know while we still can.
            var ex = args.ExceptionObject as Exception;
            Log.Current.Error($"Fatal unhandled exception (terminating={args.IsTerminating})", ex);
            StopOperationsBeforeDying();
            EndSession(SessionEnd.Fatal, UnhandledExceptionExitCode);
            if (ex is not null && !Headless) {
                CrashReporter.Offer(ex, fatal: true);
            }
        };

        TaskScheduler.UnobservedTaskException += (_, args) => {
            Log.Current.Error("Unobserved task exception", args.Exception);
            args.SetObserved();
        };
    }
}
