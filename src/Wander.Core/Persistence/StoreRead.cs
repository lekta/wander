using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;

namespace Wander.Core.Persistence;

/// <summary>How the last read of a data file went (<c>state.json</c>, <c>pins.json</c> and the rest).</summary>
public enum StoreReadOutcome {
    /// <summary>No file: a first start, or a file nobody has written yet.</summary>
    Missing,
    /// <summary>Read and understood.</summary>
    Read,
    /// <summary>There, and not understood: broken JSON, a field of a type this build does not know.</summary>
    Broken,
    /// <summary>There, and could not be opened: held by an antivirus or a backup, denied.</summary>
    Unavailable,
    /// <summary>Written by a newer build than this one (its <c>Version</c>, read apart from the body).</summary>
    Newer,
}

/// <summary>What a store does after a read.</summary>
/// <param name="UseDefaults">Start from the defaults: nothing of the file is in memory.</param>
/// <param name="MayWrite">The store may write the file - until the next read says otherwise.</param>
/// <param name="MoveAsideFirst">Before the first write, the file goes to <c>&lt;name&gt;.bad</c>.</param>
/// <param name="ClosedForSession">No write at all until the session ends, whatever later reads say.</param>
public readonly record struct StoreReadPlan(bool UseDefaults, bool MayWrite, bool MoveAsideFirst, bool ClosedForSession = false);


/// <summary>
/// The one rule every data file's store follows (audit 2026-11-18, P6, V14,
/// L8): a file that did not read is never written over as it is. Every
/// writer does read-modify-write, so a write after a failed read puts the
/// defaults in place of what the file held - templates, window places,
/// bookmarks. A broken file goes aside to <c>.bad</c> first, where it can be
/// looked at; one that could not be opened is left alone; one of a newer
/// shape is the newer build's to write. The stores (Platform,
/// <c>Persistence</c>) carry it out.
/// </summary>
public static class StoreRead {
    /// <summary>Levels of records and lists <see cref="FillHoles"/> goes down; a state file has five.</summary>
    private const int MaxHoleDepth = 16;

    private static readonly ConcurrentDictionary<Type, Slot[]> _slots = new();


    /// <param name="firstRead">
    /// The first read of the file this session. The app builds its model
    /// from that one: when it could not be opened the model holds the
    /// defaults, and a write from it later - once the file opens again -
    /// would put them in place of the bookmarks and the settings. So that
    /// closes writing for the session; a later read that fails closes it
    /// only until a read gets through.
    /// </param>
    public static StoreReadPlan Plan(StoreReadOutcome outcome, bool firstRead) {
        return outcome switch {
            StoreReadOutcome.Missing => new StoreReadPlan(UseDefaults: true, MayWrite: true, MoveAsideFirst: false),
            StoreReadOutcome.Read => new StoreReadPlan(UseDefaults: false, MayWrite: true, MoveAsideFirst: false),
            StoreReadOutcome.Broken => new StoreReadPlan(UseDefaults: true, MayWrite: true, MoveAsideFirst: true),
            StoreReadOutcome.Unavailable => new StoreReadPlan(UseDefaults: true, MayWrite: false, MoveAsideFirst: false, ClosedForSession: firstRead),
            // What of it read is used as it is - only a body that did not
            // read leaves the defaults; either way the newer build writes it.
            StoreReadOutcome.Newer => new StoreReadPlan(UseDefaults: false, MayWrite: false, MoveAsideFirst: false),
            _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null),
        };
    }

    /// <summary>
    /// Mends a file that read and is of another shape: valid JSON with null
    /// where the shape has no room for one (<c>"Settings": null</c>,
    /// <c>"Favorites": [null]</c> - a hand edit, another program). Such a
    /// file read as "read" and was a null reference at the first use, on
    /// every start until somebody deleted it (review 2026-12-28, P1-13).
    /// A property that may not be null takes the value a new record of its
    /// type has - as if the file did not name it; a null in a list of things
    /// that may not be null is dropped. What may be null stays as it is.
    /// </summary>
    /// <param name="value">What the file read into; mended in place.</param>
    /// <returns>How many nulls were mended - zero for a whole file.</returns>
    public static int FillHoles(object value) {
        return Fill(value, depth: 0);
    }


    private static int Fill(object value, int depth) {
        if (depth > MaxHoleDepth || value is string) {
            return 0;
        }

        int filled = 0;
        if (value is IEnumerable items) {
            foreach (object? item in items) {
                if (item is not null) {
                    filled += Fill(item, depth + 1);
                }
            }

            return filled;
        }

        var type = value.GetType();
        if (type.Namespace?.StartsWith("Wander.", StringComparison.Ordinal) != true) {
            return 0;
        }

        object? fresh = null;
        foreach (var slot in _slots.GetOrAdd(type, Slots)) {
            object? held = slot.Property.GetValue(value);
            if (held is null) {
                if (slot.NotNull && type.GetConstructor(Type.EmptyTypes) is not null) {
                    fresh ??= Activator.CreateInstance(type);
                    if (slot.Property.GetValue(fresh) is { } usual) {
                        slot.Property.SetValue(value, usual);
                        filled++;
                    }
                }

                continue;
            }

            if (slot.ItemsNotNull && held is IList { IsReadOnly: false, IsFixedSize: false } list) {
                for (int i = list.Count - 1; i >= 0; i--) {
                    if (list[i] is null) {
                        list.RemoveAt(i);
                        filled++;
                    }
                }
            }
            filled += Fill(held, depth + 1);
        }

        return filled;
    }

    /// <summary>The properties of <paramref name="type"/> that hold a reference and can be set, with what their annotations say of null.</summary>
    private static Slot[] Slots(Type type) {
        var nullability = new NullabilityInfoContext();

        return type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0 && !p.PropertyType.IsValueType)
            .Select(p => {
                var info = nullability.Create(p);

                return new Slot(p, info.WriteState == NullabilityState.NotNull, info.GenericTypeArguments is [{ ReadState: NullabilityState.NotNull }]);
            })
            .ToArray();
    }


    private readonly record struct Slot(PropertyInfo Property, bool NotNull, bool ItemsNotNull);
}
