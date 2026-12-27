using Wander.Core.Actions;
using Wander.Core.FileSystem;
using Wander.Core.Folders;
using Wander.Core.Localization;
using Wander.Core.Rename;
using Wander.Core.Shell;

namespace Wander.Core.Menu;

/// <summary>
/// Turns "what was right-clicked" into the list of rows to draw. Pure
/// function of <see cref="ContextMenuTarget"/> + <see cref="ContextMenuSettings"/>
/// + whatever the shell reported, which is the whole point: menu shape is
/// the part that keeps growing rules ("Rename only on a single item",
/// "nothing destructive in the Recycle Bin"), and rules that live in Core
/// are rules that have tests.
///
/// <para>
/// Two shapes, deliberately different rather than one menu with half its
/// rows greyed out:
/// </para>
/// <list type="bullet">
///   <item>Selection — verbs that act on the clicked items.</item>
///   <item>Background — verbs that act on the folder being listed
///   (create, terminal, path) and how it is shown: its view and its order,
///   the "Вид" menu's two blocks (2026-09-28). Refresh and undo are window
///   state, not folder verbs: they live in "Вид" and on hotkeys.</item>
/// </list>
///
/// <para>
/// Vertical order follows frequency, not category. What the user opened the
/// menu *for* — "edit this photo in ...", "extract here", "commit" — is at
/// the top where the cursor already is; Wander's own file operations are
/// the rare half and wait at the bottom inside one "Файл" submenu.
/// </para>
///
/// <para>
/// The header's "Actions" menu is a third shape from the same rules
/// (<see cref="MenuPlace.Header"/>): Wander's own verbs in a fixed order
/// under a caption that says what they are about, and no shell rows. What
/// does not apply is absent, as in the context menu; the one row shown
/// greyed is an action whose tool is missing, with a tooltip saying which,
/// because installing it is something the user can do about it. The two
/// menus stay one catalog - a row hidden in settings is hidden in both.
/// </para>
///
/// <para>
/// The layer above never has to think about dangling separators: every
/// group is emitted with its divider and <see cref="Normalize"/> collapses
/// whatever the hiding rules left behind.
/// </para>
/// </summary>
public static class ContextMenuBuilder {
    public const string CaptionFolderKey = "MenuCaptionFolder";
    public const string CaptionSelectionKey = CountCaption.ItemsKey;

    /// <summary>One item: its name in quotes, as the drop menu and the drag plaque name it.</summary>
    public const string CaptionOneKey = "DragOneItem";

    /// <summary>A panel row's "new folder inside it" - a verb of its own, not the "New" submenu's "Folder" row.</summary>
    public const string NewFolderInsideKey = "MenuCmdNewFolderInside";

    /// <summary>
    /// Verbs whose entries act on the file rather than open it, *despite*
    /// publishing a name. Everything else in that category is caught by
    /// <see cref="PublishesNoVerb"/>, so this list stays short — and only
    /// holds verbs observed on a live system, never guessed ones.
    /// </summary>
    private static readonly HashSet<string> _fileOperationVerbs = new(StringComparer.OrdinalIgnoreCase) {
        "previousversions",
    };


    public static IReadOnlyList<MenuEntry> Build(
        ContextMenuTarget target,
        ContextMenuSettings settings,
        IReadOnlyList<ShellMenuEntry>? shellItems = null) {

        var shell = SplitShell(settings, shellItems);
        var raw = target.Place == MenuPlace.Header
            ? BuildHeader(target)
            : target.IsBackground
                ? BuildBackground(target, shell)
                : BuildSelection(target, shell);

        return Normalize(raw, settings);
    }


    // --- Menu shapes ----------------------------------------------------

