using System.Text.RegularExpressions;
using BetterClipboard.Core.Diagnostics;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Tests for the guard that keeps an exception in one of WinUI's unprotected callbacks from ending the app (CLAUDE.md
/// §2.84): <see cref="CallbackGuard"/>'s catching, its per-site throttle and its words, and, read from the App project's
/// sources, that every such callback goes through it — every queued callback through <c>UiCallbacks.TryEnqueueGuarded</c>,
/// every timer tick and <c>AppWindow</c> event handler through <c>UiCallbacks.Run</c>, and the panel backdrop's three
/// overrides through a catch of their own.
/// </summary>
public sealed class CallbackGuardTests
{
    /// <summary>A failure the tests throw; its type is what the summary lines name.</summary>
    private sealed class LabFailure(string message) : Exception(message);

    /// <summary>Collects what a guard writes, in order: the message and whether the exception came with it.</summary>
    private sealed class Sink
    {
        /// <summary>Every report written, in order.</summary>
        public List<(string Message, Exception? Exception)> Lines { get; } = [];

        /// <summary>The writer handed to the guard; thread-safe, for the parallel test.</summary>
        /// <param name="message">The report's text.</param>
        /// <param name="exception">The exception of a full report; <see langword="null"/> for a summary line.</param>
        public void Write(string message, Exception? exception)
        {
            lock (Lines)
            {
                Lines.Add((message, exception));
            }
        }
    }

    /// <summary>Work that finishes is run once, reports nothing, and answers that it finished.</summary>
    [Fact]
    public void Run_WorkThatFinishes_ReportsNothing()
    {
        var sink = new Sink();
        var guard = new CallbackGuard(sink.Write);
        int ran = 0;

        Assert.True(guard.Run(() => ran++, "Tick", @"K:\src\BetterClipboard.App\Panel.cs", 12));

        Assert.Equal(1, ran);
        Assert.Empty(sink.Lines);
        Assert.Equal(0, guard.FailuresAt("Tick", @"K:\src\BetterClipboard.App\Panel.cs", 12));
    }

    /// <summary>
    /// What the work throws stops at the guard: nothing escapes, the guard answers that the work failed, and the report names
    /// the site (method, file name and line) and carries the exception, stack included, for a bug report.
    /// </summary>
    [Fact]
    public void Run_WorkThatThrows_IsCaughtAndReported()
    {
        var sink = new Sink();
        var guard = new CallbackGuard(sink.Write);
        var failure = new LabFailure("lab");

        bool finished = guard.Run(() => throw failure, "OnHotkey", "/_/src/BetterClipboard.App/AppController.cs", 495);

        Assert.False(finished);
        var (message, exception) = Assert.Single(sink.Lines);
        Assert.Same(failure, exception);
        Assert.Contains("OnHotkey (AppController.cs:495)", message, StringComparison.Ordinal);
        Assert.Contains("keeps running", message, StringComparison.Ordinal);
        Assert.Equal(1, guard.FailuresAt("OnHotkey", "/_/src/BetterClipboard.App/AppController.cs", 495));
    }

    /// <summary>
    /// The throttle, per site: the first three failures are written in full (the third says what follows), the next ones
    /// only as one line every hundredth, with the count and the exception's type and without the exception; another site's
    /// first failure is written in full however often the first one failed.
    /// </summary>
    [Fact]
    public void Report_FullThreeTimes_ThenEveryHundredth_PerSite()
    {
        var sink = new Sink();
        var guard = new CallbackGuard(sink.Write);

        for (int i = 1; i <= 250; i++)
        {
            guard.Report(new LabFailure($"failure {i}"), "CaretTimer_Tick", "ClipboardFlyout.SearchCaret.cs", 778);
        }

        Assert.Equal(250, guard.FailuresAt("CaretTimer_Tick", "ClipboardFlyout.SearchCaret.cs", 778));
        Assert.Equal(CallbackGuard.FullReportsPerSite + (250 / CallbackGuard.SummaryEvery), sink.Lines.Count);
        for (int i = 0; i < CallbackGuard.FullReportsPerSite; i++)
        {
            Assert.NotNull(sink.Lines[i].Exception);
            Assert.Equal($"failure {i + 1}", sink.Lines[i].Exception!.Message);
        }

        Assert.Contains($"once every {CallbackGuard.SummaryEvery} times", sink.Lines[2].Message, StringComparison.Ordinal);
        Assert.DoesNotContain("once every", sink.Lines[1].Message, StringComparison.Ordinal);
        Assert.Null(sink.Lines[3].Exception);
        Assert.Contains("has failed 100 times", sink.Lines[3].Message, StringComparison.Ordinal);
        Assert.Contains(typeof(LabFailure).FullName!, sink.Lines[3].Message, StringComparison.Ordinal);
        Assert.Contains("has failed 200 times", sink.Lines[4].Message, StringComparison.Ordinal);

        guard.Report(new LabFailure("elsewhere"), "OnClosing", "ClipboardFlyout.xaml.cs", 775);

        Assert.Equal(6, sink.Lines.Count);
        Assert.Equal("elsewhere", sink.Lines[5].Exception?.Message);
        Assert.Contains("OnClosing (ClipboardFlyout.xaml.cs:775)", sink.Lines[5].Message, StringComparison.Ordinal);
    }

