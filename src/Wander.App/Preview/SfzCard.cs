using System.Globalization;
using System.IO;
using Wander.App.Resources;
using Wander.Core;
using Wander.Core.FileSystem;
using Wander.Core.Localization;
using Wander.Core.Sfz;

namespace Wander.App.Preview;

/// <summary>A key switch of the instrument as a chip under the keys: its note and label, and whether it is down.</summary>
public sealed record SfzSwitchChip(int Note, string Text, bool IsActive);


/// <summary>One fact in the row under the keys; a missing one is red.</summary>
public sealed record SfzFact(string Text, bool IsMissing = false);


/// <summary>
/// What the pane shows of an SFZ instrument (docs/prototypes/sfz/, variant
/// A): the instrument read with its parts, the keys to draw and the facts
/// under them. Built on a pool thread; nothing here is a DispatcherObject.
/// </summary>
public sealed class SfzCard {
    private HashSet<int>? _switches;


    private SfzCard(string path, SfzInstrument instrument) {
        Path = path;
        Instrument = instrument;
        (Lo, Hi) = SfzKeyboard.Span(instrument);
    }


    public string Path { get; }

    public SfzInstrument Instrument { get; }

    /// <summary>The first and last key the keyboard shows (<see cref="SfzKeyboard.Span"/>).</summary>
    public int Lo { get; }

    public int Hi { get; }

    /// <summary>The facts in a row: range, regions, samples, layers, parts, then the missing files.</summary>
    public IReadOnlyList<SfzFact> Facts { get; private init; } = Array.Empty<SfzFact>();

    /// <summary>The first missing sample, as the file names it from its folder; empty when nothing is.</summary>
    public string MissingLine { get; private init; } = "";

    public bool HasMissing => MissingLine.Length > 0;

    /// <summary>The key switches, counted once (<see cref="SfzKeyboard.SwitchNotes"/>): every key asks while drawing.</summary>
    public IReadOnlySet<int> Switches => _switches ??= SfzKeyboard.SwitchNotes(Instrument).ToHashSet();


    /// <summary>Reads the instrument at <paramref name="path"/> and its parts; null when the file cannot be read. Pool thread.</summary>
    public static SfzCard? Read(string path) {
        byte[] root;
        try {
            root = File.ReadAllBytes(path);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return null;
        }

        var kindOf = ServiceLocator.Get<IVolumeInfoProvider>().KindOf;
        var instrument = SfzInstrument.Read(path, p => ReadPart(p, path, root), File.Exists, p => NetworkPath.IsForeign(p, path, kindOf));
        var facts = new List<SfzFact>();
        if (SfzKeyboard.Range(instrument) is { } range) {
            facts.Add(new SfzFact($"{SfzNotes.KeyName(range.Lo)}\u2013{SfzNotes.KeyName(range.Hi)}"));
        }
        facts.Add(new SfzFact(Count(Strings.MenuCaptionSfzRegions, instrument.Regions.Count)));
        int samples = SfzKeyboard.Samples(instrument);
        if (samples > 0) {
            facts.Add(new SfzFact(Count(Strings.MenuCaptionSfzSamples, samples)));
        }
        int layers = SfzKeyboard.Layers(instrument);
        if (layers > 1) {
            facts.Add(new SfzFact(Count(Strings.MenuCaptionSfzLayers, layers)));
        }
        if (instrument.Includes.Count > 0) {
            facts.Add(new SfzFact(Count(Strings.MenuCaptionSfzParts, instrument.Includes.Count)));
        }

        int missing = instrument.MissingSamples.Count;
        if (missing > 0) {
            facts.Add(new SfzFact(Count(Strings.MenuCaptionSfzMissing, missing), IsMissing: true));
        }
        string folder = System.IO.Path.GetDirectoryName(path) ?? "";

        return new SfzCard(path, instrument) {
            Facts = facts,
            MissingLine = missing == 0 ? "" : string.Format(CultureInfo.CurrentCulture, Strings.PreviewSfzMissingFile, Relative(instrument.MissingSamples[0], folder)),
        };
    }


    /// <summary>The key switches as chips, the one down marked.</summary>
    public IReadOnlyList<SfzSwitchChip> Chips(int? active) {
        var labels = Instrument.Switches.ToDictionary(s => s.Key, s => s.Label);

        return SfzKeyboard.SwitchNotes(Instrument)
            .Select(n => new SfzSwitchChip(n, labels.TryGetValue(n, out string? l) && l.Length > 0 ? $"{SfzNotes.KeyName(n)} {l}" : SfzNotes.KeyName(n), n == active))
            .ToList();
    }


    /// <summary>A sample path as the user would find it: from the instrument's folder when it lies under it.</summary>
    public string Relative(string sample) => Relative(sample, System.IO.Path.GetDirectoryName(Path) ?? "");


    private static string Relative(string sample, string folder) {
        if (folder.Length == 0) {
            return sample;
        }
        string rel = System.IO.Path.GetRelativePath(folder, sample);

        return rel.StartsWith("..", StringComparison.Ordinal) || System.IO.Path.IsPathRooted(rel) ? sample : rel;
    }


    private static string Count(string forms, int count) => Text.PluralForm(forms, count);


    private static SfzFile? ReadPart(string part, string rootPath, byte[] rootBytes) {
        if (SfzPath.SameAs(SfzPath.Norm(part), SfzPath.Norm(rootPath))) {
            return SfzFile.Parse(rootBytes);
        }
        try {
            return File.Exists(part) ? SfzFile.Parse(File.ReadAllBytes(part)) : null;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return null;
        }
    }
}