    private static List<MenuEntry> BuildSelection(ContextMenuTarget t, ShellGroups shell) {
        if (t.IsDevice) {
            return BuildOnDevice(t);
        }
        if (t.IsArchive) {
            return BuildInsideArchive(t);
        }

        bool fs = t.IsWritable;
        // The shell's own list of apps is richer than anything we could
        // assemble; ours is the fallback for when it isn't offered. Neither
        // applies to a folder, and an empty submenu drops out on its own.
        var openWith = shell.OpenWith.Count > 0
            ? shell.OpenWith
            : t.IsSingle && !t.AnyFolder && fs
                ? new[] { Cmd(MenuCommandId.OpenWith) }
                : Array.Empty<MenuEntry>();

        var items = new List<MenuEntry>();

        // In the bin, restoring is the reason the menu was opened at all, so
        // it goes first and is the default action.
        if (t.IsRecycleBin) {
            items.Add(Cmd(MenuCommandId.RestoreFromRecycleBin, isDefault: true));
            items.Add(MenuEntry.Divider);
        }

        items.Add(Cmd(MenuCommandId.Open, t.IsSingle, isDefault: !t.IsRecycleBin));
        // A flash drive is right-clicked to be taken out (2026-10-19): the
        // shell's own "Извлечь" becomes Wander's, next to "Открыть" - Wander
        // has to let go of the drive before the shell asks for it.
        if (shell.Eject && t.IsSingle) {
            items.Add(Cmd(MenuCommandId.Eject));
        }

        if (openWith.Count > 0) {
            items.Add(Sub(MenuCommandId.OpenSubmenu, openWith));
        }

        // Only meaningful for a folder: a terminal opened "on" a file would
        // silently land in the folder it happens to sit in, which is not
        // what the row says. So it is dropped, not greyed.
        if (t.IsSingle && t.AllFolders && fs) {
            items.Add(Cmd(MenuCommandId.OpenInTerminal));
        }
        // A folder right-clicked in a panel - a bookmark, a drive: the new
        // folder goes inside it (2026-10-22). Ctrl+Shift+N makes one in the
        // open folder, so this row names no key.
        if (t.IsPanelRow && t.IsSingle && t.AllFolders && fs) {
            items.Add(Cmd(MenuCommandId.NewFolder) with { Header = Text.Get(NewFolderInsideKey), Gesture = null });
        }
        // A result was found somewhere below: where, is the next question.
        if (t.IsSingle && (t.IsSearchResult || t.IsPinsPlace)) {
            items.Add(Cmd(MenuCommandId.GoToLocation));
        }
        // Two files, of any kind and from anywhere a search found them: the
        // comparison window decides what it can show. Not in the bin - its
        // rows are backing files under other names.
        if (t.Selection.Count == 2 && !t.AnyFolder && !t.IsRecycleBin) {
            items.Add(Cmd(MenuCommandId.Compare));
        }
        items.Add(MenuEntry.Divider);

        // Third-party verbs sit where the eye lands first: for a photo,
        // "edit in ..." is what the menu was opened for. Wander's own file
        // operations are rarer and wait at the bottom.
        items.AddRange(shell.TopLevel);
        items.Add(MenuEntry.Divider);

        // The user's own actions, right under the third-party ones: the same
        // kind of thing, "do this to these files with that program". Only
        // what applies - a context menu does not explain itself.
        if (fs) {
            items.AddRange(ContextActionRows(t));
            items.Add(MenuEntry.Divider);
        }

        var fileGroup = new List<MenuEntry> {
            Cmd(MenuCommandId.Cut, fs),
            Cmd(MenuCommandId.Copy, fs),
            Cmd(MenuCommandId.Paste, fs && t.CanPaste),
            MenuEntry.Divider,
            Cmd(MenuCommandId.CopyPath),
            Cmd(MenuCommandId.CopyName),
            MenuEntry.Divider,
            Cmd(MenuCommandId.Rename, t.IsSingle && fs),
        };
        // Two or more of one kind: the window. Absent otherwise - on one
        // file F2 renames in place, and a mixed selection is refused
        // (BatchRenameGate) rather than offered greyed.
        if (fs && t.RenameKind is BatchRenameKind.Files or BatchRenameKind.Folders) {
            fileGroup.Add(Cmd(MenuCommandId.BatchRename));
        }
        if (!t.IsPanelRow) {
            fileGroup.Add(Cmd(MenuCommandId.CreateShortcut, fs));
        }
        fileGroup.AddRange(new[] {
            MenuEntry.Divider,
            Cmd(MenuCommandId.Delete, fs || t.IsArchiveFile),
        });
        if (shell.FileOperations.Count > 0) {
            fileGroup.Add(MenuEntry.Divider);
            fileGroup.AddRange(shell.FileOperations);
        }
        items.Add(Sub(MenuCommandId.FileSubmenu, fileGroup));

        // An archive sitting in an ordinary folder: everything above still
        // applies to it as a file, and these are the verbs it has as a
        // container - right beside it, or asking where. The one without a
        // question first (2026-09-25), in every menu that has the pair. The
        // shell's own "Извлечь все..." arrives among the third-party rows
        // above and is left where it is - it is somebody else's verb and it
        // behaves differently.
        if (t.SelectionIsArchive) {
            items.Add(MenuEntry.Divider);
            items.Add(Cmd(MenuCommandId.ExtractHere));
            items.Add(Cmd(MenuCommandId.Extract));
        }

        items.Add(MenuEntry.Divider);
        items.Add(Cmd(MenuCommandId.Properties, t.IsSingle));

        return items;
    }

