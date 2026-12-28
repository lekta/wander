using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Wander.App;
using Wander.App.Controllers;
using Wander.App.Controls;
using Wander.App.Dialogs;
using Wander.App.Resources;
using Wander.App.Util;
using Wander.App.ViewModels;
using Wander.Core;
using Wander.Core.FileSystem;
using Wander.Core.Folders;
using Wander.Core.Layout;
using Wander.Core.Navigation;
using Wander.Core.Operations;
using Wander.Core.Panels;
using Wander.Core.Persistence;
using Wander.Core.Shell;
using Wander.Core.Workspace;
using Wander.Platform.Windows.FileSystem;

namespace Wander.Harness.Host;

/// <summary>
/// Executes scenario steps on the UI thread against the live window and
/// view model. Every verb is one switch arm in <see cref="ExecuteAsync"/>;
/// the conventions that keep a scenario honest live here too:
/// <list type="bullet">
///   <item>steps that change files refuse to run unless the current folder
///   is inside the sandbox (<see cref="EnsureInSandbox"/>);</item>
///   <item>"idle" means the listing is not loading, the first-screen line
///   for the folder we navigated to has arrived (or five seconds passed),
///   and nothing has been logged for a while - the same signals a person
///   would wait for;</item>
///   <item>a failed step gets a screenshot before the run stops.</item>
/// </list>
/// </summary>
[SuppressMessage("Design", "CA1001",
    Justification = "_metrics is disposed at the end of Run - a runner runs its scenario once.")]
public sealed class ScenarioRunner {
    private const int FirstScreenWaitMs = 5000;

    private readonly RunContext _context;
    private readonly MainWindow _window;
    private readonly MainViewModel _vm;
    private readonly CapturingLogger _log;
    private readonly ScriptedDialogs _dialogs;
    private readonly RunReport _report;
    private readonly MetricsSampler _metrics = new();
    private readonly Dictionary<string, FileStream> _locked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The phone of the scenarios, when the app runs with one (HarnessApp).</summary>
    private readonly HarnessDevice? _device;
    private int _shots;
    private string? _awaitedFolder;
    private volatile bool _firstScreenSeen;

    /// <summary>Where the last <c>place</c> step left its row, from the top of the list - what <c>assert-place kept</c> compares with.</summary>
    private double? _place;


    public ScenarioRunner(
        RunContext context, MainWindow window, MainViewModel vm,
        CapturingLogger log, ScriptedDialogs dialogs, RunReport report) {
        _context = context;
        _window = window;
        _vm = vm;
        _log = log;
        _dialogs = dialogs;
        _report = report;
        _log.Logged += OnLogged;
        _device = ServiceLocator.TryGet<IDeviceContent>() as HarnessDevice;
        if (_device is not null) {
            _device.WentAway += OnDeviceWentAway;
        }
    }


    public async Task<int> RunAsync() {
        var scenario = _context.Scenario;
        bool failed = false;
        _metrics.Take("start");
        _log.Info($"HARNESS scenario '{scenario.Name}' starts: {scenario.Steps.Count} steps, sandbox {_context.SandboxRoot}");

        for (int i = 0; i < scenario.Steps.Count; i++) {
            var step = scenario.Steps[i];
            string verb = step.Str("do") ?? "?";
            if (NotOpenedAsFolderHere(step) is { } reason) {
                _report.Step(i + 1, Describe(step), "skipped", 0, reason);
                _log.Info($"HARNESS step {i + 1} skipped: {reason}");

                continue;
            }
            var clock = Stopwatch.StartNew();
            int logStart = _log.Count;
            _log.Info($"HARNESS step {i + 1}: {Describe(step)}");
            try {
                await WithTimeout(ExecuteAsync(step, logStart), step.Int("timeoutMs", scenario.StepTimeoutMs), verb);
                _report.Step(i + 1, Describe(step), "ok", clock.ElapsedMilliseconds);
            } catch (Exception ex) {
                failed = true;
                string? shot = TrySaveScreenshot($"fail-{i + 1}");
                string detail = $"{ex.GetType().Name}: {ex.Message}" + (shot is null ? "" : $" ({Path.GetFileName(shot)})");
                _report.Step(i + 1, Describe(step), "FAIL", clock.ElapsedMilliseconds, detail);
                _log.Error($"HARNESS step {i + 1} '{verb}' failed", ex);
                if (scenario.StopOnFailure) {
                    break;
                }
            }
        }

        _metrics.Take("end");
        _metrics.WriteJson(Path.Combine(_context.OutDir, "metrics.json"));
        _report.Metrics = _metrics.Summary();
        _metrics.Dispose();
        foreach (var held in _locked.Values) {
            held.Dispose();
        }
        _locked.Clear();
        _log.Logged -= OnLogged;
        if (_device is not null) {
            _device.WentAway -= OnDeviceWentAway;
        }

        return failed ? 2 : 0;
    }


    // --- Steps ---------------------------------------------------------