    /// <summary>A writer that throws is ignored: the failure stays caught, and the guard goes on counting.</summary>
    [Fact]
    public void Report_WriterThatThrows_NeverBecomesASecondFailure()
    {
        var guard = new CallbackGuard(FailingWriter);

        bool finished = guard.Run(() => Fail("lab"), "Tick", "Panel.cs", 1);

        Assert.False(finished);
        Assert.Equal(1, guard.FailuresAt("Tick", "Panel.cs", 1));
    }

    /// <summary>
    /// Callbacks may fail on several threads at once: every failure is counted, and the throttle still writes exactly three
    /// full reports and one line per hundred.
    /// </summary>
    [Fact]
    public void Report_FromManyThreads_CountsEveryFailureOnce()
    {
        var sink = new Sink();
        var guard = new CallbackGuard(sink.Write);

        Parallel.For(0, 1_000, i => guard.Run(() => Fail($"failure {i}"), "Changed", "Settings.cs", 7));

        Assert.Equal(1_000, guard.FailuresAt("Changed", "Settings.cs", 7));
        Assert.Equal(CallbackGuard.FullReportsPerSite, sink.Lines.Count(line => line.Exception is not null));
        Assert.Equal(1_000 / CallbackGuard.SummaryEvery, sink.Lines.Count(line => line.Exception is null));
    }

    /// <summary>A site's name: the method, then the file's name and line, whatever the path's separators; blanks left out.</summary>
    /// <param name="member">The method.</param>
    /// <param name="file">The file as the compiler wrote it.</param>
    /// <param name="line">The line.</param>
    /// <param name="expected">The name in the log.</param>
    [Theory]
    [InlineData("StartCore", @"K:\source\BetterClipboard\src\BetterClipboard.App\AppController.cs", 410, "StartCore (AppController.cs:410)")]
    [InlineData("StartCore", "/_/src/BetterClipboard.App/AppController.cs", 410, "StartCore (AppController.cs:410)")]
    [InlineData("StartCore", "AppController.cs", 410, "StartCore (AppController.cs:410)")]
    [InlineData("", "AppController.cs", 410, "a callback (AppController.cs:410)")]
    [InlineData("  ", "AppController.cs", 410, "a callback (AppController.cs:410)")]
    [InlineData("StartCore", "", 410, "StartCore")]
    [InlineData("StartCore", "AppController.cs", 0, "StartCore (AppController.cs)")]
    [InlineData("StartCore", "AppController.cs", -3, "StartCore (AppController.cs)")]
    public void Site_NamesTheMethodFileAndLine(string member, string file, int line, string expected) =>
        Assert.Equal(expected, CallbackGuard.Site(member, file, line));

    /// <summary>Null parts of a site are blanks, never an exception: a report must not fail for want of a name.</summary>
    [Fact]
    public void Site_NullParts_AreBlanks() =>
        Assert.Equal("a callback", CallbackGuard.Site(null, null, 0));