    /// <summary>
    /// The menu on a row inside an archive. Five verbs, and nothing that
    /// writes into it: the container is read-only by decision, so rename,
    /// delete, cut and paste are not greyed out here - they are simply not
    /// things this place offers. Third-party rows are absent for the same
    /// reason the Recycle Bin has none: the shell is never queried in a
    /// read-only location.
    /// </summary>
    private static List<MenuEntry> BuildInsideArchive(ContextMenuTarget t) {
        var items = new List<MenuEntry> {
            // Open is single-item here for the same reason as everywhere
            // else: it opens the row under the cursor, not a selection.
            Cmd(MenuCommandId.Open, t.IsSingle, isDefault: true),
        };
        // Found by a search somewhere below in the archive: where, as in a folder.
        if (t.IsSingle && t.IsSearchResult) {
            items.Add(Cmd(MenuCommandId.GoToLocation));
        }
        items.AddRange(new[] {
            MenuEntry.Divider,
            Cmd(MenuCommandId.Copy),
            Cmd(MenuCommandId.ExtractHere),
            Cmd(MenuCommandId.Extract),
            Cmd(MenuCommandId.CopyPath),
        });

        return items;
    }

    /// <summary>
    /// The menu on a row on a phone or a camera (PLAN Y4): the archive's
    /// shape - open it, copy it, copy it to a folder picked - and nothing
    /// that writes there; writing to a device is not in this version.
    /// Its path is no path another program could use, so there is no
    /// "copy path" either.
    /// </summary>
    private static List<MenuEntry> BuildOnDevice(ContextMenuTarget t) {
        return new List<MenuEntry> {
            Cmd(MenuCommandId.Open, t.IsSingle, isDefault: true),
            MenuEntry.Divider,
            Cmd(MenuCommandId.Copy),
            Cmd(MenuCommandId.CopyTo),
        };
    }

    private static List<MenuEntry> BuildBackground(ContextMenuTarget t, ShellGroups shell) {
        if (t.IsDevice) {
            // How the folder is shown is all a click on empty space gives here.
            return ShowRows(t);
        }
        if (t.IsArchive) {
            // Nothing is created, opened in a terminal or pasted here; how
            // the folder is shown and its path are what a click on empty
            // space can still give.
            var inside = ShowRows(t);
            inside.Add(MenuEntry.Divider);
            inside.Add(Cmd(MenuCommandId.CopyPath));

            return inside;
        }

        bool fs = t.IsWritable;

        var items = new List<MenuEntry> {
            // One "Создать", not two: Windows contributes its own — folder,
            // shortcut, and every registered file template — and it lands
            // here rather than beside us. Ours leads with the folder row,
            // because that one goes through Wander's undo and its inline
            // rename; the shell's copy of it was dropped in SplitShell.
            Sub(MenuCommandId.NewSubmenu,
                new[] { Cmd(MenuCommandId.NewFolder, fs) }.Concat(shell.New).ToArray()),
            MenuEntry.Divider,
        };
        items.AddRange(ShowRows(t));
        // The bridge from the pins to the operations, which go by the
        // selection only (LISTING, "Pins"): no key of its own, so a row here.
        if (t.HasPins) {
            items.Add(Cmd(MenuCommandId.SelectPinned));
        }
        items.AddRange(new[] {
            MenuEntry.Divider,
            Cmd(MenuCommandId.OpenInTerminal, fs),
            Cmd(MenuCommandId.CopyPath),
            MenuEntry.Divider,
        });

        // Actions for folders act on the folder being listed.
        if (fs) {
            items.AddRange(ContextActionRows(t));
            items.Add(MenuEntry.Divider);
        }

        // No File submenu here, so the folder's own shell verbs stay inline
        // rather than inventing a one-item container for them.
        items.AddRange(shell.TopLevel);
        items.AddRange(shell.FileOperations);

        items.Add(MenuEntry.Divider);
        items.Add(Cmd(MenuCommandId.Properties));

        return items;
    }

