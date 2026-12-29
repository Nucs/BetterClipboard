namespace BetterClipboard.Windows.Tests;

/// <summary>
/// Lets go of a file that a test holds, after a while. For a test whose code waits for that file only so long: what is tested is that
/// it waits, so the file has to come free while it still does.
/// </summary>
internal static class ShortHold
{
    /// <summary>
    /// Closes a file after a time, on a thread of its own.
    /// </summary>
    /// <remarks>
    /// <b>Never from the thread pool.</b> A <c>Task.Run</c> with a <c>Task.Delay</c> in it comes back when the pool gets to it: in a run
    /// of the whole suite 400 ms became more than the second the code under test waits, and the test failed although nothing was wrong
    /// with that code (2026-12-29). With a pool of one thread (<c>DOTNET_ThreadPool_ForceMaxWorkerThreads=1</c>) such a test fails every
    /// time, which is how one is found.
    /// </remarks>
    /// <param name="held">The file; it belongs to the thread from here on.</param>
    /// <param name="time">How long it stays held.</param>
    /// <returns>The running thread. Join it before the test ends, so that the next one finds the file free.</returns>
    public static Thread LetGoAfter(IDisposable held, TimeSpan time)
    {
        var thread = new Thread(() =>
        {
            Thread.Sleep(time);
            held.Dispose();
        }) { IsBackground = true, Name = "BC-TEST lets go of a file" };
        thread.Start();
        return thread;
    }
}