    /// <summary>
    /// The words of each report: the first says that WinUI would have ended the app, the second and third count, the third
    /// says what follows; nothing between the summaries; nothing for a count below one.
    /// </summary>
    [Fact]
    public void Describe_WordsEachReport()
    {
        var failure = new LabFailure("lab");
        const string site = "MemoryTimer_Tick (AppController.Memory.cs:245)";

        Assert.Null(CallbackGuard.Describe(site, 0, failure));
        Assert.Equal(
            "A callback failed in MemoryTimer_Tick (AppController.Memory.cs:245); BetterClipboard caught it and keeps running (WinUI would have ended the app there without a word).",
            CallbackGuard.Describe(site, 1, failure));
        Assert.Equal(
            "A callback failed again in MemoryTimer_Tick (AppController.Memory.cs:245) (2 times); BetterClipboard caught it and keeps running.",
            CallbackGuard.Describe(site, 2, failure));
        Assert.Equal(
            "A callback failed again in MemoryTimer_Tick (AppController.Memory.cs:245) (3 times); BetterClipboard caught it and keeps running. Further failures there are logged once every 100 times.",
            CallbackGuard.Describe(site, 3, failure));
        Assert.Null(CallbackGuard.Describe(site, 4, failure));
        Assert.Null(CallbackGuard.Describe(site, 99, failure));
        Assert.Equal(
            $"A callback in MemoryTimer_Tick (AppController.Memory.cs:245) has failed 1,000 times; BetterClipboard keeps running. The last one: {typeof(LabFailure).FullName}.",
            CallbackGuard.Describe(site, 1_000, failure));
    }

    /// <summary>The guard's arguments are checked: no work, no exception, no writer.</summary>
    [Fact]
    public void Arguments_AreChecked()
    {
        var guard = new CallbackGuard((_, _) => { });

        Assert.Throws<ArgumentNullException>(() => new CallbackGuard(null!));
        Assert.Throws<ArgumentNullException>(() => guard.Run(null!, "Tick", "Panel.cs", 1));
        Assert.Throws<ArgumentNullException>(() => guard.Report(null!, "Tick", "Panel.cs", 1));
        Assert.Throws<ArgumentNullException>(() => CallbackGuard.Describe(null!, 1, new LabFailure("lab")));
        Assert.Throws<ArgumentNullException>(() => CallbackGuard.Describe("site", 1, null!));
    }

    /// <summary>
    /// Every callback the App project queues on WinUI's dispatcher goes through the guard: no <c>TryEnqueue</c> call outside
    /// <c>UiCallbacks.cs</c> (comments skipped). A raw one would end the app without a trace if its work threw.
    /// </summary>
    [Fact]
    public void App_QueuesEveryCallbackThroughTheGuard()
    {
        var raw = new List<string>();
        foreach (var (file, code) in AppSources())
        {
            if (Path.GetFileName(file) == "UiCallbacks.cs")
            {
                continue;
            }

            foreach (Match match in Regex.Matches(code, @"\.TryEnqueue\s*\("))
            {
                raw.Add($"{Path.GetFileName(file)}:{LineOf(code, match.Index)}");
            }
        }

        Assert.True(raw.Count == 0, "TryEnqueue without the guard (use TryEnqueueGuarded): " + string.Join(", ", raw));
    }

    /// <summary>
    /// Every timer tick and <c>AppWindow</c> event handler of the App project runs its body through <c>UiCallbacks.Run</c>:
    /// a lambda subscribed in place starts with it, and a named handler is declared as <c>=&gt; UiCallbacks.Run(</c>. Found
    /// by their subscriptions (<c>.Tick +=</c>, <c>AppWindow.Changed +=</c>, <c>AppWindow.Closing +=</c>,
    /// <c>AppWindow.Destroying +=</c>), so a new handler is checked too; there are twenty-two today, and the floor of twenty
    /// only tells a search that no longer matches the sources.
    /// </summary>
    [Fact]
    public void App_RunsEveryTickAndWindowHandlerThroughTheGuard()
    {
        var sources = AppSources().ToList();
        var unguarded = new List<string>();
        int checkedHandlers = 0;
        var subscription = new Regex(@"(?:\.Tick|[Aa]ppWindow\.(?:Changed|Closing|Destroying))\s*\+=\s*(?<handler>[^;]+?)\s*(?:;|\r?\n)");
        foreach (var (file, code) in sources)
        {
            foreach (Match match in subscription.Matches(code))
            {
                checkedHandlers++;
                string handler = match.Groups["handler"].Value.Trim();
                string where = $"{Path.GetFileName(file)}:{LineOf(code, match.Index)}";
                if (handler.Contains("=>", StringComparison.Ordinal))
                {
                    // A lambda subscribed in place: its body must be the guard's call.
                    string afterArrow = handler[(handler.IndexOf("=>", StringComparison.Ordinal) + 2)..].TrimStart();
                    if (!afterArrow.StartsWith("UiCallbacks.Run(", StringComparison.Ordinal))
                    {
                        unguarded.Add($"{where} (a lambda)");
                    }

                    continue;
                }

                // A named handler: its declaration must be an expression body calling the guard. Looked for in the same file
                // first (two windows each have an OnClosing), then in the class's other partial files.
                var declaration = new Regex(@"\bvoid\s+" + Regex.Escape(handler) + @"\s*\([^)]*\)\s*(?<body>=>\s*UiCallbacks\.Run\(|\{)");
                var found = new[] { (File: file, Code: code) }.Concat(sources)
                    .Select(source => declaration.Match(source.Code))
                    .FirstOrDefault(m => m.Success);
                if (found is null)
                {
                    unguarded.Add($"{where} ({handler}: no declaration found)");
                }
                else if (!found.Groups["body"].Value.StartsWith("=>", StringComparison.Ordinal))
                {
                    unguarded.Add($"{where} ({handler})");
                }
            }
        }

        Assert.True(checkedHandlers >= 20, $"Only {checkedHandlers} tick and window handlers were found: the search no longer matches the sources.");
        Assert.True(unguarded.Count == 0, "Tick or window handlers without UiCallbacks.Run: " + string.Join(", ", unguarded));
    }

