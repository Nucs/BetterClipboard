using System.Runtime.CompilerServices;
using BetterClipboard.Core.Diagnostics;
using Microsoft.UI.Dispatching;

namespace BetterClipboard.App;

/// <summary>
/// The one way the app hands code to WinUI's dispatcher and runs it from the callbacks WinUI does not protect: an exception
/// the code throws is logged and goes no further, where WinUI would end the process without a trace (CLAUDE.md §2.84).
/// <see cref="TryEnqueueGuarded(DispatcherQueue, DispatcherQueueHandler, string, string, int)"/> replaces
/// <c>DispatcherQueue.TryEnqueue</c> everywhere in the app; <see cref="Run"/> wraps the body of every
/// <c>DispatcherQueueTimer.Tick</c>, <c>DispatcherTimer.Tick</c>, <c>AppWindow.Changed</c> and <c>AppWindow.Closing</c>
/// handler.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why every one.</b> Measured with the app's own WinUI (tools/probes/callback_exception_lab): an exception that leaves a
/// queued callback or a timer's tick ends the process with 0xC000027B (a stowed exception in <c>CoreMessagingXP.dll</c>),
/// one that leaves an <c>AppWindow</c> event handler with a CLR fail-fast, and neither reaches
/// <c>Application.UnhandledException</c> or the log. The Microsoft Store counted crashes from 2026-11-25 on, with no stack
/// to tell which code it was, and this is how the app's own code could end it without a trace (CLAUDE.md §2.84). The app
/// has some seventy queued callbacks and some twenty such handlers, most of them reached by a history change, a setting
/// or a key; one unexpected exception in any of them was enough. The rule is kept
/// by a test that reads the sources (<c>CallbackGuardTests</c>): no <c>TryEnqueue</c> call outside this class, and no tick
/// or window handler whose body does not start with <see cref="Run"/>.
/// </para>
/// <para>
/// <b>What the guard does not change.</b> The work runs on the same thread, at the same priority and in the same order as
/// before; only its exception stops at the guard (<see cref="CallbackGuard"/>: logged with the site's method, file and line,
/// in full the first times, then counted). An async lambda's exceptions after its first await were never here: WinUI
/// routes them to <c>Application.UnhandledException</c>, which the app logs and survives.
/// </para>
/// </remarks>
internal static class UiCallbacks
{
    /// <summary>
    /// Queues <paramref name="callback"/> on <paramref name="queue"/> at normal priority, as <c>TryEnqueue</c> does, with
    /// an exception it throws logged instead of ending the process.
    /// </summary>
    /// <param name="queue">The dispatcher queue (the UI thread's, in this app).</param>
    /// <param name="callback">The work to run on the queue's thread.</param>
    /// <param name="member">Filled by the compiler: the calling method, named in a failure's report.</param>
    /// <param name="file">Filled by the compiler: the calling file; only its name is reported.</param>
    /// <param name="line">Filled by the compiler: the calling line.</param>
    /// <returns><see langword="true"/> when the work was queued; <see langword="false"/> when the queue no longer takes
    /// work (it is shutting down), exactly as <c>TryEnqueue</c> answers.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="queue"/> or <paramref name="callback"/> is
    /// <see langword="null"/>.</exception>
    public static bool TryEnqueueGuarded(
        this DispatcherQueue queue,
        DispatcherQueueHandler callback,
        [CallerMemberName] string member = "",
        [CallerFilePath] string file = "",
        [CallerLineNumber] int line = 0)
    {
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentNullException.ThrowIfNull(callback);
        return queue.TryEnqueue(() => Invoke(callback, member, file, line));
    }

    /// <summary>
    /// Queues <paramref name="callback"/> on <paramref name="queue"/> at <paramref name="priority"/>, as <c>TryEnqueue</c>
    /// does, with an exception it throws logged instead of ending the process.
    /// </summary>
    /// <param name="queue">The dispatcher queue (the UI thread's, in this app).</param>
    /// <param name="priority">The priority to queue at (the shortcut's summon runs at high priority, CLAUDE.md §2.27).</param>
    /// <param name="callback">The work to run on the queue's thread.</param>
    /// <param name="member">Filled by the compiler: the calling method, named in a failure's report.</param>
    /// <param name="file">Filled by the compiler: the calling file; only its name is reported.</param>
    /// <param name="line">Filled by the compiler: the calling line.</param>
    /// <returns><see langword="true"/> when the work was queued; <see langword="false"/> when the queue no longer takes
    /// work (it is shutting down), exactly as <c>TryEnqueue</c> answers.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="queue"/> or <paramref name="callback"/> is
    /// <see langword="null"/>.</exception>
    public static bool TryEnqueueGuarded(
        this DispatcherQueue queue,
        DispatcherQueuePriority priority,
        DispatcherQueueHandler callback,
        [CallerMemberName] string member = "",
        [CallerFilePath] string file = "",
        [CallerLineNumber] int line = 0)
    {
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentNullException.ThrowIfNull(callback);
        return queue.TryEnqueue(priority, () => Invoke(callback, member, file, line));
    }

    /// <summary>
    /// Runs the body of a callback WinUI does not protect — a timer's tick, an <c>AppWindow</c> event handler — with an
    /// exception it throws logged instead of ending the process. Written as the handler's whole body
    /// (<c>private void X_Tick(DispatcherQueueTimer sender, object args) =&gt; UiCallbacks.Run(() =&gt; { … });</c>), so
    /// the handler keeps its name for <c>-=</c>.
    /// </summary>
    /// <param name="work">The handler's work.</param>
    /// <param name="member">Filled by the compiler: the handler, named in a failure's report.</param>
    /// <param name="file">Filled by the compiler: the handler's file; only its name is reported.</param>
    /// <param name="line">Filled by the compiler: the handler's line.</param>
    /// <exception cref="ArgumentNullException"><paramref name="work"/> is <see langword="null"/>.</exception>
    public static void Run(
        Action work,
        [CallerMemberName] string member = "",
        [CallerFilePath] string file = "",
        [CallerLineNumber] int line = 0) =>
        CallbackGuard.Shared.Run(work, member, file, line);

    /// <summary>
    /// Reports a failure a callback caught itself because it had something to undo first (the panel's backdrop drops its
    /// half-made acrylic), through the same throttled log as <see cref="Run"/>.
    /// </summary>
    /// <param name="exception">What the callback caught.</param>
    /// <param name="member">Filled by the compiler: the callback, named in the report.</param>
    /// <param name="file">Filled by the compiler: the callback's file; only its name is reported.</param>
    /// <param name="line">Filled by the compiler: the line of this call.</param>
    /// <exception cref="ArgumentNullException"><paramref name="exception"/> is <see langword="null"/>.</exception>
    public static void Report(
        Exception exception,
        [CallerMemberName] string member = "",
        [CallerFilePath] string file = "",
        [CallerLineNumber] int line = 0) =>
        CallbackGuard.Shared.Report(exception, member, file, line);

    /// <summary>Runs a queued callback through the guard, on the queue's thread.</summary>
    /// <param name="callback">The queued work.</param>
    /// <param name="member">The method that queued it.</param>
    /// <param name="file">Its file.</param>
    /// <param name="line">Its line.</param>
    private static void Invoke(DispatcherQueueHandler callback, string member, string file, int line) =>
        CallbackGuard.Shared.Run(() => callback(), member, file, line);
}
