using Xunit.Sdk;

namespace Wander.Core.Tests.Fakes;

/// <summary>
/// A property checked on many generated inputs: the body gets a seeded
/// <see cref="Random"/> and a size that grows from trial to trial, so the
/// first failure is usually the smallest. Deterministic - the seeds are
/// 1..N, the same on every run - because a check that is red one run in
/// ten is a flaky test, not a finding. The long, different run is
/// <c>check.bat deep</c>: more trials (<c>WANDER_TRIALS</c>) from a start
/// it prints (<c>WANDER_TRIALS_FROM</c>).
/// <para>
/// A failure names its seed and size; <see cref="Replay"/> runs that one
/// case under a debugger, and <c>WANDER_TRIALS_FROM=seed</c> starts a run at it.
/// </para>
/// </summary>
internal static class Trials {
    /// <summary>Trials of an ordinary run: fractions of a second for a cheap body.</summary>
    public const int Default = 200;

    private const int MaxSize = 40;


    public static void Run(Action<Random, int> body, int? trials = null) {
        int count = Scaled(trials ?? Default);
        int from = From();
        for (int i = 0; i < count; i++) {
            int seed = from + i;
            // The size is the seed's own, so a seed alone replays a case:
            // 1..MaxSize over the default run, and round again after it.
            int size = 1 + ((seed - 1) % Default * MaxSize / Default);
            Replay(seed, size, body);
        }
    }

    public static void Replay(int seed, int size, Action<Random, int> body) {
        try {
            body(new Random(seed), size);
        } catch (Exception ex) when (ex is not TrialFailedException) {
            throw new TrialFailedException($"trial seed {seed}, size {size}: {ex.Message}", ex);
        }
    }


    /// <summary>An ordinary run: <paramref name="trials"/>; a deep one: as many times more as it asks.</summary>
    private static int Scaled(int trials) {
        return int.TryParse(Environment.GetEnvironmentVariable("WANDER_TRIALS"), out int deep) && deep > 0
            ? (int)Math.Min(int.MaxValue, (long)trials * deep / Default)
            : trials;
    }

    private static int From() {
        return int.TryParse(Environment.GetEnvironmentVariable("WANDER_TRIALS_FROM"), out int from) && from > 0 ? from : 1;
    }


    public static T Pick<T>(this Random random, IReadOnlyList<T> from) {
        return from[random.Next(from.Count)];
    }

    public static bool Chance(this Random random, double of) {
        return random.NextDouble() < of;
    }
}


internal sealed class TrialFailedException : XunitException {
    public TrialFailedException(string message, Exception inner)
        : base(message, inner) {
    }
}