    /// <summary>
    /// The header's "Actions". The rows keep their order, and a caption on
    /// top says what they are about; a row that cannot act on this
    /// selection is left out rather than greyed.
    /// </summary>
    private static List<MenuEntry> BuildHeader(ContextMenuTarget t) {
        bool fs = t.IsWritable;
        bool any = t.Selection.Count > 0;

        var items = new List<MenuEntry> { Caption(t), MenuEntry.Divider };
        if (fs && t.RenameKind is BatchRenameKind.Files or BatchRenameKind.Folders) {
            items.Add(Cmd(MenuCommandId.BatchRename));
        }
        items.AddRange(HeaderActionRows(t));
        items.Add(MenuEntry.Divider);

        // The folder verbs the context menu keeps inside "File": up here
        // they are what the menu is for. With nothing selected, the ones
        // about a folder work on the folder on screen.
        if (any && (t.SelectionIsArchive || t.IsArchive)) {
            items.Add(Cmd(MenuCommandId.ExtractHere));
            items.Add(Cmd(MenuCommandId.Extract));
        }
        if (any && t.IsDevice) {
            items.Add(Cmd(MenuCommandId.CopyTo));
        }
        if (fs && any && !t.IsPanelRow) {
            items.Add(Cmd(MenuCommandId.CreateShortcut));
        }
        if (!t.IsDevice) {
            items.Add(Cmd(MenuCommandId.CopyPath));
        }
        if (fs && (!any || (t.IsSingle && t.AllFolders))) {
            items.Add(Cmd(MenuCommandId.OpenInTerminal));
        }

        return items;
    }

    /// <summary>"3 CR3", "4 изображения" (<see cref="CountCaption"/>), the one item's name, or the folder when nothing is selected.</summary>
    private static MenuEntry Caption(ContextMenuTarget t) {
        string header = t.Selection.Count switch {
            0 => Text.Format(CaptionFolderKey, t.FolderPath ?? string.Empty),
            1 => Text.Format(CaptionOneKey, t.Selection[0].Name),
            _ => CountCaption.Of(t.Selection),
        };

        return new MenuEntry { Header = header, IsEnabled = false };
    }


    // --- The folder's view and order ------------------------------------

    /// <summary>
    /// "Вид" and "Сортировка" for the folder the click was in - the "Вид"
    /// menu's two blocks, row for row; what is picked there is pinned to
    /// that folder. The Recycle Bin keeps an order of its own (newest
    /// deletion first), so it has no "Сортировка" to offer.
    /// </summary>
    private static List<MenuEntry> ShowRows(ContextMenuTarget t) {
        var rows = new List<MenuEntry> { Sub(MenuCommandId.ViewSubmenu, ViewRows(t)) };
        if (!t.IsRecycleBin) {
            rows.Add(Sub(MenuCommandId.SortSubmenu, SortRows(t)));
        }

        return rows;
    }

    /// <summary>Why the folder looks the way it does, the four views with their keys, and the pin taken off or made the default.</summary>
    private static List<MenuEntry> ViewRows(ContextMenuTarget t) {
        string reason = t.ViewReason switch {
            ViewReason.Pinned => Text.Get("ViewReasonPinned"),
            ViewReason.Pictures => Text.Get("ViewReasonPictures"),
            _ => Text.Get("ViewReasonDefault"),
        };
        string pin = Text.Get("MenuViewPinHint");

        return new List<MenuEntry> {
            new() { Header = Text.Format("MenuViewThisFolder", reason), IsEnabled = false },
            Choice(MenuCommandId.SetView, ViewMode.Details, Text.Get("MenuViewDetails"), t.View, pin) with { Gesture = "Ctrl+Shift+6" },
            Choice(MenuCommandId.SetView, ViewMode.Tiles, Text.Get("MenuViewTiles"), t.View, pin) with { Gesture = "Ctrl+Shift+7" },
            Choice(MenuCommandId.SetView, ViewMode.LargeIcons, Text.Get("MenuViewLargeIcons"), t.View, pin) with { Gesture = "Ctrl+Shift+2" },
            Choice(MenuCommandId.SetView, ViewMode.Gallery, Text.Get("MenuViewGallery"), t.View, pin) with { Gesture = "Ctrl+Shift+1" },
            MenuEntry.Divider,
            Toggle(MenuCommandId.ViewAuto, t.ViewReason != ViewReason.Pinned, Text.Get("MenuViewAutoHint")),
            Cmd(MenuCommandId.MakeDefaultView) with { Tooltip = Text.Get("MenuViewMakeDefaultHint") },
        };
    }

