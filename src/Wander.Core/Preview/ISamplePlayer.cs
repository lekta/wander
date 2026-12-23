namespace Wander.Core.Preview;

/// <summary>
/// Plays samples of an instrument as notes: a voice per note, transposed by
/// a frequency ratio, faded out on release, up to <see cref="MaxVoices"/> at
/// once - the oldest goes for a new one. Samples are decoded into memory on
/// first use (or <see cref="Preload"/>) and kept up to a budget. Methods
/// may be called from any thread; nothing throws for a file that does not
/// play - it just does not sound.
/// </summary>
public interface ISamplePlayer {
    /// <summary>How many voices sound at once.</summary>
    int MaxVoices { get; }

    /// <summary>Decodes the sample ahead of the first note; false when it cannot be decoded.</summary>
    bool Preload(string path);

    /// <summary>
    /// Starts a voice: <paramref name="ratio"/> - the frequency ratio, 2 an
    /// octave up (<see cref="Sfz.SfzRegion.Ratio"/>); <paramref name="gain"/>
    /// - linear, 0..1. The voice id; 0 when nothing sounds.
    /// </summary>
    int Play(string path, double ratio, double gain);

    /// <summary>Fades the voice out over <paramref name="seconds"/> and frees it.</summary>
    void Release(int voice, double seconds);

    /// <summary>Silences every voice at once.</summary>
    void StopAll();

    /// <summary>Frames the voice has played so far; -1 when it is gone - for checks without listening.</summary>
    long PlayedFrames(int voice);
}