    private async Task ExecuteAsync(JsonElement step, int logStart) {
        string verb = (step.Str("do") ?? "").ToLowerInvariant();
        switch (verb) {
            case "navigate": {
                    string path = _context.Expand(step.Require("path"));
                    _awaitedFolder = path.TrimEnd('\\', '/');
                    _firstScreenSeen = false;
                    _vm.NavigateTo(path, NavigationSource.External);
                    if (step.Bool("wait") != false) {
                        await WaitIdleAsync(step);
                    }
                    break;
                }
            case "wait-idle":
                await WaitIdleAsync(step);
                break;
            case "screenshot":
                await YieldAsync();
                SaveScreenshot(step.Str("name") ?? "shot");
                break;
            case "view":
                _vm.ViewMode = Enum.Parse<ViewMode>(step.Require("mode"), ignoreCase: true);
                await WaitIdleAsync(step);
                break;
            case "select":
                SelectEntries(step.Strings("names"));
                await YieldAsync();
                break;
            case "command":
                RunCommand(step.Require("name"));
                await WaitIdleAsync(step);
                break;
            case "rename": {
                    EnsureInSandbox("rename");
                    var entry = Entry(step.Require("name"));
                    if (!string.Equals(_vm.RenamingPath, entry.FullPath, StringComparison.OrdinalIgnoreCase)) {
                        _vm.BeginRename(entry);
                        await YieldAsync();
                    }
                    // As with Enter: the renamed row selected once it lands.
                    _vm.CommitRename(step.Require("to"), takeFocus: true);
                    await WaitIdleAsync(step);
                    break;
                }
            case "key":
                RaiseKey(step.Require("key"), step.Int("repeat", 1));
                await YieldAsync();
                break;
            case "settings":
                SetSetting(step.Require("name"), step.Require("value"));
                await WaitIdleAsync(step);
                break;
            case "dialogs":
                ApplyDialogPolicy(step);
                break;
            case "fs":
                FileSystemOp(step);
                break;
            case "preview-format":
                await PreviewFormatAsync(step);
                break;
            case "preview": {
                    bool on = step.Bool("on") ?? true;
                    if (_vm.IsPreviewVisible != on) {
                        _vm.TogglePreviewCommand.Execute(null);
                    }
                    await WaitIdleAsync(step);
                    break;
                }
            case "helpers":
                SetHelpers(step.Strings("on"));
                await WaitIdleAsync(step);
                break;
            case "tree-expand":
                await TreeExpandAsync(step);
                break;
            case "tree-rename":
                await TreeRenameAsync(step);
                break;
            case "tree-target":
                TreeTarget(step);
                await YieldAsync();
                break;
            case "assert-tree":
                AssertTree(step);
                break;
            case "bookmark":
                Bookmark(step);
                await WaitIdleAsync(step);
                break;
            case "search":
                await SearchAsync(step);
                break;
            case "soak":
                await SoakAsync(step);
                break;
            case "assert-log":
                AssertLog(step, logStart);
                break;
            case "assert-entries":
                AssertEntries(step);
                break;
            // The finished operations (FILEOPS, "operation record"): waits
            // out the running first - wait-idle does not wait for operations.
            case "assert-operations":
                await AssertOperationsAsync(step);
                break;
            // A finished row's "Повторить" - the newest that has one.
            case "retry-last-operation": {
                    EnsureInSandbox(verb);
                    await WaitOperationsAsync();
                    var row = _vm.Operations.FirstOrDefault(o => o.IsFinished && o.RetryCommand.CanExecute(null))
                        ?? throw new InvalidOperationException("no finished operation to retry");
                    row.RetryCommand.Execute(null);
                    await WaitIdleAsync(step);
                    break;
                }
            // "Убрать завершённые"; with "all" the ones with problems too, as Shift does.
            case "dismiss-operations":
                ServiceLocator.Get<OperationTracker>().DismissFinished(problemsToo: step.Bool("all") ?? true);
                await YieldAsync();
                break;
            case "assert-path":
                AssertPath(step);
                break;
            case "assert-status":
                AssertStatus(step);
                break;
            case "assert-pane":
                AssertPane(step);
                break;
            case "post":
                _vm.Workspace.Post(EventOf(step));
                await WaitIdleAsync(step);
                break;
            case "assert-state":
                AssertState(step);
                break;
            case "assert-focus":
                AssertFocus(step);
                break;
            case "assert-folders":
                AssertFolders(step);
                break;
            case "sort":
                _vm.SetSortKeyCommand.Execute(step.Require("key"));
                await WaitIdleAsync(step);
                break;
            // Stars or a colour on the selection - the gallery's digits and
            // Shift + digits; the creation question goes to the dialog policy.
            case "rate":
                EnsureInSandbox("rate");
                if (step.TryGetProperty("rank", out var rank)) {
                    _vm.SetRankForSelection(rank.GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture));
                } else {
                    _vm.SetColorForSelection(step.Int("color", 0));
                }
                await WaitIdleAsync(step);
                break;
            case "assert-files":
                AssertFiles(step);
                break;
            case "stars":
                if (step.Bool("clear") == true) {
                    _vm.ClearRatingFilterCommand.Execute(null);
                } else {
                    _vm.ClickRankFilter(step.Int("rank", 1), toggle: false);
                }
                await WaitIdleAsync(step);
                break;
            case "place":
                await PlaceAsync(step);
                break;
            case "assert-place":
                await YieldAsync();
                AssertPlace(step);
                break;
            case "drop":
                Drop(step);
                await WaitIdleAsync(step);
                break;
            case "device":
                await DeviceAsync(step);
                break;
            case "measure":
                _metrics.Take(step.Str("name") ?? "measure");
                break;
            case "sleep":
                await Task.Delay(step.Int("ms", 500));
                break;
            case "note":
                _report.Note(step.Require("text"));
                break;
            default:
                throw new InvalidDataException($"unknown step '{verb}'");
        }
    }

    private void RunCommand(string name) {
        switch (name.ToLowerInvariant()) {
            case "delete":
                EnsureInSandbox(name);
                Invoke(name, _vm.DeleteCommand);
                break;
            case "permanent-delete":
                EnsureInSandbox(name);
                Invoke(name, _vm.PermanentDeleteCommand);
                break;
            case "copy":
                Invoke(name, _vm.CopyCommand);
                break;
            // "Скопировать в..." on a phone's rows: the folder comes from the dialog policy.
            case "copy-to":
                Invoke(name, _vm.CopyToCommand);
                break;
            case "cut":
                Invoke(name, _vm.CutCommand);
                break;
            case "paste":
                EnsureInSandbox(name);
                Invoke(name, _vm.PasteCommand);
                break;
            case "new-folder":
                EnsureInSandbox(name);
                Invoke(name, _vm.NewFolderCommand);
                break;
            case "refresh":
                Invoke(name, _vm.RefreshCommand);
                break;
            case "undo":
                EnsureInSandbox(name);
                Invoke(name, _vm.UndoCommand);
                break;
            case "up":
                Invoke(name, _vm.UpCommand);
                break;
            case "back":
                Invoke(name, _vm.BackCommand);
                break;
            case "forward":
                Invoke(name, _vm.ForwardCommand);
                break;
            case "clear-search":
                Invoke(name, _vm.ClearSearchCommand);
                break;
            default:
                throw new InvalidDataException($"unknown command '{name}'");
        }
    }

    /// <summary>
    /// Runs a command the way the window does - through its CanExecute. A
    /// disabled menu row and a hotkey in a place that refuses it both do
    /// nothing, and a scenario asking for one has to see that same nothing
    /// rather than the guts of a command the user could never have fired.
    /// The refusal is written into the report: silence would look like the
    /// command had run.
    /// </summary>
    private void Invoke(string name, RelayCommand command) {
        if (!command.CanExecute(null)) {
            _report.Note($"command '{name}' is not available here - not run");
            _log.Info($"HARNESS command '{name}' unavailable, skipped");

            return;
        }

        command.Execute(null);
    }


    // --- Waiting -------------------------------------------------------

    private async Task WaitIdleAsync(JsonElement step) {
        int quietMs = step.Int("quietMs", 400);
        int timeoutMs = step.Int("idleTimeoutMs", 15_000);
        var clock = Stopwatch.StartNew();

        while (true) {
            await YieldAsync();
            bool waitingFirstScreen = _awaitedFolder is not null && !_firstScreenSeen && clock.ElapsedMilliseconds < FirstScreenWaitMs;
            if (!_vm.IsListLoading && !waitingFirstScreen && _log.MillisecondsSinceLastLine >= quietMs) {
                _awaitedFolder = null;

                return;
            }
            if (clock.ElapsedMilliseconds > timeoutMs) {
                throw new TimeoutException(
                    $"not idle after {timeoutMs} ms (listLoading={_vm.IsListLoading}, quiet for {_log.MillisecondsSinceLastLine} ms)");
            }

            await Task.Delay(50);
        }
    }

    private static Task YieldAsync() {
        return Dispatcher.Yield(DispatcherPriority.ContextIdle).GetAwaiter().IsCompleted
            ? Task.CompletedTask
            : YieldSlow();

        static async Task YieldSlow() {
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        }
    }

    private static async Task WithTimeout(Task work, int timeoutMs, string verb) {
        var done = await Task.WhenAny(work, Task.Delay(timeoutMs));
        if (done != work) {
            throw new TimeoutException($"step '{verb}' did not finish in {timeoutMs} ms");
        }

        await work;
    }

    private void OnLogged(LogLine line) {
        string? folder = _awaitedFolder;
        if (folder is null || !line.Message.StartsWith("First screen", StringComparison.Ordinal)) {
            return;
        }
        if (line.Message.TrimEnd('\\', '/').EndsWith(folder, StringComparison.OrdinalIgnoreCase)) {
            _firstScreenSeen = true;
        }
    }


    // --- Selection, keys, settings ------------------------------------

    private FileSystemEntry Entry(string name) {
        return _vm.Entries.FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"no entry named '{name}' in {_vm.CurrentPath}");
    }

    /// <summary>
    /// The control the current view mode is showing. Rows are counted and
    /// selected through it rather than through the view model, because the
    /// two do not hold the same thing: the name filter is a view filter, so
    /// <c>Entries</c> keeps the whole folder while the control shows what
    /// is left of it.
    /// </summary>
    private Selector ActiveList() {
        var list = _window.FileList;

        return _vm.ViewMode switch {
            ViewMode.Details => list.DetailsView,
            ViewMode.Tiles => list.TilesView,
            ViewMode.LargeIcons => list.IconsView,
            _ => list.GalleryView,
        };
    }

    private void SelectEntries(string[] names) {
        var entries = names.Select(Entry).ToList();
        var list = _window.FileList;
        var active = ActiveList();
        // Through the control, not the view model: the list's own
        // SelectionChanged is what keeps SelectedEntries and the preview in
        // step, and that is the path a click takes.
        var items = active switch {
            ListBox lb => lb.SelectedItems,
            DataGrid dg => dg.SelectedItems,
            _ => throw new InvalidOperationException("unknown list control"),
        };
        items.Clear();
        foreach (var entry in entries) {
            items.Add(entry);
        }
        list.FocusList();
        // Selecting in the list is the keyboard being there - told
        // directly, as the harness window never has the keyboard.
        _vm.NoteKeyboardZone(WindowZone.FileList, ZoneReason.Programmatic);
    }

    private void RaiseKey(string keyName, int repeat) {
        var key = Enum.Parse<Key>(keyName, ignoreCase: true);
        var target = Keyboard.FocusedElement ?? _window.FileList;
        var source = PresentationSource.FromDependencyObject((DependencyObject)target)
            ?? PresentationSource.FromVisual(_window)
            ?? throw new InvalidOperationException("window has no presentation source");

        for (int i = 0; i < repeat; i++) {
            bool handled = Raise(Keyboard.PreviewKeyDownEvent, Keyboard.KeyDownEvent);
            Raise(Keyboard.PreviewKeyUpEvent, Keyboard.KeyUpEvent);
            _log.Info($"HARNESS key {key} on {target.GetType().Name}: handled={handled}");
            if (!handled) {
                InvokeKeyBinding(key);
            }
        }

        bool Raise(RoutedEvent preview, RoutedEvent main) {
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = preview };
            target.RaiseEvent(args);
            if (args.Handled) {
                return true;
            }

            var bubble = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = main };
            target.RaiseEvent(bubble);

            return bubble.Handled;
        }
    }

    /// <summary>
    /// The window's own <c>InputBindings</c>, replayed by hand. WPF matches
    /// those inside the input manager, off a real keystroke; a routed event
    /// raised on an element bubbles past them, so Enter, F5, Ctrl+C and the
    /// rest of the hotkeys would do nothing in a scenario that pressed
    /// them. Runs only when nobody handled the key, which is exactly the
    /// point at which WPF would have reached the bindings.
    /// </summary>
    private void InvokeKeyBinding(Key key) {
        var modifiers = Keyboard.Modifiers;
        foreach (var binding in _window.InputBindings.OfType<KeyBinding>()) {
            if (binding.Key != key || binding.Modifiers != modifiers || binding.Command is not { } command) {
                continue;
            }

            if (command.CanExecute(binding.CommandParameter)) {
                command.Execute(binding.CommandParameter);
            } else {
                _report.Note($"hotkey '{key}' is not available here - not run");
            }

            return;
        }
    }

    private void SetSetting(string name, string value) {
        var property = _vm.Settings.GetType().GetProperty(name)
            ?? throw new InvalidDataException($"no setting '{name}'");
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        object converted = type.IsEnum
            ? Enum.Parse(type, value, ignoreCase: true)
            : Convert.ChangeType(value, type, System.Globalization.CultureInfo.InvariantCulture);
        property.SetValue(_vm.Settings, converted);
    }

    /// <summary>
    /// The review helpers named in <paramref name="on"/> switched on, every
    /// other one off - the step says the whole set, the way the strip over
    /// the list would leave it.
    /// </summary>
    private void SetHelpers(string[] on) {
        var switches = typeof(ReviewHelpers).GetProperties()
            .Where(p => p.PropertyType == typeof(bool) && p.GetSetMethod() is not null)
            .ToArray();
        foreach (string name in on) {
            if (!switches.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))) {
                throw new InvalidDataException($"no helper '{name}'");
            }
        }

        foreach (var property in switches) {
            property.SetValue(_vm.Helpers, on.Contains(property.Name, StringComparer.OrdinalIgnoreCase));
        }
    }

    private void ApplyDialogPolicy(JsonElement step) {
        if (step.Bool("default") is { } fallback) {
            _dialogs.DefaultAnswer = fallback;
        }
        if (step.Str("kind") is { } kind) {
            _dialogs.Answer(Enum.Parse<DialogKind>(kind, ignoreCase: true), step.Bool("accept") ?? true);
        }
        if (step.TryGetProperty("choice", out var choice)) {
            if (step.Str("kind") is { } choiceKind) {
                _dialogs.AnswerChoice(Enum.Parse<DialogKind>(choiceKind, ignoreCase: true), choice.GetInt32());
            } else {
                _dialogs.ChoiceAnswer = choice.GetInt32();
            }
        }
        if (step.Str("conflict") is { } conflict) {
            _dialogs.Conflict = Enum.Parse<ConflictResolution>(conflict, ignoreCase: true);
        }
        if (step.TryGetProperty("prompt", out var prompt)) {
            _dialogs.PromptAnswer = prompt.ValueKind == JsonValueKind.String ? prompt.GetString() : null;
        }
        if (step.TryGetProperty("folder", out var folder)) {
            _dialogs.FolderAnswer = folder.ValueKind == JsonValueKind.String ? _context.Expand(folder.GetString()!) : null;
        }
    }

    private void FileSystemOp(JsonElement step) {
        string path = _context.Expand(step.Require("path"));
        if (!IsInSandbox(path)) {
            throw new InvalidOperationException($"fs step outside the sandbox: {path}");
        }

        // With "count", create and delete are about that many files: {n} in
        // the name is their number, 001 and up.
        var series = Enumerable.Range(1, step.Int("count", 1))
            .Select(n => path.Replace("{n}", n.ToString("000"), StringComparison.Ordinal))
            .ToList();

        switch (step.Require("op").ToLowerInvariant()) {
            case "create":
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                foreach (string file in series) {
                    File.WriteAllBytes(file, new byte[step.Int("bytes", 0)]);
                }
                break;
            // A rename or a move made by another program.
            case "move": {
                    string to = _context.Expand(step.Require("to"));
                    if (!IsInSandbox(to)) {
                        throw new InvalidOperationException($"fs step outside the sandbox: {to}");
                    }
                    if (Directory.Exists(path)) {
                        Directory.Move(path, to);
                    } else {
                        File.Move(path, to);
                    }
                    break;
                }
            // A rename made by another program: "to" is the new name, in the same folder.
            case "rename": {
                    string to = Path.Combine(Path.GetDirectoryName(path)!, step.Require("to"));
                    if (Directory.Exists(path)) {
                        Directory.Move(path, to);
                    } else {
                        File.Move(path, to);
                    }
                    break;
                }
            case "mkdir":
                Directory.CreateDirectory(path);
                break;
            // A file copied by another program - a photo of the sandbox put
            // on the scenarios' phone, its date with it.
            case "copy": {
                    string to = _context.Expand(step.Require("to"));
                    if (!IsInSandbox(to)) {
                        throw new InvalidOperationException($"fs step outside the sandbox: {to}");
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    File.Copy(path, to, overwrite: true);
                    break;
                }
            case "append":
                File.AppendAllText(path, step.Str("text") ?? "x");
                break;
            // A sidecar saved by another program: the whole file anew.
            case "write":
                File.WriteAllText(path, step.Require("text"));
                break;
            // The rating inside a synthetic CR3 rewritten in place, the way
            // exiftool does it; "keepTime" as with its -P.
            case "camera-rating": {
                    var modified = File.GetLastWriteTimeUtc(path);
                    byte[] bytes = File.ReadAllBytes(path);
                    string latin = System.Text.Encoding.Latin1.GetString(bytes);
                    string rewritten = Regex.Replace(latin, @"<xmp:Rating>\d</xmp:Rating>", $"<xmp:Rating>{step.Int("rating", 0)}</xmp:Rating>");
                    File.WriteAllBytes(path, System.Text.Encoding.Latin1.GetBytes(rewritten));
                    if (step.Bool("keepTime") == true) {
                        File.SetLastWriteTimeUtc(path, modified);
                    }
                    break;
                }
            // Missing is not an error: this is the step a scenario opens
            // with to clear what a previous run left when it died halfway,
            // and it has to work on a clean sandbox too.
            case "delete":
                foreach (string gone in series) {
                    if (Directory.Exists(gone)) {
                        Directory.Delete(gone, recursive: true);
                    } else if (File.Exists(gone)) {
                        File.Delete(gone);
                    }
                }
                break;
            // "The file is in use" needs somebody using it. Held here
            // rather than by the sandbox builder: a run against a sandbox
            // it did not rebuild would find the handle long gone, and the
            // check would quietly pass by testing nothing.
            case "lock":
                _locked[path] = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                break;
            case "unlock":
                if (_locked.Remove(path, out var held)) {
                    held.Dispose();
                }
                break;
            default:
                throw new InvalidDataException($"unknown fs op '{step.Str("op")}'");
        }
    }


    // --- Panels, search, soak ------------------------------------------

    /// <summary>
    /// Opens one of the two panels down to a folder, a level at a time, the
    /// way chevrons would - each one an event for the window's model, and
    /// each level waited for: a branch reads its children off the disk when
    /// it opens, and asking for a path six levels down before any of them
    /// has come in finds nothing. The panel's cursor ends on the row.
    /// </summary>
    private async Task TreeExpandAsync(JsonElement step) {
        string path = _context.Expand(step.Require("path"));
        var pane = IsBookmarkPanel(step) ? Pane.Bookmarks : Pane.Drives;
        var top = _vm.Workspace.State.Panel(pane).TopHolding(path)
            ?? throw new InvalidOperationException(
                $"'{path}' is not reachable in the {pane} panel (rows: {string.Join(", ", _vm.Trees.Lines(pane).Select(l => l.Name))})");

        var chain = PanelPaths.Chain(top.Path, path).ToList();
        // The row itself is opened too unless the scenario only wanted it
        // brought into view - "expanded" in this panel means "its children
        // are visible", which is what a chevron click does.
        if (step.Bool("expand") == false) {
            chain.RemoveAt(chain.Count - 1);
        }
        foreach (string row in chain) {
            if (!_vm.Workspace.State.Panel(pane).IsExpanded(row)) {
                _vm.Workspace.Post(new ChevronToggled(pane, row, Open: true, All: false));
            }
            await WaitLevelAsync(pane, row);
        }
        _vm.Workspace.Post(new CaretMoved(pane, path));
        await WaitIdleAsync(step);
    }

    /// <summary>The level under <paramref name="path"/> read, or ten seconds gone.</summary>
    private async Task WaitLevelAsync(Pane pane, string path) {
        var clock = Stopwatch.StartNew();
        while (_vm.Workspace.State.Panel(pane).LevelOf(path).State != LevelState.Loaded) {
            if (clock.ElapsedMilliseconds > 10_000) {
                throw new InvalidOperationException($"the level under '{path}' in the {pane} panel was not read in 10 s");
            }
            await Task.Delay(20);
        }
    }

    /// <summary>
    /// F2 on a panel row, from the view model's side: the editor and the
    /// key are WPF's and cannot be driven from here (no input emulation);
    /// what lies under them can - the operation, the rows following the
    /// new name in both panels, the listing when the folder is open, the
    /// bookmarks.
    /// </summary>
    private async Task TreeRenameAsync(JsonElement step) {
        EnsureInSandbox("tree-rename");
        string path = _context.Expand(step.Require("path"));
        if (!IsInSandbox(path)) {
            throw new InvalidOperationException($"refusing 'tree-rename' outside the sandbox: '{path}'");
        }

        string to = step.Require("to");
        if (await _vm.RenameFolderAsync(path, to) is null) {
            throw new InvalidOperationException($"'{path}' was not renamed to '{to}' (the log says why)");
        }
        await WaitIdleAsync(step);
    }

    /// <summary>
    /// The keyboard in a panel, its cursor on the row on the path - the two
    /// facts the target is read from (TargetRules), reported the way the
    /// window and the panel report them. The row is selected in its panel;
    /// the list keeps its selection (decision B2); the folder is what
    /// Delete, Ctrl+C and Paste are about. The zone is told directly: the
    /// harness window is never active and never has the keyboard.
    /// </summary>
    private void TreeTarget(JsonElement step) {
        string path = _context.Expand(step.Require("path"));
        bool bookmarks = IsBookmarkPanel(step);
        var line = FindTreeRow(path, bookmarks)
            ?? throw new InvalidOperationException($"'{path}' is not a row on screen");
        _vm.Workspace.Post(new CaretMoved(bookmarks ? Pane.Bookmarks : Pane.Drives, line.FullPath));
        _vm.NoteKeyboardZone(bookmarks ? WindowZone.Bookmarks : WindowZone.Drives, ZoneReason.Programmatic);
    }

    /// <summary>
    /// A row of a panel as the panel shows it now: whether it is there, has
    /// a chevron, is open, is lit (under the panel's cursor), what it is
    /// labelled. Nothing is opened on the way - an assertion about a chevron
    /// must not change what it looks at - so a closed branch on the way is a
    /// scenario mistake (tree-expand first).
    /// </summary>
    private void AssertTree(JsonElement step) {
        string path = _context.Expand(step.Require("path"));
        var line = FindTreeRow(path, IsBookmarkPanel(step));
        if (step.Bool("exists") == false) {
            if (line is not null) {
                throw new InvalidOperationException($"'{path}' is still a row in the panel");
            }

            return;
        }
        if (line is null) {
            throw new InvalidOperationException($"'{path}' is not a row in the panel");
        }

        if (step.Bool("chevron") is { } chevron && line.HasChevron != chevron) {
            throw new InvalidOperationException($"'{path}' {(chevron ? "has no chevron" : "still has a chevron")}");
        }
        if (step.Bool("expanded") is { } expanded && line.IsExpanded != expanded) {
            throw new InvalidOperationException($"'{path}' is {(line.IsExpanded ? "open" : "closed")}, expected {(expanded ? "open" : "closed")}");
        }
        if (step.Bool("selected") is { } selected && line.IsCaret != selected) {
            throw new InvalidOperationException($"'{path}' is {(line.IsCaret ? "" : "not ")}lit");
        }
        if (step.Str("name") is { } name && !string.Equals(line.Name, name, StringComparison.Ordinal)) {
            throw new InvalidOperationException($"'{path}' is labelled '{line.Name}', expected '{name}'");
        }
    }

    private static bool IsBookmarkPanel(JsonElement step) {
        return string.Equals(step.Str("panel"), "bookmark", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The line on <paramref name="path"/> among the lines the panel draws.
    /// Null when the row it would be under is drawn open and the line is not
    /// there; a closed branch, or a row above it that is not drawn at all,
    /// throws - "absent" must not be confused with "not looked at".
    /// </summary>
    private TreeNodeViewModel? FindTreeRow(string path, bool bookmarks) {
        var pane = bookmarks ? Pane.Bookmarks : Pane.Drives;
        var lines = _vm.Trees.Lines(pane);
        if (lines.FirstOrDefault(l => PanelPaths.Same(l.FullPath, path)) is { } line) {
            return line;
        }

        string? parent = PanelPaths.Parent(path);
        var above = parent is null ? null : lines.FirstOrDefault(l => PanelPaths.Same(l.FullPath, parent));
        // A bookmark is a row at the top whatever its folder's parent: with
        // nothing above it shown, it is simply not among the bookmarks - a
        // device's while the device is unplugged.
        if (above is { IsExpanded: true } || (bookmarks && above is null)) {
            return null;
        }

        throw new InvalidOperationException(
            above is null
                ? $"'{path}' is not reachable in the {pane} panel (rows: {string.Join(", ", lines.Select(l => l.Name))})"
                : $"'{above.FullPath}' is closed; assert-tree and tree-target do not open branches - tree-expand it first");
    }

    /// <summary>
    /// Selects the file with this extension, if the folder has one, and
    /// shoots it. Optional by design: the formats that need a real encoder
    /// are copied in from <c>tests\Fixtures</c> by extension, and a machine
    /// where nobody has supplied one still has to run the scenario - the
    /// hole is a line in the report rather than a failed step.
    ///
    /// <para>
    /// First match by name, so this is for extensions the generators do not
    /// write: ask for .pdf in the docs folder and you get the generated
    /// manual.pdf, which has a step of its own already.
    /// </para>
    /// </summary>
    private async Task PreviewFormatAsync(JsonElement step) {
        string extension = step.Require("ext");
        var entry = _vm.Entries
            .Where(e => e.Kind == EntryKind.File
                && string.Equals(Path.GetExtension(e.Name), extension, StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        if (entry is null) {
            _report.Note($"no {extension} in {_vm.CurrentPath}: no fixture for it, that branch of the pane was not opened");
            _log.Info($"HARNESS no {extension} here, step skipped");

            return;
        }

        SelectEntries(new[] { entry.Name });
        await WaitIdleAsync(step);
        SaveScreenshot(step.Str("name") ?? extension.TrimStart('.'));
    }

    private void Bookmark(JsonElement step) {
        string path = _context.Expand(step.Require("path"));
        switch (step.Require("op").ToLowerInvariant()) {
            case "add":
                _vm.Bookmarks.Add(path);
                break;
            case "remove":
                _vm.Bookmarks.Remove(path);
                break;
            // "Переименовать закладку..." - the name from the dialog policy (dialogs prompt).
            case "rename":
                _vm.RenameBookmark(path);
                break;
            default:
                throw new InvalidDataException($"unknown bookmark op '{step.Str("op")}'");
        }
    }

    /// <summary>
    /// Sets up a search the way the search window does and runs it, then
    /// waits for the pass to finish rather than for the log to go quiet: a
    /// deep search over a big folder is minutes of work that says nothing
    /// while it runs.
    /// </summary>
    private async Task SearchAsync(JsonElement step) {
        var search = _vm.ContentSearch;
        if (step.Str("box") is { } typed) {
            // Typed into the box over the list: the live filter, landed
            // first as it is under the pause a person types with, and the
            // walk under the folder that continues it (IsFilterPass). The
            // switch beside the box is set first: it outlives a step, and a
            // window step before this one may have turned it off.
            search.SearchSubfolders = step.Bool("subfolders") ?? true;
            search.FilterText = typed;
            await WaitIdleAsync(step);
        } else {
            search.NameQuery = step.Str("name") ?? "";
            search.TextQuery = step.Str("text") ?? "";
            search.SearchSubfolders = step.Bool("subfolders") ?? false;
            search.SearchBinaries = step.Bool("binaries") ?? false;
        }
        search.RunNow();

        var clock = Stopwatch.StartNew();
        int timeoutMs = step.Int("searchTimeoutMs", 60_000);
        while (search.IsRunning) {
            if (clock.ElapsedMilliseconds > timeoutMs) {
                throw new TimeoutException($"search still running after {timeoutMs} ms");
            }

            await YieldAsync();
            await Task.Delay(50);
        }

        _log.Info($"HARNESS search finished in {clock.ElapsedMilliseconds} ms, {_vm.Entries.Count} rows");
        await WaitIdleAsync(step);
    }

    /// <summary>
    /// Walks the sandbox at random for a while, taking a sample a minute.
    /// What it is looking for is not a crash but a shape: memory and
    /// handles that keep climbing for as long as it runs. The limits below
    /// are measured from the first sample, once the caches have filled -
    /// growth in the first minute is the app warming up, growth in the
    /// tenth is a leak.
    /// </summary>
    private async Task SoakAsync(JsonElement step) {
        var folders = Directory
            .EnumerateDirectories(_context.SandboxRoot, "*", SearchOption.TopDirectoryOnly)
            .SelectMany(d => new[] { d }.Concat(SafeChildren(d)))
            .ToList();
        if (folders.Count == 0) {
            throw new InvalidOperationException($"nothing to walk in {_context.SandboxRoot}");
        }

        var modes = new[] { ViewMode.Details, ViewMode.Tiles, ViewMode.LargeIcons, ViewMode.Gallery };
        var random = new Random(step.Int("seed", 20260902));
        var clock = Stopwatch.StartNew();
        long minutes = Math.Max(1, _context.SoakMinutes ?? step.Int("minutes", 5));
        long lastSample = 0;
        var samples = new List<Sample> { _metrics.Take("soak-0") };

        while (clock.ElapsedMilliseconds < minutes * 60_000) {
            string folder = folders[random.Next(folders.Count)];
            _awaitedFolder = folder.TrimEnd('\\', '/');
            _firstScreenSeen = false;
            _vm.NavigateTo(folder, NavigationSource.External);
            await WaitIdleAsync(step);

            if (random.Next(4) == 0) {
                _vm.ViewMode = modes[random.Next(modes.Length)];
                await WaitIdleAsync(step);
            }
            if (random.Next(8) == 0 && _vm.Entries.Count > 0) {
                SelectEntries(new[] { _vm.Entries[random.Next(_vm.Entries.Count)].Name });
                await YieldAsync();
            }

            if (clock.ElapsedMilliseconds - lastSample >= 60_000) {
                lastSample = clock.ElapsedMilliseconds;
                samples.Add(_metrics.Take($"soak-{samples.Count}"));
            }
        }

        samples.Add(_metrics.Take($"soak-{samples.Count}"));

        // The baseline is the end of the first minute, not the start of the
        // run: the first minute is the thumbnail caches filling, and every
        // soak would fail on that alone. A run too short to have one falls
        // back to the start and is measuring warm-up - which is why the
        // limits in soak.json come with a length.
        int baseIndex = samples.Count > 2 ? 1 : 0;
        var first = samples[baseIndex];
        var last = samples[^1];
        long grewMb = (last.WorkingSet - first.WorkingSet) / (1024 * 1024);
        int grewHandles = last.Handles - first.Handles;
        _report.Note(
            $"soak {minutes} min over {folders.Count} folders, measured from soak-{baseIndex}: " +
            $"working set {first.WorkingSet / (1024 * 1024)} -> {last.WorkingSet / (1024 * 1024)} MB (+{grewMb}), " +
            $"handles {first.Handles} -> {last.Handles} (+{grewHandles}), " +
            $"LOH {first.LohBytes / (1024 * 1024)} -> {last.LohBytes / (1024 * 1024)} MB, " +
            $"gen2 {last.Gen2 - first.Gen2}");

        int maxMb = step.Int("maxWorkingSetGrowthMb", 150);
        int maxHandles = step.Int("maxHandleGrowth", 500);
        if (grewMb > maxMb || grewHandles > maxHandles) {
            throw new InvalidOperationException(
                $"no plateau: working set +{grewMb} MB (limit {maxMb}), handles +{grewHandles} (limit {maxHandles})");
        }
    }

    private static IEnumerable<string> SafeChildren(string dir) {
        try {
            return Directory.EnumerateDirectories(dir, "*", SearchOption.TopDirectoryOnly).Take(20).ToList();
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return Array.Empty<string>();
        }
    }

    private static string Normalise(string path) {
        return path.TrimEnd('\\', '/').ToUpperInvariant();
    }

    private static bool IsUnderOrEqual(string path, string root) {
        if (string.IsNullOrEmpty(root)) {
            return false;
        }

        string normalised = Normalise(root);

        return path == normalised || path.StartsWith(normalised + "\\", StringComparison.Ordinal);
    }


    // --- Assertions ----------------------------------------------------

    private void AssertLog(JsonElement step, int logStart) {
        var lines = step.Str("scope") == "all" ? _log.All() : _log.Since(logStart);
        if (step.Str("contains") is { } text && !lines.Any(l => l.Message.Contains(text, StringComparison.OrdinalIgnoreCase))) {
            throw new InvalidOperationException($"log has no line containing '{text}'");
        }
        if (step.Str("regex") is { } pattern && !lines.Any(l => Regex.IsMatch(l.Message, pattern))) {
            throw new InvalidOperationException($"log has no line matching /{pattern}/");
        }
        if (step.Str("absent") is { } forbidden) {
            var hit = lines.FirstOrDefault(l => l.Message.Contains(forbidden, StringComparison.OrdinalIgnoreCase));
            if (hit is not null) {
                throw new InvalidOperationException($"log contains '{forbidden}': {hit.Message}");
            }
        }
        if (step.Bool("noErrors") == true) {
            // A scenario that provokes a failure on purpose - a locked
            // file, a permanent delete - names it in "allow". Naming it is
            // the point: an expected error stays asserted rather than
            // becoming a level the check stops looking at.
            var allowed = step.Strings("allow");
            var bad = lines.FirstOrDefault(l =>
                l.Level != "INFO"
                && !l.Message.StartsWith("HARNESS", StringComparison.Ordinal)
                && !allowed.Any(a => l.Message.Contains(a, StringComparison.OrdinalIgnoreCase)));
            if (bad is not null) {
                throw new InvalidOperationException($"log has {bad.Level}: {bad.Message}");
            }
        }
    }

    /// <summary>
    /// Rows, either as the view model holds them or as the list shows them
    /// (<c>"scope": "visible"</c>). The distinction is not academic: a name
    /// mask filters the view, not <c>Entries</c>, so counting the view model
    /// after a name search asserts nothing at all - "at least a thousand of
    /// them" was true of the unfiltered folder before the search ran.
    /// </summary>
    /// <summary>
    /// Waits for the running operations to end - a copy goes on after the
    /// command that started it returned - up to half a minute.
    /// </summary>
    private async Task WaitOperationsAsync() {
        var tracker = ServiceLocator.Get<OperationTracker>();
        var until = DateTime.UtcNow.AddSeconds(30);
        while (tracker.Snapshot().Count > 0) {
            if (DateTime.UtcNow > until) {
                throw new TimeoutException($"{tracker.Snapshot().Count} operation(s) still running after 30 s");
            }
            await Task.Delay(50);
        }
        await YieldAsync();
    }

    /// <summary>
    /// <c>{"do": "assert-operations", "finished": 1, "failed": 1, "outcome": "Problems"}</c>:
    /// how many finished operations the status bar holds, and the newest's
    /// failed count and outcome.
    /// </summary>
    private async Task AssertOperationsAsync(JsonElement step) {
        await WaitOperationsAsync();
        var finished = ServiceLocator.Get<OperationTracker>().Finished;
        if (step.TryGetProperty("finished", out var count) && count.GetInt32() != finished.Count) {
            throw new InvalidOperationException($"expected {count.GetInt32()} finished operation(s), found {finished.Count}");
        }
        if (finished.Count == 0) {
            if (step.TryGetProperty("failed", out _) || step.TryGetProperty("outcome", out _)) {
                throw new InvalidOperationException("no finished operation to look at");
            }

            return;
        }

        var newest = finished[0];
        if (step.TryGetProperty("failed", out var failed) && failed.GetInt32() != newest.Failed) {
            throw new InvalidOperationException($"the newest operation ({newest.Verb}) has {newest.Failed} failed, expected {failed.GetInt32()}");
        }
        if (step.Str("outcome") is { } outcome && !string.Equals(outcome, newest.Outcome.ToString(), StringComparison.OrdinalIgnoreCase)) {
            throw new InvalidOperationException($"the newest operation ({newest.Verb}) ended {newest.Outcome}, expected {outcome}");
        }
        if (step.TryGetProperty("verified", out var verified) && verified.GetInt32() != newest.Verified) {
            throw new InvalidOperationException($"the newest operation ({newest.Verb}) read back {newest.Verified} item(s), expected {verified.GetInt32()}");
        }
    }

    private void AssertEntries(JsonElement step) {
        bool visible = string.Equals(step.Str("scope"), "visible", StringComparison.OrdinalIgnoreCase);
        var names = visible
            ? ActiveList().Items.OfType<FileSystemEntry>().Select(e => e.Name).ToList()
            : _vm.Entries.Select(e => e.Name).ToList();
        int count = names.Count;
        string what = visible ? "visible rows" : "entries";
        if (step.TryGetProperty("count", out var exact) && exact.GetInt32() != count) {
            throw new InvalidOperationException($"expected {exact.GetInt32()} {what}, found {count}");
        }
        if (step.TryGetProperty("min", out var min) && count < min.GetInt32()) {
            throw new InvalidOperationException($"expected at least {min.GetInt32()} {what}, found {count}");
        }
        if (step.TryGetProperty("max", out var max) && count > max.GetInt32()) {
            throw new InvalidOperationException($"expected at most {max.GetInt32()} {what}, found {count}");
        }
        foreach (string name in step.Strings("contains")) {
            if (!names.Contains(name, StringComparer.OrdinalIgnoreCase)) {
                throw new InvalidOperationException($"entry '{name}' missing in {_vm.CurrentPath}" + (visible ? " (visible rows)" : ""));
            }
        }
        foreach (string name in step.Strings("absent")) {
            if (names.Contains(name, StringComparer.OrdinalIgnoreCase)) {
                throw new InvalidOperationException($"entry '{name}' still present in {_vm.CurrentPath}" + (visible ? " (visible rows)" : ""));
            }
        }
        var selected = step.Strings("selected");
        if (selected.Length > 0) {
            var actual = _vm.SelectedEntries.Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (string name in selected) {
                if (!actual.Contains(name)) {
                    throw new InvalidOperationException($"'{name}' is not selected (selected: {string.Join(", ", actual)})");
                }
            }
        }
        // The stars a row shows (0 for none) and how many sidecars it carries.
        foreach (var (name, expected) in Numbers(step, "ranks")) {
            int shown = Entry(name).Rating?.Rank ?? 0;
            if (shown != expected) {
                throw new InvalidOperationException($"'{name}' shows {shown} stars, expected {expected}");
            }
        }
        foreach (var (name, expected) in Numbers(step, "companions")) {
            int carried = Entry(name).Companions?.Count ?? 0;
            if (carried != expected) {
                throw new InvalidOperationException($"'{name}' carries {carried} companions, expected {expected}");
            }
        }
    }

    /// <summary>
    /// Files on disk, by path with <c>{sandbox}</c>: there, gone, and the stars
    /// a sidecar holds - <c>xmp:Rating</c> in either XMP form, <c>Rank</c> in
    /// a <c>.pp3</c>. What the listing shows is <c>assert-entries</c>; this is
    /// what was written.
    /// </summary>
    private void AssertFiles(JsonElement step) {
        foreach (string path in step.Strings("exist").Select(_context.Expand)) {
            if (!File.Exists(path)) {
                throw new InvalidOperationException($"file missing: {path}");
            }
        }
        foreach (string path in step.Strings("absent").Select(_context.Expand)) {
            if (File.Exists(path)) {
                throw new InvalidOperationException($"file still there: {path}");
            }
        }
        // A file's length, and its time of last change against another's -
        // a copy off a device carries the device's (FILEOPS, "phone and
        // camera").
        foreach (var (raw, expected) in Numbers(step, "sizes")) {
            long length = new FileInfo(_context.Expand(raw)).Length;
            if (length != expected) {
                throw new InvalidOperationException($"{Path.GetFileName(raw)} is {length} bytes, expected {expected}");
            }
        }
        if (step.TryGetProperty("datedAs", out var dated) && dated.ValueKind == JsonValueKind.Object) {
            foreach (var pair in dated.EnumerateObject()) {
                var copy = File.GetLastWriteTimeUtc(_context.Expand(pair.Name));
                var original = File.GetLastWriteTimeUtc(_context.Expand(pair.Value.GetString() ?? ""));
                if ((copy - original).Duration() > TimeSpan.FromSeconds(2)) {
                    throw new InvalidOperationException($"{Path.GetFileName(pair.Name)} is dated {copy:u}, its original {original:u}");
                }
            }
        }
        // Byte for byte against another file - what an undo gives back - and
        // a piece of text a file holds - what an edit wrote.
        if (step.TryGetProperty("sameAs", out var same) && same.ValueKind == JsonValueKind.Object) {
            foreach (var pair in same.EnumerateObject()) {
                string path = _context.Expand(pair.Name);
                string other = _context.Expand(pair.Value.GetString() ?? "");
                if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(File.ReadAllBytes(other))) {
                    throw new InvalidOperationException($"{path} differs from {other}");
                }
            }
        }
        if (step.TryGetProperty("holds", out var holds) && holds.ValueKind == JsonValueKind.Object) {
            foreach (var pair in holds.EnumerateObject()) {
                string path = _context.Expand(pair.Name);
                string text = pair.Value.GetString() ?? "";
                if (!File.ReadAllText(path).Contains(text, StringComparison.Ordinal)) {
                    throw new InvalidOperationException($"{Path.GetFileName(path)} does not hold \"{text}\"");
                }
            }
        }
        foreach (var (raw, expected) in Numbers(step, "ranks")) {
            string path = _context.Expand(raw);
            var match = Regex.Match(File.ReadAllText(path), @"xmp:Rating(?:=""|>)(\d)|^Rank=(\d)", RegexOptions.Multiline);
            int held = match.Success ? int.Parse(match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value) : -1;
            if (held != expected) {
                throw new InvalidOperationException($"{Path.GetFileName(path)} holds {held}, expected {expected}");
            }
        }
    }

    /// <summary>An object of name → number in a step, empty when the step has none.</summary>
    private static IEnumerable<(string Name, int Value)> Numbers(JsonElement step, string key) {
        if (!step.TryGetProperty(key, out var map) || map.ValueKind != JsonValueKind.Object) {
            return Array.Empty<(string, int)>();
        }

        return map.EnumerateObject().Select(p => (p.Name, p.Value.GetInt32())).ToArray();
    }


    /// <summary>
    /// Where the window says it is: the path itself, and the tail of the
    /// breadcrumb strip. The crumbs are asserted separately because they
    /// are computed, not copied - a path inside an archive has to cut into
    /// clickable segments like any other, and a namespace that answered
    /// with a display name would collapse the whole strip into one row.
    /// </summary>
    private void AssertPath(JsonElement step) {
        if (step.Str("is") is { } expected) {
            string actual = _vm.CurrentPath ?? "";
            if (!string.Equals(_context.Expand(expected).TrimEnd('\\', '/'), actual.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) {
                throw new InvalidOperationException($"expected to be at '{expected}', am at '{actual}'");
            }
        }

        var crumbs = step.Strings("crumbs");
        if (crumbs.Length > 0) {
            var labels = _vm.Nav.Breadcrumbs.Select(c => c.Label).ToList();
            var tail = labels.Skip(Math.Max(0, labels.Count - crumbs.Length)).ToList();
            if (!tail.SequenceEqual(crumbs, StringComparer.OrdinalIgnoreCase)) {
                throw new InvalidOperationException(
                    $"breadcrumbs end with [{string.Join(" > ", tail)}], expected [{string.Join(" > ", crumbs)}]");
            }
        }
    }


    // --- The window's model ---------------------------------------------------
    // Events go in the way the views post them, and the state comes out -
    // what used to be checkable only through WPF input the harness cannot
    // make (REDESIGN 4.10, the harness rows). The window is never the active one
    // here, so WindowActivated is posted rather than waited for.

    /// <summary>
    /// A model event from a step: <c>"event"</c> names it, the rest are its
    /// fields - <c>"panel": "bookmark"</c> for the bookmarks, <c>"zone"</c>
    /// and <c>"reason"</c> by their names, paths with <c>{sandbox}</c>.
    /// </summary>
    private WorkspaceEvent EventOf(JsonElement step) {
        string name = step.Require("event");
        long now = WorkspaceController.Now;
        var pane = IsBookmarkPanel(step) ? Pane.Bookmarks : Pane.Drives;

        return name.ToLowerInvariant() switch {
            "windowactivated" => new WindowActivated(now),
            "windowdeactivated" => new WindowDeactivated(),
            "zoneentered" => new ZoneEntered(ZoneNamed(step.Str("zone")), Enum.Parse<ZoneReason>(step.Str("reason") ?? "Programmatic", ignoreCase: true)),
            "caretmoved" => new CaretMoved(pane, _context.Expand(step.Require("path"))),
            "chevrontoggled" => new ChevronToggled(pane, _context.Expand(step.Require("path")), step.Bool("open") ?? true, step.Bool("all") ?? false),
            "rowclicked" => new RowClicked(pane, _context.Expand(step.Require("path")), now),
            "rowactivated" => new RowActivated(pane, now),
            "caretmoverequested" => new CaretMoveRequested(pane, Enum.Parse<PanelKey>(step.Require("key"), ignoreCase: true), step.Int("pageSize", 10), now),
            "panelsrefreshrequested" => new PanelsRefreshRequested(),
            "panehidden" => new PaneHidden(step.Strings("zones").Select(z => Enum.Parse<WindowZone>(z, ignoreCase: true)).ToArray()),
            "dialogopened" => new DialogOpened(),
            "dialogclosed" => new DialogClosed(),
            "viewmodechanged" => new ViewModeChanged(),
            _ => throw new InvalidDataException($"unknown event '{name}'"),
        };
    }

    /// <summary>
    /// One fact of the model against <c>"value"</c> - absent or null for
    /// "none". Paths compare as paths; <c>list.selection</c> compares names,
    /// in any order.
    /// </summary>
    private void AssertState(JsonElement step) {
        string field = step.Require("field");
        string? expected = step.Str("value") is { } value ? _context.Expand(value) : null;
        var state = _vm.Workspace.State;

        if (field.Equals("list.selection", StringComparison.OrdinalIgnoreCase)) {
            var names = state.List.Selection.Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var wanted = step.Strings("names").ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!names.SetEquals(wanted)) {
                throw new InvalidOperationException($"list.selection is [{string.Join(", ", names)}], expected [{string.Join(", ", wanted)}]");
            }

            return;
        }

        (string? actual, bool path) = field.ToLowerInvariant() switch {
            "folder" => (state.Folder.Path, true),
            "keyboard.zone" => (state.Keyboard.Zone?.ToString(), false),
            "keyboard.lastzone" => (state.Keyboard.LastZone.ToString(), false),
            "drives.caret" => (state.Drives.Caret, true),
            "drives.location" => (state.Drives.Location, true),
            "bookmarks.caret" => (state.Bookmarks.Caret, true),
            "bookmarks.location" => (state.Bookmarks.Location, true),
            "list.caret" => (state.List.Caret, true),
            "list.primary" => (state.List.Primary, true),
            "target" => (_vm.Target.Kind.ToString(), false),
            "target.folder" => (_vm.Target.Folder, true),
            _ => throw new InvalidDataException($"unknown state field '{field}'"),
        };
        bool same = path
            ? PanelPaths.Same(actual, expected) || (actual is null && expected is null)
            : string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
        if (!same) {
            throw new InvalidOperationException($"{field} is '{actual ?? "none"}', expected '{expected ?? "none"}'");
        }
    }

    /// <summary>
    /// Where the executor put the keyboard: the zone (<c>"none"</c> for
    /// none) and, with <c>"row"</c>, the row - a name in the list, a path in
    /// a panel. The window is never active here, so the window's own
    /// record of its focus is read when the keyboard device has none.
    /// </summary>
    private void AssertFocus(JsonElement step) {
        var focused = Keyboard.FocusedElement as DependencyObject ?? FocusManager.GetFocusedElement(_window) as DependencyObject;
        string zone = _window.ZoneOf(focused)?.ToString() ?? "none";
        string expected = step.Require("zone");
        if (!string.Equals(zone, expected, StringComparison.OrdinalIgnoreCase)) {
            throw new InvalidOperationException($"the keyboard is in '{zone}', expected '{expected}'");
        }
        if (step.Str("row") is not { } row) {
            return;
        }

        string wanted = _context.Expand(row);
        switch ((focused as FrameworkElement)?.DataContext) {
            case FileSystemEntry entry when string.Equals(entry.Name, wanted, StringComparison.OrdinalIgnoreCase):
            case TreeNodeViewModel line when PanelPaths.Same(line.FullPath, wanted):
                return;
            case var other:
                throw new InvalidOperationException($"the keyboard is on '{Describe(other)}', expected '{row}'");
        }

        static string Describe(object? on) {
            return on switch {
                FileSystemEntry entry => entry.Name,
                TreeNodeViewModel line => line.FullPath,
                _ => "no row",
            };
        }
    }

    /// <summary>
    /// The views pinned to folders, as folders.json has them once the
    /// pending save is written: every folder named in <c>"pinned"</c>, with
    /// its view.
    /// </summary>
    private void AssertFolders(JsonElement step) {
        _vm.FlushState();
        var records = ServiceLocator.Get<IFolderSettingsStore>().Load();
        foreach (var pin in step.GetProperty("pinned").EnumerateObject()) {
            string folder = _context.Expand(pin.Name);
            var record = records.FirstOrDefault(r => PanelPaths.Same(r.Path, folder))
                ?? throw new InvalidOperationException($"folders.json has no record of '{folder}' ({records.Count} records)");
            string view = pin.Value.GetString() ?? "";
            if (!string.Equals(record.View?.ToString(), view, StringComparison.OrdinalIgnoreCase)) {
                throw new InvalidOperationException($"'{folder}' is pinned to {record.View?.ToString() ?? "nothing"}, expected {view}");
            }
        }
    }

    // --- The place of a row on screen ------------------------------------
    // Read off the row's container, not asked of the view: where a row is
    // drawn is what a person sees, and the view's own arithmetic is what
    // these steps check (RowFollowing, 2026-09-28).

    /// <summary>
    /// Scrolls the list on screen so that the row stands <c>"rows"</c> rows
    /// below the top of the view, and remembers where that is.
    /// </summary>
    private async Task PlaceAsync(JsonElement step) {
        var entry = Entry(step.Require("name"));
        var list = ActiveList();
        int index = list.Items.IndexOf(entry);
        int rows = step.Int("rows", 3);
        if (list is DataGrid) {
            // The table scrolls by rows: its offset is the index of the first.
            Viewer(list).ScrollToVerticalOffset(Math.Max(0, index - rows));
        } else {
            var panel = ListVisuals.FindDescendant<VirtualizingWrapPanel>(list)
                ?? throw new InvalidOperationException("the list on screen has no tile panel");
            panel.ShowFromTop(index);
            panel.SetVerticalOffset(panel.VerticalOffset - (rows * panel.CellHeight));
        }

        await WaitIdleAsync(step);
        _place = PlaceOf(Entry(entry.Name))
            ?? throw new InvalidOperationException($"'{entry.Name}' is not on screen after the list was scrolled to it");
        _report.Note($"'{entry.Name}' stands {_place:F0} px from the top of the list ({_vm.ViewMode})");
    }

    /// <summary>
    /// The row is on screen - with <c>"kept": true</c>, where the last
    /// <c>place</c> step left its row, under whatever name and among
    /// whatever rows it is now; <c>"onScreen": false</c> - it is not.
    /// </summary>
    private void AssertPlace(JsonElement step) {
        var entry = Entry(step.Require("name"));
        double? place = PlaceOf(entry);
        if (step.Bool("onScreen") == false) {
            if (place is { } shown) {
                throw new InvalidOperationException($"'{entry.Name}' is on screen, {shown:F0} px from the top of the list");
            }

            return;
        }

        if (place is not { } top) {
            throw new InvalidOperationException(
                $"'{entry.Name}' is not on screen (the first row on it is '{Path.GetFileName(_window.FileList.FirstRowOnScreen())}')");
        }
        if (step.Bool("kept") != true) {
            return;
        }

        double was = _place ?? throw new InvalidDataException("'assert-place' with \"kept\" needs a 'place' step before it");
        if (Math.Abs(top - was) > step.Int("tolerance", 2)) {
            throw new InvalidOperationException($"'{entry.Name}' stands {top:F0} px from the top of the list, the row stood {was:F0}");
        }
    }

    /// <summary>The top of the row's container in the list's viewport, or null when none of it shows.</summary>
    private double? PlaceOf(FileSystemEntry entry) {
        var list = ActiveList();
        if (list.ItemContainerGenerator.ContainerFromItem(entry) is not FrameworkElement row
            || ListVisuals.FindDescendant<ScrollContentPresenter>(list) is not { } viewport
            || !row.IsDescendantOf(viewport)) {
            return null;
        }

        double top = row.TransformToAncestor(viewport).Transform(new Point(0, 0)).Y;

        return top + row.ActualHeight > 0.5 && top < viewport.ActualHeight - 0.5 ? top : null;
    }

    private static ScrollViewer Viewer(ItemsControl list) {
        return ListVisuals.FindDescendant<ScrollViewer>(list)
            ?? throw new InvalidOperationException("the list on screen has no scroll viewer");
    }

    private static WindowZone? ZoneNamed(string? name) {
        return name is null || name.Equals("none", StringComparison.OrdinalIgnoreCase)
            ? null
            : Enum.Parse<WindowZone>(name, ignoreCase: true);
    }


    /// <summary>
    /// The preview pane against the window it lives in. The three numbers
    /// go into the report either way: what this is about is a state.json
    /// written on a monitor and opened on a laptop, where a pane that keeps
    /// its pixel width leaves the file list a sliver.
    /// </summary>
    private void AssertPane(JsonElement step) {
        double window = _window.ActualWidth;
        double pane = _vm.IsPreviewVisible ? _vm.PreviewWidth : 0;
        // The list as it is laid out, not "window minus pane": the folders
        // column takes its share too, and the subtraction passed a list
        // of fifty pixels as one of three hundred and fifty.
        double list = _window.FileList.ActualWidth;
        _report.Note($"window {window:F0} px, preview pane {pane:F0} px, list {list:F0} px");

        int minList = step.Int("minList", 0);
        if (minList > 0 && list < minList) {
            throw new InvalidOperationException(
                $"the file list has {list:F0} px of a {window:F0} px window, less than {minList}");
        }
    }


    /// <summary>
    /// A drop, fed straight into the view model. The drag itself is WPF's
    /// and cannot be driven from here (no input emulation); what lies
    /// under the drop surface can - the routing of archive entries into an
    /// extraction, the confirmations, the progress and the undo step. The
    /// target has to be in the sandbox like everything this file writes.
    /// </summary>
    private void Drop(JsonElement step) {
        EnsureInSandbox("drop");
        var paths = step.Strings("paths").Select(_context.Expand).ToList();
        string target = _context.Expand(step.Require("target"));
        if (!IsInSandbox(target)) {
            throw new InvalidOperationException($"refusing 'drop' outside the sandbox: '{target}'");
        }

        var effect = Enum.Parse<DropEffect>(step.Str("effect") ?? "Copy", ignoreCase: true);
        _vm.HandleDrop(paths, target, effect);
    }


    /// <summary>
    /// <c>{"do": "assert-status", "key": "StatusDeviceReadOnly"}</c>: the
    /// status line says what that string says, in whatever language the run
    /// has - a string with holes is matched by its text before the first one.
    /// What the status line says is not logged, so a refusal that only says
    /// so is checked here.
    /// </summary>
    private void AssertStatus(JsonElement step) {
        string expected = Strings.Get(step.Require("key"));
        int hole = expected.IndexOf('{');
        string actual = _vm.Status ?? "";
        bool matches = hole < 0
            ? string.Equals(actual, expected, StringComparison.Ordinal)
            : actual.Contains(expected[..hole], StringComparison.Ordinal);
        if (!matches) {
            throw new InvalidOperationException($"the status line says '{actual}', expected {step.Require("key")}: '{expected}'");
        }
    }


    // --- The scenarios' phone ------------------------------------------

    /// <summary>
    /// The phone of the scenarios (<see cref="HarnessDevice"/>): <c>plug</c>
    /// with its storage's folder (<c>root</c>, in the sandbox) and
    /// <c>locked</c>; <c>unplug</c>; <c>break</c> - the next read of the file
    /// at <c>path</c> stops after <c>after</c> bytes, the cable pulled;
    /// <c>wait-paused</c> - the running operation stands waiting for the
    /// device (<c>reason</c>, the device's by default). Plugging and
    /// unplugging tell the window the way Windows does: a
    /// <c>WM_DEVICECHANGE</c> for the portable-device interface, through the
    /// window's own hub.
    /// </summary>
    private async Task DeviceAsync(JsonElement step) {
        var device = _device ?? throw new InvalidOperationException("no harness device is registered");
        switch (step.Require("op").ToLowerInvariant()) {
            case "plug": {
                    string root = _context.Expand(step.Require("root"));
                    if (!IsInSandbox(root)) {
                        throw new InvalidOperationException($"the device's storage outside the sandbox: {root}");
                    }
                    Directory.CreateDirectory(root);
                    device.Plug(root, step.Bool("locked") == true);
                    NotifyDevice(arrived: true);
                    await WaitIdleAsync(step);
                    break;
                }
            case "unplug":
                device.Unplug();
                NotifyDevice(arrived: false);
                await WaitIdleAsync(step);
                break;
            case "break":
                device.BreakAfter(_context.Expand(step.Require("path")), step.Int("after", 1 << 20));
                break;
            case "wait-paused":
                await WaitPausedAsync(step.Str("reason") ?? DeviceImportService.PausedUnplugged, step.Int("waitMs", 15_000));
                break;
            default:
                throw new InvalidDataException($"unknown device op '{step.Str("op")}'");
        }
    }

    /// <summary>Some running operation stands waiting for <paramref name="reason"/>, within <paramref name="waitMs"/>.</summary>
    private static async Task WaitPausedAsync(string reason, int waitMs) {
        var tracker = ServiceLocator.Get<OperationTracker>();
        var clock = Stopwatch.StartNew();
        while (!tracker.Snapshot().Any(o => o.PausedReason == reason)) {
            if (clock.ElapsedMilliseconds > waitMs) {
                string running = string.Join(", ", tracker.Snapshot().Select(o => $"{o.Verb} paused={o.PausedReason ?? "-"}"));
                throw new TimeoutException($"no operation waiting for '{reason}' after {waitMs} ms (running: {(running.Length > 0 ? running : "none")})");
            }
            await Task.Delay(50);
        }
    }

    /// <summary>The device came or went, said to the window's hub as Windows says it: DBT_DEVICEARRIVAL / DBT_DEVICEREMOVECOMPLETE with a DEV_BROADCAST_DEVICEINTERFACE.</summary>
    private static void NotifyDevice(bool arrived) {
        if (ServiceLocator.TryGet<VolumeChangeHub>() is not { } hub) {
            return;
        }

        char[] name = (HarnessDevice.InterfacePath + '\0').ToCharArray();
        int size = 28 + name.Length * sizeof(char);
        IntPtr notice = Marshal.AllocHGlobal(size);
        try {
            // dbcc_size, dbcc_devicetype (DBT_DEVTYP_DEVICEINTERFACE), dbcc_reserved, dbcc_classguid, dbcc_name.
            Marshal.WriteInt32(notice, 0, size);
            Marshal.WriteInt32(notice, 4, 5);
            Marshal.WriteInt32(notice, 8, 0);
            Marshal.Copy(new Guid("6ac27878-a6fa-4155-ba85-f98f491d4f33").ToByteArray(), 0, notice + 12, 16);
            Marshal.Copy(name, 0, notice + 28, name.Length);
            hub.HandleMessage(0x0219, arrived ? 0x8000 : 0x8004, notice);
        } finally {
            Marshal.FreeHGlobal(notice);
        }
    }

    /// <summary>The cable pulled under a read: the window hears of it on its own thread, as from Windows.</summary>
    private void OnDeviceWentAway() {
        _window.Dispatcher.BeginInvoke(() => NotifyDevice(arrived: false));
    }


    // --- Sandbox guard, screenshots -----------------------------------

    private void EnsureInSandbox(string command) {
        string current = _vm.CurrentPath ?? "";
        if (!IsInSandbox(current)) {
            throw new InvalidOperationException($"refusing '{command}' outside the sandbox: '{current}'");
        }
    }

    private bool IsInSandbox(string path) {
        if (string.IsNullOrEmpty(path)) {
            return false;
        }
        // A place on the scenarios' phone is the sandbox folder it stands for.
        if (DevicePath.Is(path)) {
            return _device?.DiskPathOf(path) is { } disk && IsInSandbox(disk);
        }

        string root = Path.GetFullPath(_context.SandboxRoot).TrimEnd('\\', '/');
        string full = Path.GetFullPath(path).TrimEnd('\\', '/');

        // The separator matters: a bare prefix would let a delete run in
        // "...\wander-sandbox\formats-old" while the guard believed it was
        // inside "...\wander-sandbox\formats".
        return full.Equals(root, StringComparison.OrdinalIgnoreCase)
            || full.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Why a step is not run on this machine, or null to run it. A step may
    /// name an archive with <c>ifOpensAsFolder</c>: when WinRAR or 7-Zip owns
    /// .rar or .gz, the shell does not open it as a folder and neither does
    /// Wander, which follows the association - the step would fail for the
    /// machine's reason, not the application's. The question goes to the
    /// application rather than the registry, so the day Wander opens such
    /// archives on its own (PLAN, block 6) the steps run again untouched.
    /// </summary>
    private string? NotOpenedAsFolderHere(JsonElement step) {
        if (step.Str("ifOpensAsFolder") is not { } archive) {
            return null;
        }

        string path = _context.Expand(archive);

        return Archives.Of(path) is null
            ? $"{Path.GetFileName(path)} does not open as a folder on this machine (association; see 'Archives open as folders' in the log)"
            : null;
    }

    private string SaveScreenshot(string name) {
        string safe = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        string path = Path.Combine(_context.ScreenshotsDir, $"{++_shots:00}-{safe}.png");
        Screenshot.Save(_window, path);
        _log.Info($"HARNESS screenshot {Path.GetFileName(path)}");

        return path;
    }

    private string? TrySaveScreenshot(string name) {
        try {
            return SaveScreenshot(name);
        } catch (Exception ex) {
            _log.Warn($"HARNESS screenshot failed: {ex.Message}");

            return null;
        }
    }

    private static string Describe(JsonElement step) {
        string verb = step.Str("do") ?? "?";
        string? arg = step.Str("path") ?? step.Str("name") ?? step.Str("mode") ?? step.Str("key") ?? step.Str("text");
        if (arg is null && step.TryGetProperty("names", out var names)) {
            arg = string.Join(",", names.EnumerateArray().Select(n => n.GetString()));
        }

        return arg is null ? verb : $"{verb} {arg}";
    }
}