    /// <summary>
    /// The panel backdrop's three overrides catch what they throw: WinUI ends the process for an exception that leaves
    /// <c>OnTargetConnected</c>, even after reporting it (CLAUDE.md §2.84), and the other two are guarded the same way.
    /// </summary>
    [Fact]
    public void Backdrop_CatchesInEveryOverride()
    {
        var (file, code) = AppSources().Single(source => Path.GetFileName(source.File) == "AdjustableAcrylicBackdrop.cs");
        foreach (string name in new[] { "OnTargetConnected", "OnTargetDisconnected", "OnDefaultSystemBackdropConfigurationChanged" })
        {
            var match = Regex.Match(code, @"protected override void " + name + @"\(");
            Assert.True(match.Success, $"{name} is not overridden in {Path.GetFileName(file)}");
            int end = code.IndexOf("\n    }", match.Index, StringComparison.Ordinal);
            Assert.True(end > match.Index, $"{name}'s end was not found");
            Assert.Contains("catch (Exception", code[match.Index..end], StringComparison.Ordinal);
        }
    }

    /// <summary>A callback's work that fails, for the guard to catch (the tests' lambdas call it).</summary>
    /// <param name="message">The failure's message.</param>
    /// <exception cref="LabFailure">Always: the failure under test.</exception>
    private static void Fail(string message) => throw new LabFailure(message);

    /// <summary>A log writer that fails, as one on a full disk would.</summary>
    /// <param name="message">The report's message (ignored).</param>
    /// <param name="exception">The report's exception (ignored).</param>
    /// <exception cref="IOException">Always: the writer's own failure, which the guard must drop.</exception>
    private static void FailingWriter(string message, Exception? exception) => throw new IOException("disk full");

    /// <summary>The App project's C# sources with comments blanked out (build output skipped).</summary>
    /// <returns>Each file's path and code.</returns>
    private static IEnumerable<(string File, string Code)> AppSources()
    {
        string app = Path.Combine(RepoRoot(), "src", "BetterClipboard.App");
        return Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories)
            .Where(file => !Path.GetRelativePath(app, file).Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .Select(file => (file, CSharpSourceScanner.StripComments(File.ReadAllText(file))));
    }

    /// <summary>The 1-based line of an offset in a source (comments were blanked, never removed, so lines are the file's).</summary>
    /// <param name="code">The source.</param>
    /// <param name="index">The offset.</param>
    /// <returns>The line.</returns>
    private static int LineOf(string code, int index) => code.AsSpan(0, index).Count('\n') + 1;

    /// <summary>The repository's root: the folder above the test binaries that holds the solution.</summary>
    /// <returns>Its path.</returns>
    /// <exception cref="InvalidOperationException">No folder above the test binaries holds BetterClipboard.sln.</exception>
    private static string RepoRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "BetterClipboard.sln")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException($"BetterClipboard.sln was not found above {AppContext.BaseDirectory}.");
    }
}