    /// <summary>
    /// The keys - the one in use flips the direction - direction and folders
    /// first, and the pin taken off or made the default. Any of the first
    /// seven pins the whole order to the folder.
    /// </summary>
    private static List<MenuEntry> SortRows(ContextMenuTarget t) {
        string pin = Text.Get("MenuSortPinHint");
        var key = t.Sort.Key;

        return new List<MenuEntry> {
            Choice(MenuCommandId.SetSortKey, SortKey.Name, Text.Get("MenuSortName"), key, pin),
            Choice(MenuCommandId.SetSortKey, SortKey.ModifiedDate, Text.Get("MenuSortDate"), key, pin),
            Choice(MenuCommandId.SetSortKey, SortKey.Size, Text.Get("MenuSortSize"), key, pin),
            Choice(MenuCommandId.SetSortKey, SortKey.Type, Text.Get("MenuSortType"), key, pin),
            Choice(MenuCommandId.SetSortKey, SortKey.Rating, Text.Get("MenuSortRating"), key, pin),
            MenuEntry.Divider,
            Toggle(MenuCommandId.SortAscending, t.Sort.Ascending, pin),
            Toggle(MenuCommandId.SortFoldersFirst, t.Sort.GroupFoldersFirst, pin),
            MenuEntry.Divider,
            Toggle(MenuCommandId.SortAuto, !t.SortPinned, Text.Get("MenuSortAutoHint")),
            // Without a pin the order on screen already is the default one.
            Cmd(MenuCommandId.MakeDefaultSort, enabled: t.SortPinned) with { Tooltip = Text.Get("MenuSortMakeDefaultHint") },
        };
    }


    // --- Custom actions ------------------------------------------------

    /// <summary>
    /// What a right-click shows of the catalog: the rows that apply, and
    /// nothing else. Loose rows first, then the two submenus; an empty
    /// submenu drops out in <see cref="Normalize"/>.
    /// </summary>
    private static List<MenuEntry> ContextActionRows(ContextMenuTarget t) {
        var rows = t.Actions
            .Where(a => a.Enabled && Shown(a, t) && a.Placement != ActionPlacement.Header)
            .Select(a => (Action: a, State: StateOf(a, t)))
            .Where(r => r.State == ActionState.Applicable)
            .ToList();

        var items = rows.Where(r => !r.Action.InSubmenu)
            .Select(r => ActionRow(r.Action, r.State))
            .ToList();
        foreach (var category in new[] { ActionCategory.Actions, ActionCategory.Convert }) {
            var inside = rows.Where(r => r.Action.InSubmenu && r.Action.Category == category).ToList();
            var submenu = inside.Select(r => ActionRow(r.Action, r.State)).ToList();
            AppendToFolder(submenu, inside);
            AddSubmenu(items, category == ActionCategory.Actions ? MenuCommandId.ActionsSubmenu : MenuCommandId.ConvertSubmenu, submenu);
        }

        return items;
    }

