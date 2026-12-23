using System.Diagnostics;
using System.Runtime.InteropServices;
using Wander.Core.Logging;
using Wander.Core.Preview;

namespace Wander.Platform.Windows.Preview;

/// <summary>A decoded sound: interleaved floats, one or two channels.</summary>
internal sealed record SamplePcm(float[] Samples, int Channels, int Rate);


/// <summary>
/// <see cref="ISamplePlayer"/> on XAudio2 (<c>xaudio2_9.dll</c>, Windows 10
/// and later): a source voice per note, the pitch by
/// <c>SetFrequencyRatio</c> - no resampler of our own - and the release by
/// stepping its volume down on a timer, by the clock. Samples decode through Media
/// Foundation into floats held in unmanaged memory (the voices read it in
/// place), up to <see cref="BudgetBytes"/>; past that, samples no voice
/// plays are dropped, oldest first. The engine starts on the first note.
///
/// <para>
/// Called on raw pointers a vtable slot at a time, as
/// <c>MediaFoundationShape</c> is. The voice interfaces are not IUnknown:
/// their slots start at the first method, and a voice is freed by
/// <c>DestroyVoice</c>.
/// </para>
/// </summary>
internal sealed class XAudio2SamplePlayer : ISamplePlayer, IDisposable {
    private const long BudgetBytes = 64L * 1024 * 1024;
    private const float MaxRatio = 16f;
    private const int TickMs = 10;
    private const uint XAUDIO2_END_OF_STREAM = 0x40;
    private const uint XAUDIO2_VOICE_NOSAMPLESPLAYED = 0x100;
    private const int StreamCategoryGameEffects = 6;

    /// <summary>The longest sample decoded: a note, not a track.</summary>
    private static readonly TimeSpan _longest = TimeSpan.FromSeconds(60);

    private readonly ILogger _log;
    private readonly object _lock = new();
    private readonly Dictionary<string, Entry> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Voice> _voices = new();
    private IntPtr _engine;
    private IntPtr _master;
    private bool _failed;
    private long _cached;
    private int _nextId;
    private long _clock;
    private Timer? _timer;


    public XAudio2SamplePlayer(ILogger log) {
        _log = log;
    }


    public int MaxVoices => 8;


    public bool Preload(string path) {
        lock (_lock) {
            return Load(path) is not null;
        }
    }


    public int Play(string path, double ratio, double gain) {
        lock (_lock) {
            if (!Start() || Load(path) is not { } entry) {
                return 0;
            }

            while (_voices.Count >= MaxVoices) {
                Destroy(_voices[0]);
            }

            var format = new WaveFormatEx {
                FormatTag = 3,
                Channels = (ushort)entry.Channels,
                SamplesPerSec = (uint)entry.Rate,
                AvgBytesPerSec = (uint)(entry.Rate * entry.Channels * 4),
                BlockAlign = (ushort)(entry.Channels * 4),
                BitsPerSample = 32,
            };
            var create = Slot<CreateSourceVoiceFn>(_engine, 5);
            if (create(_engine, out IntPtr voice, ref format, 0, MaxRatio, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) < 0) {
                return 0;
            }

            var buffer = new Buffer { Flags = XAUDIO2_END_OF_STREAM, AudioBytes = (uint)entry.Bytes, AudioData = entry.Data };
            float volume = (float)Math.Clamp(gain, 0, 1);
            if (Slot<SubmitFn>(voice, 21)(voice, ref buffer, IntPtr.Zero) < 0) {
                Slot<DestroyFn>(voice, 18)(voice);

                return 0;
            }
            Slot<SetFloatFn>(voice, 26)(voice, (float)Math.Clamp(ratio, 1.0 / 1024, MaxRatio), 0);
            Slot<SetFloatFn>(voice, 12)(voice, volume, 0);
            Slot<StartFn>(voice, 19)(voice, 0, 0);

            entry.LastUsed = ++_clock;
            var v = new Voice(++_nextId, voice, entry) { Volume = volume };
            _voices.Add(v);
            _timer ??= new Timer(_ => Tick(), null, TickMs, TickMs);

            return v.Id;
        }
    }


    public void Release(int voice, double seconds) {
        lock (_lock) {
            if (_voices.Find(v => v.Id == voice) is { } v) {
                v.FadeFrom = v.Volume;
                v.FadeStart = Stopwatch.GetTimestamp();
                v.FadeSeconds = Math.Max(seconds, 0.001);
            }
        }
    }


    public void StopAll() {
        lock (_lock) {
            foreach (var v in _voices.ToList()) {
                Destroy(v);
            }
        }
    }


    public long PlayedFrames(int voice) {
        lock (_lock) {
            if (_voices.Find(v => v.Id == voice) is not { } v) {
                return -1;
            }

            Slot<GetStateFn>(v.Ptr, 25)(v.Ptr, out var state, 0);

            return (long)state.SamplesPlayed;
        }
    }


    public void Dispose() {
        lock (_lock) {
            _timer?.Dispose();
            _timer = null;
            StopAll();
            if (_master != IntPtr.Zero) {
                Slot<DestroyFn>(_master, 18)(_master);
                _master = IntPtr.Zero;
            }
            if (_engine != IntPtr.Zero) {
                Marshal.Release(_engine);
                _engine = IntPtr.Zero;
            }
            foreach (var e in _cache.Values) {
                Marshal.FreeHGlobal(e.Data);
            }
            _cache.Clear();
            _cached = 0;
        }
    }


    // --- Inside the lock ---------------------------------------------------

