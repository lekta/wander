using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Wander.Core;
using Wander.Core.Logging;
using Wander.Core.Preview;
using Wander.Core.Sfz;

namespace Wander.App.Preview;

/// <summary>
/// The notes of the instrument on screen, played through
/// <see cref="ISamplePlayer"/> on a thread of their own: the player decodes
/// a sample under the same lock its notes take, and a click must not wait
/// out a decode on the UI thread. Notes go before preloads; preloads of an
/// instrument left behind are dropped. One for the process, as the list's
/// play button is: one sound at a time (<see cref="Starting"/>).
/// </summary>
public static class SfzVoices {
    private static readonly BlockingCollection<Action> _notes = new();
    private static readonly ConcurrentQueue<(int Generation, string Path)> _preloads = new();
    private static readonly Dictionary<int, List<(int Voice, double Release)>> _held = new();
    private static readonly SemaphoreSlim _work = new(0);
    private static int _generation;
    private static int _next;
    private static Thread? _thread;


    /// <summary>A note starts: the list's play button and the panes' own players give way.</summary>
    public static event Action? Starting;


    /// <summary>
    /// Sounds <paramref name="regions"/> - one voice each - for
    /// <paramref name="note"/> at <paramref name="gain"/>; the handle
    /// <see cref="NoteOff"/> lets it go with.
    /// </summary>
    public static int NoteOn(IReadOnlyList<SfzRegion> regions, int note, double gain) {
        var playable = regions.Where(r => r.Sample is not null && r.SampleExists).ToList();
        if (playable.Count == 0) {
            // A note with nothing to play silences nobody else.
            return 0;
        }
        Starting?.Invoke();
        int handle = Interlocked.Increment(ref _next);
        Post(player => {
            var voices = new List<(int, double)>();
            foreach (var r in playable) {
                int v = player.Play(r.Sample!, r.Ratio(note), gain);
                if (v != 0) {
                    voices.Add((v, SfzKeyboard.Release(r)));
                }
            }
            _held[handle] = voices;
        });

        return handle;
    }


    /// <summary>The key is let go: each voice of the note fades over its region's release.</summary>
    public static void NoteOff(int handle) {
        Post(player => {
            if (_held.Remove(handle, out var voices)) {
                foreach (var (voice, release) in voices) {
                    player.Release(voice, release);
                }
            }
        });
    }


    /// <summary>Silence now, and forget what was to be preloaded: the file left the pane, the folder changed, the window closes.</summary>
    public static void StopAll() {
        Interlocked.Increment(ref _generation);
        Silence();
    }


    /// <summary>Silence now, the preloads kept: another sound starts - the list's play button, the pane's player.</summary>
    public static void Silence() {
        if (_thread is null) {
            return;
        }
        Post(player => {
            _held.Clear();
            player.StopAll();
        });
    }


    /// <summary>Decodes the instrument's samples ahead of its first notes, behind any note; dropped by the next <see cref="StopAll"/>.</summary>
    public static void Preload(IEnumerable<string> paths) {
        int generation = Volatile.Read(ref _generation);
        foreach (string p in paths) {
            _preloads.Enqueue((generation, p));
        }
        EnsureThread();
        _work.Release();
    }


    private static void Post(Action<ISamplePlayer> act) {
        if (ServiceLocator.TryGet<ISamplePlayer>() is not { } player) {
            return;
        }
        EnsureThread();
        _notes.Add(() => act(player));
        _work.Release();
    }


    private static void EnsureThread() {
        if (_thread is not null) {
            return;
        }
        lock (_notes) {
            if (_thread is not null) {
                return;
            }
            _thread = new Thread(Run) { IsBackground = true, Name = "Wander SFZ voices" };
            _thread.Start();
        }
    }


    /// <summary>A sample that fails in a way the player did not foresee costs its note, not the process: this thread has no one above it.</summary>
    [SuppressMessage("Design", "CA1031", Justification = "The voices' own thread: an exception here would end the process.")]
    private static void Guarded(Action act) {
        try {
            act();
        } catch (Exception ex) {
            Log.Current.Error("SFZ voices: a note or a preload failed", ex);
        }
    }


    private static void Run() {
        while (true) {
            _work.Wait();
            if (_notes.TryTake(out var note)) {
                Guarded(note);
                continue;
            }
            while (_preloads.TryDequeue(out var item)) {
                if (item.Generation != Volatile.Read(ref _generation)) {
                    continue;
                }
                Guarded(() => ServiceLocator.TryGet<ISamplePlayer>()?.Preload(item.Path));
                // One sample at a time: a note posted meanwhile goes next.
                if (_notes.Count > 0) {
                    _work.Release();
                    break;
                }
            }
        }
    }
}