    /// <summary>
    /// The header's view of the catalog: the actions that apply, plus the
    /// ones that would if their tool were installed (greyed, saying which),
    /// and a way to the settings page at the bottom of each submenu. The
    /// user's own submenu is always there, with a placeholder when nothing
    /// in it applies; "Convert" only when some preset does. Nothing is
    /// offered where files cannot be written.
    /// </summary>
    private static List<MenuEntry> HeaderActionRows(ContextMenuTarget t) {
        var rows = t.Actions
            .Where(a => t.IsWritable && a.Enabled && Shown(a, t) && a.Placement != ActionPlacement.ContextMenu)
            .Select(a => (Action: a, State: StateOf(a, t)))
            .Where(r => r.State is ActionState.Applicable or ActionState.ToolMissing)
            .ToList();

        var items = rows.Where(r => !r.Action.InSubmenu)
            .Select(r => ActionRow(r.Action, r.State))
            .ToList();

        var ownRows = rows.Where(r => r.Action.InSubmenu && r.Action.Category == ActionCategory.Actions).ToList();
        var actions = ownRows.Select(r => ActionRow(r.Action, r.State)).ToList();
        if (actions.Count == 0) {
            actions.Add(Cmd(MenuCommandId.NoActions, enabled: false));
        }
        AppendToFolder(actions, ownRows);
        actions.Add(MenuEntry.Divider);
        actions.Add(Cmd(MenuCommandId.ConfigureActions));
        AddSubmenu(items, MenuCommandId.ActionsSubmenu, actions);

        var presetRows = rows.Where(r => r.Action.InSubmenu && r.Action.Category == ActionCategory.Convert).ToList();
        var convert = presetRows.Select(r => ActionRow(r.Action, r.State)).ToList();
        if (convert.Count > 0) {
            AppendToFolder(convert, presetRows);
            convert.Add(MenuEntry.Divider);
            convert.Add(Cmd(MenuCommandId.ConfigureActions));
        }
        AddSubmenu(items, MenuCommandId.ConvertSubmenu, convert);

        return items;
    }

    /// <summary>
    /// "В другую папку ▸" at the end of a submenu: the same actions, for
    /// the ones that declare an output and apply, with the output going to
    /// a folder the user is asked for. An action without a declared output
    /// has nothing to redirect and stays out.
    /// </summary>
    private static void AppendToFolder(List<MenuEntry> submenu, IReadOnlyList<(CustomAction Action, ActionState State)> rows) {
        var redirectable = rows
            .Where(r => r.State == ActionState.Applicable && r.Action.Output.Length > 0)
            .Select(r => ActionRow(r.Action, r.State, toFolder: true))
            .ToList();
        if (redirectable.Count == 0) {
            return;
        }

        submenu.Add(MenuEntry.Divider);
        submenu.Add(Sub(MenuCommandId.ToFolderSubmenu, redirectable));
    }

    /// <summary>
    /// A submenu only when it has rows. <see cref="Normalize"/> drops an
    /// empty header as well; not making one keeps the raw list honest.
    /// </summary>
    private static void AddSubmenu(List<MenuEntry> items, MenuCommandId id, IReadOnlyList<MenuEntry> children) {
        if (children.Count > 0) {
            items.Add(Sub(id, children));
        }
    }

    /// <summary>A debug-only row belongs to the menus only while the debug menu is on.</summary>
    private static bool Shown(CustomAction action, ContextMenuTarget t) {
        return !action.DebugOnly || t.ShowDebug;
    }

    private static ActionState StateOf(CustomAction action, ContextMenuTarget t) {
        return ActionApplicability.For(action, t.Selection, t.FolderPath is not null && t.IsWritable, t.ToolAvailable);
    }

    /// <param name="toFolder">The row that asks for a folder first (<see cref="MenuCommandId.RunActionTo"/>).</param>
    internal static MenuEntry ActionRow(CustomAction action, ActionState state, bool toFolder = false) {
        bool missing = state == ActionState.ToolMissing;

        return new MenuEntry {
            Id = toFolder ? MenuCommandId.RunActionTo : MenuCommandId.RunAction,
            Header = action.DisplayTitle,
            Argument = action.Id,
            IsEnabled = state == ActionState.Applicable,
            Tooltip = missing ? Text.Format(ActionApplicability.ToolMissingKey, action.RequiredTool) : null,
            IconPath = action.Kind == ActionKind.Command && Path.IsPathRooted(action.Program) ? action.Program : null,
        };
    }

    // --- Shell extensions -----------------------------------------------

