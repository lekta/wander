using Wander.Core.FileSystem;

namespace Wander.Core.Tests.Fakes;

/// <summary>
/// Stands in for the OS clipboard: holds one payload, and can be told to
/// fail the way the real one does when another process has it open.
/// <see cref="Content"/> is settable so a test can play "the user copied
/// something in Explorer" without going through <see cref="SetFiles"/>.
/// </summary>
internal sealed class FakeSystemClipboard : ISystemClipboard {
    public List<string> CallLog { get; } = new();

    /// <summary>What the clipboard holds. Null models "holds nothing at all".</summary>
    public ClipboardFiles? Content { get; set; } = ClipboardFiles.Empty;

    /// <summary>When true, every call fails — the busy-clipboard case.</summary>
    public bool Fails { get; set; }

    /// <summary>The object handed to <see cref="SetShellObject"/>, if any.</summary>
    public object? SharedObject { get; private set; }

    /// <summary>What <see cref="GetText"/> reads back - set together with <c>HasText</c> in <see cref="Content"/>.</summary>
    public string? Text { get; set; }

    /// <summary>What <see cref="GetImagePng"/> reads back.</summary>
    public byte[]? ImagePng { get; set; }

    /// <summary>What <see cref="GetFormatNames"/> reads back.</summary>
    public IReadOnlyList<string> FormatNames { get; set; } = Array.Empty<string>();


    public string? LastError { get; private set; }


    public bool SetFiles(IReadOnlyList<string> paths, bool isCut) {
        CallLog.Add($"Set:{(isCut ? "cut" : "copy")}:{string.Join(";", paths)}");
        if (Fails) {
            LastError = "busy";
            return false;
        }

        LastError = null;
        Content = new ClipboardFiles(paths.ToList(), isCut, HasAnything: paths.Count > 0);

        return true;
    }

    /// <summary>
    /// A shell data object went out instead of a file list. The fake keeps
    /// the object itself and models what the real clipboard then reads
    /// back: no paths, and "there are files here that are not on disk".
    /// </summary>
    public bool SetShellObject(object dataObject) {
        CallLog.Add("SetShellObject");
        if (Fails) {
            LastError = "busy";
            return false;
        }

        LastError = null;
        SharedObject = dataObject;
        Content = new ClipboardFiles(Array.Empty<string>(), false, HasUnsupportedFiles: true, HasAnything: true);

        return true;
    }

    /// <summary>Wander's own format: the paths read back, as the real clipboard reads them.</summary>
    public bool SetOwnPaths(IReadOnlyList<string> paths) {
        CallLog.Add($"SetOwn:{string.Join(";", paths)}");
        if (Fails) {
            LastError = "busy";
            return false;
        }

        LastError = null;
        Content = new ClipboardFiles(paths.ToList(), false, HasAnything: true);

        return true;
    }

    /// <summary>A picture with its file: read back as the file (or Wander's own path) and a picture.</summary>
    public bool SetPicture(IReadOnlyList<string> paths, bool onDisk, byte[] png, byte[] dib) {
        CallLog.Add($"SetPicture:{(onDisk ? "disk" : "own")}:{string.Join(";", paths)}");
        if (Fails) {
            LastError = "busy";
            return false;
        }

        LastError = null;
        ImagePng = png;
        Content = new ClipboardFiles(paths.ToList(), false, HasImage: true, HasAnything: true);

        return true;
    }

    public ClipboardFiles? GetFiles() {
        CallLog.Add("Get");
        if (Fails) {
            LastError = "busy";
            return null;
        }

        LastError = null;

        return Content;
    }

    public string? GetText() {
        CallLog.Add("GetText");

        return Fails ? null : Text;
    }

    public byte[]? GetImagePng() {
        CallLog.Add("GetImagePng");

        return Fails ? null : ImagePng;
    }

    public IReadOnlyList<string> GetFormatNames() {
        return FormatNames;
    }

    public void Clear() {
        CallLog.Add("Clear");
        if (Fails) {
            LastError = "busy";
            return;
        }

        LastError = null;
        Content = ClipboardFiles.Empty;
    }
}
