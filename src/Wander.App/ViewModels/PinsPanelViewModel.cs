using System.Collections.ObjectModel;
using Wander.Core.Pins;

namespace Wander.App.ViewModels;

/// <summary>
/// The "Pins" panel on the left (PLAN, "Pins", step 6): the folders with
/// pins as a tree (<see cref="PinTree"/>), the count of all pins, and
/// whether the user closed it. Up only while there is a pin at all.
/// </summary>
public sealed class PinsPanelViewModel : ObservableObject {
    private int _total;
    private bool _isOn = true;
    private bool _isExpanded = true;

    /// <summary>The tree's lines, changed in place so the panel does not flash.</summary>
    public ObservableCollection<PinTreeNode> Lines { get; } = new();

    /// <summary>Every pin in sight - the count on the panel's title.</summary>
    public int Total {
        get => _total;
        private set {
            if (SetField(ref _total, value)) {
                Raise(nameof(IsShown));
            }
        }
    }

    /// <summary>Not closed by its cross: the "Pins" check in the View menu.</summary>
    public bool IsOn {
        get => _isOn;
        set {
            if (SetField(ref _isOn, value)) {
                Raise(nameof(IsShown));
            }
        }
    }

    public bool IsExpanded {
        get => _isExpanded;
        set => SetField(ref _isExpanded, value);
    }

    /// <summary>On, and there is a pin to show.</summary>
    public bool IsShown => _isOn && _total > 0;


    /// <summary>The book as it is now: only the lines that differ are replaced.</summary>
    public void Show(IReadOnlyList<PinTreeNode> lines) {
        for (int i = 0; i < lines.Count; i++) {
            if (i == Lines.Count) {
                Lines.Add(lines[i]);
            } else if (Lines[i] != lines[i]) {
                Lines[i] = lines[i];
            }
        }
        while (Lines.Count > lines.Count) {
            Lines.RemoveAt(Lines.Count - 1);
        }
        Total = lines.Sum(l => l.Count);
    }
}