    private bool Start() {
        if (_engine != IntPtr.Zero || _failed) {
            return !_failed;
        }

        try {
            if (XAudio2Create(out _engine, 0, 0) < 0) {
                throw new COMException("XAudio2Create failed");
            }
            var master = Slot<CreateMasteringVoiceFn>(_engine, 7);
            int hr = master(_engine, out _master, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, StreamCategoryGameEffects);
            if (hr < 0) {
                throw new COMException("CreateMasteringVoice failed", hr);
            }
            _log.Info("Sample player: XAudio2 started");

            return true;
        } catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or COMException) {
            // No audio device, a Windows without XAudio2: notes stay silent.
            _log.Warn($"Sample player: XAudio2 not available ({ex.Message})");
            _failed = true;
            if (_engine != IntPtr.Zero) {
                Marshal.Release(_engine);
                _engine = IntPtr.Zero;
            }

            return false;
        }
    }


    private Entry? Load(string path) {
        if (_cache.TryGetValue(path, out var hit)) {
            hit.LastUsed = ++_clock;

            return hit;
        }

        SamplePcm? pcm;
        try {
            pcm = MediaFoundationShape.ReadPcm(path, _longest, CancellationToken.None);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException) {
            pcm = null;
        }
        if (pcm is null || pcm.Samples.Length == 0) {
            _log.Warn($"Sample player: cannot decode {path}");

            return null;
        }

        long bytes = pcm.Samples.Length * 4L;
        Evict(bytes);
        IntPtr data = Marshal.AllocHGlobal((IntPtr)bytes);
        Marshal.Copy(pcm.Samples, 0, data, pcm.Samples.Length);
        var entry = new Entry(data, bytes, pcm.Channels, pcm.Rate) { LastUsed = ++_clock };
        _cache[path] = entry;
        _cached += bytes;

        return entry;
    }


    /// <summary>Room for <paramref name="bytes"/> more: samples no voice plays go, the least recently used first.</summary>
    private void Evict(long bytes) {
        foreach (var (path, e) in _cache.OrderBy(p => p.Value.LastUsed).ToList()) {
            if (_cached + bytes <= BudgetBytes) {
                break;
            }
            if (_voices.Any(v => v.Entry == e)) {
                continue;
            }

            Marshal.FreeHGlobal(e.Data);
            _cache.Remove(path);
            _cached -= e.Bytes;
        }
    }


    private void Tick() {
        lock (_lock) {
            foreach (var v in _voices.ToList()) {
                Slot<GetStateFn>(v.Ptr, 25)(v.Ptr, out var state, XAUDIO2_VOICE_NOSAMPLESPLAYED);
                if (state.BuffersQueued == 0) {
                    Destroy(v);
                    continue;
                }
                if (v.FadeSeconds > 0) {
                    // By the clock, not by ticks: a timer tick is 15 ms as often as 10.
                    double done = Stopwatch.GetElapsedTime(v.FadeStart).TotalSeconds / v.FadeSeconds;
                    v.Volume = (float)(v.FadeFrom * (1 - done));
                    if (v.Volume <= 0) {
                        Destroy(v);
                    } else {
                        Slot<SetFloatFn>(v.Ptr, 12)(v.Ptr, v.Volume, 0);
                    }
                }
            }
            if (_voices.Count == 0) {
                _timer?.Dispose();
                _timer = null;
            }
        }
    }


    private void Destroy(Voice v) {
        Slot<StartFn>(v.Ptr, 20)(v.Ptr, 0, 0);
        Slot<DestroyFn>(v.Ptr, 18)(v.Ptr);
        _voices.Remove(v);
    }


    private static T Slot<T>(IntPtr instance, int slot) where T : Delegate {
        IntPtr table = Marshal.ReadIntPtr(instance);

        return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(table, slot * IntPtr.Size));
    }


    // --- Types ---------------------------------------------------------------

    private sealed class Entry {
        public Entry(IntPtr data, long bytes, int channels, int rate) {
            Data = data;
            Bytes = bytes;
            Channels = channels;
            Rate = rate;
        }


        public IntPtr Data { get; }

        public long Bytes { get; }

        public int Channels { get; }

        public int Rate { get; }

        public long LastUsed { get; set; }
    }


    private sealed class Voice {
        public Voice(int id, IntPtr ptr, Entry entry) {
            Id = id;
            Ptr = ptr;
            Entry = entry;
        }


        public int Id { get; }

        public IntPtr Ptr { get; }

        public Entry Entry { get; }

        public float Volume { get; set; }

        /// <summary>How long the release lasts; 0 - not releasing.</summary>
        public double FadeSeconds { get; set; }

        public float FadeFrom { get; set; }

        public long FadeStart { get; set; }
    }


    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormatEx {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort Size;
    }


    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Buffer {
        public uint Flags;
        public uint AudioBytes;
        public IntPtr AudioData;
        public uint PlayBegin;
        public uint PlayLength;
        public uint LoopBegin;
        public uint LoopLength;
        public uint LoopCount;
        public IntPtr Context;
    }


    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct VoiceState {
        public IntPtr CurrentBufferContext;
        public uint BuffersQueued;
        public ulong SamplesPlayed;
    }


    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateSourceVoiceFn(
        IntPtr self, out IntPtr voice, ref WaveFormatEx format, uint flags, float maxRatio, IntPtr callback, IntPtr sends, IntPtr effects);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateMasteringVoiceFn(
        IntPtr self, out IntPtr voice, uint channels, uint rate, uint flags, IntPtr device, IntPtr effects, int category);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SubmitFn(IntPtr self, ref Buffer buffer, IntPtr wma);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int StartFn(IntPtr self, uint flags, uint operationSet);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetFloatFn(IntPtr self, float value, uint operationSet);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetStateFn(IntPtr self, out VoiceState state, uint flags);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void DestroyFn(IntPtr self);

    [DllImport("xaudio2_9.dll", ExactSpelling = true)]
    private static extern int XAudio2Create(out IntPtr engine, uint flags, uint processor);
}