    /// <summary>
    /// Sorts what the shell reported into three piles, because they belong
    /// in three different places. A drive's "eject" is in none of them: it
    /// is offered as Wander's own row (<see cref="MenuCommandId.Eject"/>).
    ///
    /// <para>
    /// Classification runs on the canonical verb, never on the label: labels
    /// are localised and change with the file name ("Добавить к \"README.7z\""),
    /// verbs do not. Where no verb is published at all, that absence is
    /// itself the signal — see <see cref="PublishesNoVerb"/>.
    /// </para>
    /// </summary>
    private static ShellGroups SplitShell(
        ContextMenuSettings settings,
        IReadOnlyList<ShellMenuEntry>? shellItems) {

        if (!settings.ShellExtensionsEnabled || shellItems is null || shellItems.Count == 0) {
            return ShellGroups.Empty;
        }

        var top = new List<MenuEntry>();
        var fileOps = new List<MenuEntry>();
        IReadOnlyList<MenuEntry> openWith = Array.Empty<MenuEntry>();
        IReadOnlyList<MenuEntry> shellNew = Array.Empty<MenuEntry>();
        bool eject = false;

        foreach (var item in shellItems) {
            if (item.IsSeparator) {
                top.Add(MenuEntry.Divider);
                continue;
            }
            // Blocking is top-level only: the user blocks "7-Zip", not each
            // of the fourteen verbs inside it.
            if (settings.IsBlocked(item.Verb, item.Header)) {
                continue;
            }

            if (!item.HasChildren && string.Equals(item.Verb, "eject", StringComparison.OrdinalIgnoreCase)) {
                eject = true;
                continue;
            }

            // The shell's own "Open with" popup is not shown as a sibling —
            // its contents are poured into Wander's Открыть submenu, which
            // is the whole point of having that submenu.
            if (IsOpenWithPopup(item)) {
                openWith = item.Children.Select(ConvertShellEntry).ToArray();
                continue;
            }

            // Same treatment for the shell's own "Создать": its contents go
            // into Wander's submenu, minus the folder row Wander already has.
            if (IsNewPopup(item)) {
                shellNew = item.Children
                    .Where(child => !IsShellNewFolder(child))
                    .Select(ConvertShellEntry)
                    .ToArray();
                continue;
            }

            var converted = ConvertShellEntry(item);
            if (IsFileOperation(item)) {
                fileOps.Add(converted);
            } else {
                top.Add(converted);
            }
        }

        return new ShellGroups(
            TrimSeparators(top), TrimSeparators(fileOps),
            TrimSeparators(openWith), TrimSeparators(shellNew), eject);
    }

