namespace Wander.Core.Tests.Fakes;

/// <summary>
/// A reader run under the two things a hostile file is after: time and
/// memory (review of 2026-12-28). On a thread of its own, so a reader that
/// never returns is a failed test that says so, not a run that stands
/// still; the thread is a background one and goes with the process.
/// </summary>
internal static class Bounded {
    /// <param name="megabytes">What the reader may allocate, all told - not what it may hold at once.</param>
    /// <returns>What the reader returned; an exception of the reader's is thrown here.</returns>
    public static T Run<T>(Func<T> read, int seconds = 10, int megabytes = 64) {
        T result = default!;
        Exception? failure = null;
        long allocated = 0;
        var worker = new Thread(() => {
            long before = GC.GetAllocatedBytesForCurrentThread();
            try {
                result = read();
            } catch (Exception ex) {
                failure = ex;
            }
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }) { IsBackground = true };
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(seconds)), $"the reader did not come back in {seconds} s");
        if (failure is not null) {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
        Assert.True(allocated <= megabytes * 1024L * 1024, $"the reader allocated {allocated / (1024 * 1024)} MB, over {megabytes}");

        return result;
    }
}
