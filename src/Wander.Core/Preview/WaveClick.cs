namespace Wander.Core.Preview;

/// <summary>What a click on a sound's shape asks for.</summary>
public enum WaveAct {
    None,

    /// <summary>Stopped - play from the share.</summary>
    Play,

    /// <summary>Playing - go on from the share, without a pause.</summary>
    Seek,

    /// <summary>Playing - stop (the pane pauses where it is).</summary>
    Stop,
}

/// <summary>
/// A click on a sound's shape (decision 2026-12-10): the left button plays
/// from where it lands, or moves there while it plays; the right button
/// stops what plays and does nothing to a stopped one. The first snap
/// pixels, and the empty width past a short shape, mean the very start -
/// aiming at the first pixel is not a way to say "from the start".
/// </summary>
public static class WaveClick {
    public static (WaveAct Act, double Share) Decide(bool right, bool isPlaying, double x, int columns, double snapPx) {
        if (right) {
            return (isPlaying ? WaveAct.Stop : WaveAct.None, 0);
        }

        double share = StartAt(x, columns, snapPx) / Math.Max(2, columns);

        return (isPlaying ? WaveAct.Seek : WaveAct.Play, share);
    }

    /// <summary>Where a click at <paramref name="x"/> starts, in columns: the start itself near the left edge and past the shape.</summary>
    public static double StartAt(double x, int columns, double snapPx) {
        return x <= snapPx || x > Math.Max(2, columns) ? 0 : x;
    }
}