    private static bool IsOpenWithPopup(ShellMenuEntry item) {
        return item.HasChildren && string.Equals(item.Verb, "openas", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The shell's "Создать" popup. It publishes no verb of its own, so it
    /// is recognised by what its children publish: the two fixed rows carry
    /// "NewFolder" / "NewLink" and every template carries its extension.
    /// Those are canonical and untranslated — matching the header text would
    /// have broken on the first non-Russian machine.
    /// </summary>
    private static bool IsNewPopup(ShellMenuEntry item) {
        return item.HasChildren
            && item.Verb.Length == 0
            && item.Children.Any(IsShellNewFolder);
    }

    private static bool IsShellNewFolder(ShellMenuEntry item) {
        return string.Equals(item.Verb, "NewFolder", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// True for entries that act *on* the file rather than open it — those
    /// belong at the bottom, next to Wander's own file verbs.
    /// </summary>
    private static bool IsFileOperation(ShellMenuEntry item) {
        return _fileOperationVerbs.Contains(item.Verb) || PublishesNoVerb(item);
    }

    /// <summary>
    /// Windows' own plumbing publishes no canonical verb: "Отправить" and
    /// "Передать на устройство" are assembled at popup time from a folder
    /// listing and a device scan, and "Проверка с использованием Microsoft
    /// Defender" simply doesn't register one. Handlers that exist to *open*
    /// a file — Notepad++, 7-Zip, TortoiseGit, the Photos editors — always
    /// do. So "publishes nothing we can name" is what separates the two
    /// without matching localised labels.
    ///
    /// <para>
    /// A heuristic, not a contract: a third-party handler that skips verbs
    /// would be filed under file operations too. That costs it a place in
    /// the menu, not correctness — and the user can hide it either way.
    /// </para>
    /// </summary>
    private static bool PublishesNoVerb(ShellMenuEntry item) {
        if (item.HasChildren) {
            return item.Children.All(child => child.IsSeparator || child.Verb.Length == 0);
        }

        return item.Verb.Length == 0;
    }

    private static MenuEntry ConvertShellEntry(ShellMenuEntry item) {
        return new MenuEntry {
            Header = item.Header,
            IsSeparator = item.IsSeparator,
            IsEnabled = item.IsEnabled,
            IconPng = item.IconPng,
            // A submenu header carries no command of its own; only leaves
            // get an invokable id.
            ShellCommand = item.HasChildren ? -1 : item.CommandId,
            Children = item.Children.Select(ConvertShellEntry).ToArray(),
        };
    }


    /// <summary>Shell entries split by where they go in Wander's menu; <paramref name="Eject"/> - the shell offered to eject the drive.</summary>
    private sealed record ShellGroups(
        IReadOnlyList<MenuEntry> TopLevel,
        IReadOnlyList<MenuEntry> FileOperations,
        IReadOnlyList<MenuEntry> OpenWith,
        IReadOnlyList<MenuEntry> New,
        bool Eject) {

        public static readonly ShellGroups Empty = new(
            Array.Empty<MenuEntry>(), Array.Empty<MenuEntry>(),
            Array.Empty<MenuEntry>(), Array.Empty<MenuEntry>(), false);
    }


    // --- Normalisation ---------------------------------------------------

    /// <summary>
    /// Ids that only ever head a submenu. One of them with no rows is not a
    /// leaf to click but an empty submenu, and goes the same way.
    /// </summary>
    private static readonly HashSet<MenuCommandId> _submenuHeaders = new() {
        MenuCommandId.OpenSubmenu,
        MenuCommandId.FileSubmenu,
        MenuCommandId.NewSubmenu,
        MenuCommandId.ActionsSubmenu,
        MenuCommandId.ConvertSubmenu,
        MenuCommandId.ToFolderSubmenu,
        MenuCommandId.ViewSubmenu,
        MenuCommandId.SortSubmenu,
    };


    /// <summary>
    /// Drops what the user hid, drops submenus that are empty - built so,
    /// or left so by the hiding - and collapses the separators the removals
    /// stranded.
    /// </summary>
    internal static IReadOnlyList<MenuEntry> Normalize(IEnumerable<MenuEntry> items, ContextMenuSettings settings) {
        var kept = new List<MenuEntry>();

        foreach (var item in items) {
            if (item.IsSeparator) {
                kept.Add(item);
                continue;
            }
            if (settings.IsHidden(item.Id)) {
                continue;
            }

            if (item.HasChildren || _submenuHeaders.Contains(item.Id)) {
                var children = Normalize(item.Children, settings);
                if (children.Count == 0) {
                    continue;
                }
                kept.Add(item with { Children = children });
                continue;
            }

            kept.Add(item);
        }

        return TrimSeparators(kept);
    }

    private static IReadOnlyList<MenuEntry> TrimSeparators(IReadOnlyList<MenuEntry> items) {
        var result = new List<MenuEntry>(items.Count);
        foreach (var item in items) {
            // Leading and consecutive separators are dropped as we go...
            if (item.IsSeparator && (result.Count == 0 || result[^1].IsSeparator)) {
                continue;
            }
            result.Add(item);
        }
        // ...and a trailing one at the very end.
        if (result.Count > 0 && result[^1].IsSeparator) {
            result.RemoveAt(result.Count - 1);
        }

        return result;
    }


    // --- Row factories ---------------------------------------------------

    private static MenuEntry Cmd(MenuCommandId id, bool enabled = true, bool isDefault = false) {
        return new MenuEntry {
            Id = id,
            Header = ContextMenuCatalog.Title(id),
            Gesture = ContextMenuCatalog.Gesture(id),
            IsEnabled = enabled,
            IsDefault = isDefault,
        };
    }

    internal static MenuEntry Sub(MenuCommandId id, IReadOnlyList<MenuEntry> children) {
        return new MenuEntry {
            Id = id,
            Header = ContextMenuCatalog.Title(id),
            Children = children,
        };
    }

    /// <summary>
    /// One of a set - a view, a sort key: checked when it is the one in use,
    /// and carrying its name as the argument its command gets.
    /// </summary>
    private static MenuEntry Choice<T>(MenuCommandId id, T choice, string header, T current, string tooltip) where T : struct, Enum {
        return new MenuEntry {
            Id = id,
            Header = header,
            Argument = choice.ToString(),
            IsCheckable = true,
            IsChecked = EqualityComparer<T>.Default.Equals(choice, current),
            Tooltip = tooltip,
        };
    }

    /// <summary>A row whose check mark says whether it is on.</summary>
    private static MenuEntry Toggle(MenuCommandId id, bool isChecked, string tooltip) {
        return Cmd(id) with { IsCheckable = true, IsChecked = isChecked, Tooltip = tooltip };
    }
}
