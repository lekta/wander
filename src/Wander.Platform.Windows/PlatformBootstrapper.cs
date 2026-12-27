using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Wander.Core;
using Wander.Core.Actions;
using Wander.Core.Companions;
using Wander.Core.Diagnostics;
using Wander.Core.FileSystem;
using Wander.Core.Icons;
using Wander.Core.Logging;
using Wander.Core.Operations;
using Wander.Core.Persistence;
using Wander.Core.Preview;
using Wander.Core.Search;
using Wander.Core.Shell;
using Wander.Core.Undo;
using Wander.Platform.Windows.Diagnostics;
using Wander.Platform.Windows.FileSystem;
using Wander.Platform.Windows.Icons;
using Wander.Platform.Windows.Imaging;
using Wander.Platform.Windows.Logging;
using Wander.Platform.Windows.Persistence;
using Wander.Platform.Windows.Power;
using Wander.Platform.Windows.Preview;
using Wander.Platform.Windows.Search;
using Wander.Platform.Windows.Shell;

namespace Wander.Platform.Windows;

public static class PlatformBootstrapper {
    public static void RegisterDefaults() {
        // Logging first so anything below can log during construction if needed.
        var logger = new FileLogger();
        ServiceLocator.Register<ILogger>(logger);
        ServiceLocator.Register<ILogFile>(logger);
        // Through the interface: a $"..." line has its paths masked value by
        // value there (LogMessage), and "(env)" after the data root stays.
        ILogger header = logger;
        header.Info($"=== Wander session start ({DateTime.Now:yyyy-MM-dd HH:mm:ss}) ===");
        header.Info($"Log file: {logger.FilePath}");
        header.Info($"Data root: {AppPaths.DataRoot} ({AppPaths.Source})");
        // Environment header — makes a lone session log self-sufficient for
        // bug reports (CrashReporter bundles this log as-is).
        header.Info(
            $"{BuildInfo.Line}; {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture}); " +
            $"{RuntimeInformation.FrameworkDescription}; culture {CultureInfo.CurrentCulture.Name}/{CultureInfo.CurrentUICulture.Name}; " +
            $"elevated: {IsElevated()}");

        ServiceLocator.Register<IFileSystem>(new SystemIOFileSystem());
        // Who in Wander is working on which path: the file
        // operations below claim what they touch, the thumbnail and search
        // readers claim what they read. Before either of them.
        ServiceLocator.Register<PathClaims>(new PathClaims());
        ServiceLocator.Register<IVolumeInfoProvider>(new WindowsVolumeInfo());
        // Volumes coming and going: the window's message hook feeds the hub
        // (Platform has no WPF), Core listens through the interface.
        var volumes = new VolumeChangeHub(logger);
        ServiceLocator.Register<VolumeChangeHub>(volumes);
        ServiceLocator.Register<IVolumeChanges>(volumes);
        ServiceLocator.Register<IKnownFolders>(new WindowsKnownFolders());
        ServiceLocator.Register<ISystemClipboard>(new WindowsClipboard(logger));
        // The watcher's handle on the open folder is let go of when Windows
        // asks for the volume it is on (E) - the hub hears the asking.
        ServiceLocator.Register<IDirectoryWatcher>(new WindowsDirectoryWatcher(logger, volumes));
        ServiceLocator.Register<IShellLauncher>(new ShellLauncher());
        // Thumbnails get a disk tier next to the logs and state.json
        // (AppPaths.Thumbs). Limits arrive from the settings once the view
        // model is up; until then the cache stays idle.
        var thumbs = new ThumbnailDiskCache(AppPaths.Thumbs, logger);
        ServiceLocator.Register<IIconProvider>(new SystemIconProvider(thumbs));
        // Who owns state.json under this root. The instance the user runs
        // holds the mark; one started with --yield (Rider) only looks for
        // it, and stops writing the moment it is found.
        var owner = new InstanceLock(AppPaths.DataRoot, AppPaths.Yields, logger);
        if (owner.Yields) {
            logger.Info(owner.IsYielding
                ? "Started with --yield: the owning instance is running, state.json will not be written"
                : "Started with --yield: no owning instance yet, state.json is written until one appears");
        }
        ServiceLocator.Register<IAppStateStore>(new JsonAppStateStore(owner, logger));
        ServiceLocator.Register<IFolderSettingsStore>(new JsonFolderSettingsStore(owner, logger));
        ServiceLocator.Register<IModelViews>(new JsonModelViewStore(owner, logger));
        ServiceLocator.Register<IBookmarkTitleStore>(new JsonBookmarkTitleStore(owner, logger));
        ServiceLocator.Register<IPinStore>(new JsonPinStore(owner, logger));
        ServiceLocator.Register<IFileLockInspector>(new RestartManagerLockInspector());
        ServiceLocator.Register<IFileBusyProbe>(new WindowsFileBusyProbe());
        ServiceLocator.Register<IShortcutService>(new ShellShortcutService());
        // Phones and cameras (PLAN Y4): a branch of the shell namespace, and
        // the reader an import copies with. A device coming or going closes
        // what was opened on it - the hub hears both.
        var devices = new DeviceFolders(logger, volumes);
        ServiceLocator.Register<IDeviceContent>(devices);
        ServiceLocator.Register<IShellNamespace>(new WindowsShellNamespace(logger, ServiceLocator.Get<IFileSystem>(), devices));
        ServiceLocator.Register<IShellContextMenu>(new ShellContextMenu(logger));
        ServiceLocator.Register<IShellHandlerRegistry>(new ShellHandlerRegistry(logger));
        ServiceLocator.Register<IImageMetadataReader>(new MetadataExtractorImageReader());
        ServiceLocator.Register<ISharpnessProbe>(new SharpnessProbe());
        ServiceLocator.Register<IExecutableInfoReader>(new WindowsExecutableInfo());
        ServiceLocator.Register<ICodecProbe>(new WindowsCodecProbe());
        ServiceLocator.Register<IWaveformSource>(new WaveformSource());
        // Notes of an .sfz instrument; the engine starts on the first one.
        ServiceLocator.Register<ISamplePlayer>(new XAudio2SamplePlayer(logger));

        // Search inside files. The extractors are tried in this order, and
        // the order is the whole design: the zip-based documents first
        // because Core reads them without leaving the process, the system's
        // own document filters next for the formats nothing else here can
        // open (.doc, .rtf, .pdf where a reader is installed), and
        // "anything that turns out to be text" last, since it is willing to
        // try every file it is offered.
        var searchFs = ServiceLocator.Get<IFileSystem>();
        var searchCache = new ExtractedTextCache();
        ServiceLocator.Register<ExtractedTextCache>(searchCache);
        ServiceLocator.Register<ContentSearchService>(new ContentSearchService(
            searchFs,
            new IContentExtractor[] {
                new ZipDocumentExtractor(searchFs),
                new FilterTextExtractor(logger, ServiceLocator.Get<PathClaims>()),
                new PlainTextExtractor(searchFs),
            },
            searchCache,
            logger,
            Archives.Of));

        // Undo + recycle bin + ops are the single shared instances every
        // caller (VM, drop handlers, future scripting) must reach for.
        ServiceLocator.Register<UndoService>(new UndoService());
        ServiceLocator.Register<OperationTracker>(new OperationTracker(power: new PowerRequestGuard(logger)));
        ServiceLocator.Register<IRecycleBin>(new ShellRecycleBin(logger));
        ServiceLocator.Register<FileOperationService>(new FileOperationService());

        // Custom actions: external programs over the selection, and Wander's
        // own handlers - the picture encoder on WinRT imaging, with the
        // metadata reader that tells it what the source was shot with. The
        // list file goes where the archive scratch copies go.
        ServiceLocator.Register<IProcessRunner>(new WindowsProcessRunner(logger));
        ServiceLocator.Register<IToolLocator>(new WindowsToolLocator());
        // Two files compared: git, found where the actions find their tools.
        ServiceLocator.Register<IDiffTool>(new GitDiffTool(ServiceLocator.Get<IToolLocator>()));
        var builtins = new IBuiltinAction[] {
            new ImageConvertAction(ServiceLocator.Get<IImageMetadataReader>(), logger),
            // Debug only: makes a file genuinely busy on demand.
            new HoldFileAction(),
        };
        ServiceLocator.Register<ExternalActionRunner>(new ExternalActionRunner(
            ServiceLocator.Get<IFileSystem>(), ServiceLocator.Get<IRecycleBin>(),
            ServiceLocator.Get<UndoService>(), ServiceLocator.Get<OperationTracker>(),
            ServiceLocator.Get<IProcessRunner>(), builtins, logger,
            () => AppPaths.Tmp, ServiceLocator.Get<PathClaims>()));

        // Companion ("integrated item") support: the resolver knows which
        // files belong together, the metadata service reads and writes what
        // is inside them.
        ServiceLocator.Register<CompanionResolver>(CompanionResolver.Default);
        ServiceLocator.Register<CompanionMetadataService>(new CompanionMetadataService(
            ServiceLocator.Get<IFileSystem>(), ServiceLocator.Get<UndoService>(), logger,
            ServiceLocator.Get<CompanionResolver>()));
    }


    private static string IsElevated() {
        try {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator) ? "yes" : "no";
        } catch {
            return "unknown";
        }
    }
}
