using System.Text;
using BetterClipboard.Core.Prompts;
using BetterClipboard.Core.Services;
using BetterClipboard.Core.Storage;
using BetterClipboard.Windows.Integrations;
using ZstdSharp;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// Tests for the prompt archive's readers on temp folders shaped like Claude Code's and Codex's (never the user's real
/// ones; BC-TEST prompts only, CLAUDE.md §2.21): the first import, appends found by the watchers and by the poll (a writer
/// that keeps its file open), rewrites and replacements, moves and compression, locks, pause, off and on, restarts.
/// </summary>
public sealed class PromptArchiveTests : IAsyncLifetime
{
    /// <summary>How long a test waits for the reader to store something.</summary>
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(15);

    private readonly string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "BetterClipboard.Tests", Guid.NewGuid().ToString("N"))).FullName;
    private CaptureRules rules = new() { Retention = RetentionPolicy.Unlimited };
    private ClipStore store = null!;
    private ClipHistoryService history = null!;

    /// <summary>A source whose folder does not answer until it is told to.</summary>
    /// <param name="root">The folder.</param>
    private sealed class SlowSource(string root) : AgentPromptSource(root), IDisposable
    {
        /// <summary>Set once somebody waits for the folder.</summary>
        public ManualResetEventSlim Asked { get; } = new();

        /// <summary>Lets the folder answer.</summary>
        public ManualResetEventSlim Answer { get; } = new();

        /// <summary>How many threads wait for the folder right now, and the most that did at once.</summary>
        private int waiting, together;

        /// <summary>The most readers that waited for the folder at the same time.</summary>
        public int Together => Volatile.Read(ref together);

        /// <summary>How many wait for it now.</summary>
        public int Waiting => Volatile.Read(ref waiting);

        /// <inheritdoc />
        public override PromptAgent Agent => PromptAgent.ClaudeCode;

        /// <inheritdoc />
        public override IReadOnlyList<AgentWatch> Watches
        {
            get
            {
                int now = Interlocked.Increment(ref waiting);
                while (now > Volatile.Read(ref together))
                {
                    Interlocked.Exchange(ref together, now);
                }

                Asked.Set();
                Answer.Wait(TimeSpan.FromSeconds(30));
                Interlocked.Decrement(ref waiting);
                return [];
            }
        }

        /// <inheritdoc />
        public override IEnumerable<AgentFile> EnumerateFiles() => [];

        /// <inheritdoc />
        public override AgentFile? Classify(string path) => null;

        /// <inheritdoc />
        public override AgentPrompt? ParseLine(AgentFile file, ReadOnlySpan<byte> line, CodexThread? thread) => null;

        /// <summary>Gives the two events back.</summary>
        public void Dispose()
        {
            Asked.Dispose();
            Answer.Dispose();
        }
    }

    /// <summary>Folder of the fake Claude Code config.</summary>
    private string ClaudeRoot => Path.Combine(root, ".claude");

    /// <summary>Folder of the fake Codex home.</summary>
    private string CodexRoot => Path.Combine(root, ".codex");

    /// <summary>Starts a history service over a temp store.</summary>
    /// <returns>A completed task.</returns>
    public ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(ClaudeRoot);
        Directory.CreateDirectory(CodexRoot);
        store = new ClipStore(Path.Combine(root, "history.db"));
        store.Initialize();
        history = new ClipHistoryService(store, null, () => rules);
        history.Start();
        return ValueTask.CompletedTask;
    }

    /// <summary>Stops the service and deletes the temp folders.</summary>
    /// <returns>A task.</returns>
    public async ValueTask DisposeAsync()
    {
        await history.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(root, recursive: true);
        }
        catch (IOException)
        {
            // A scanner briefly holding a file: the temp folder is cleaned up eventually anyway.
        }
    }

    /// <summary>
    /// Claude Code: the first import reads the whole history (pastes put back from the paste cache), marks the agent imported,
    /// then a prompt appended later is found by the folder watcher alone.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Claude_ImportsThenFollowsAppends()
    {
        Directory.CreateDirectory(Path.Combine(ClaudeRoot, "paste-cache"));
        await File.WriteAllTextAsync(Path.Combine(ClaudeRoot, "paste-cache", "0123456789abcdef.txt"), "BC-TEST pasted\nlines");
        AppendLines(Path.Combine(ClaudeRoot, "history.jsonl"),
            ClaudeLine("BC-TEST first", 1_000, "s-1"),
            ClaudeLine("BC-TEST with [Pasted text #1 +2 lines]", 2_000, "s-1", """{"1":{"id":1,"type":"text","contentHash":"0123456789abcdef"}}"""));

        await using var reader = new AgentPromptsIntegration(history, new ClaudeCodePromptSource(ClaudeRoot));
        await reader.SetEnabledAsync(true);
        await WaitFor(() => store.GetPromptStats(PromptAgent.ClaudeCode).Sends == 2);
        await WaitFor(() => store.GetStateValue(PromptArchiveState.ImportedStateName(PromptAgent.ClaudeCode)) is not null);

        // The mark is stored a moment before the reader's thread says that it is done.
        await WaitFor(() => !reader.IsImporting);
        Assert.Contains(Texts(PromptAgent.ClaudeCode), t => t == "BC-TEST with BC-TEST pasted\nlines");

        // Claude Code opens, appends and closes: the watcher sees it without any poll or catch-up.
        AppendLines(Path.Combine(ClaudeRoot, "history.jsonl"), ClaudeLine("BC-TEST live", 3_000, "s-2"));
        await WaitFor(() => store.GetPromptStats(PromptAgent.ClaudeCode).Sends == 3);

        // The store shows the prompt before the reader's thread has counted it: the reader counts once IngestPromptsAsync
        // has returned (CLAUDE.md section 4, "Read a counter only after waiting for it"). So wait for the count instead of
        // reading it at once; the v0.2.14 release run's first attempt read 2 here on a busy runner. TrackedFiles is written
        // before the count on the same thread, so it is current once the count is.
        await WaitFor(() => reader.AddedThisSession == 3);
        Assert.Equal(1, reader.TrackedFiles);
    }

    /// <summary>
    /// One line nobody can read never stands in the way of the prompts after it: half an emoji (the finding: the archive
    /// stopped there for good, and read the file again and again), a time of another shape, a torn line, and a parser that
    /// fails for a reason nobody thought of.
    /// </summary>
    /// <param name="failing">Whether the parser itself throws for one line.</param>
    /// <returns>A task.</returns>
    /// <exception cref="TimeoutException">A prompt after the unreadable line did not arrive.</exception>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Claude_AnUnreadableLine_StopsNothing(bool failing)
    {
        var path = Path.Combine(ClaudeRoot, "history.jsonl");
        AppendLines(path,
            ClaudeLine("BC-TEST before", 1_000, "s-1"),
            ClaudeLine(@"BC-TEST cut \ud83d", 2_000, "s-1"),
            """{"display":"BC-TEST no time","timestamp":"yesterday","sessionId":"s-1"}""",
            """{"display":"BC-TEST torn""",
            ClaudeLine("BC-TEST fails", 3_000, "s-1"),
            ClaudeLine("BC-TEST after", 4_000, "s-1"));
        await using var reader = new AgentPromptsIntegration(history, failing ? new FailingSource(ClaudeRoot) : new ClaudeCodePromptSource(ClaudeRoot));
        await reader.SetEnabledAsync(true);
        await WaitFor(() => Texts(PromptAgent.ClaudeCode).Contains("BC-TEST after"));
        Assert.Equal(
            failing ? ["BC-TEST after", "BC-TEST before", "BC-TEST cut \uFFFD"] : ["BC-TEST after", "BC-TEST before", "BC-TEST cut \uFFFD", "BC-TEST fails"],
            Texts(PromptAgent.ClaudeCode).Order(StringComparer.Ordinal));

        // The file counts as read: the next prompt is appended to it, not read from its start again.
        AppendLines(path, ClaudeLine("BC-TEST live", 5_000, "s-1"));
        await WaitFor(() => Texts(PromptAgent.ClaudeCode).Contains("BC-TEST live"));
        Assert.Equal(0, Assert.Single(store.GetPromptFiles(PromptAgent.ClaudeCode)).Checkpoint.Rewrites);
    }

    /// <summary>
    /// Codex's sessions folder is deleted and made again (a reset, a restored backup): the prompt of the next session, which
    /// is a new file, is stored within seconds. It used to wait for the look at every file, up to five minutes later: the
    /// poll in between only knows files that were there before.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Codex_SessionsFolderMadeAnew_IsFollowed()
    {
        var sessions = Path.Combine(CodexRoot, "sessions");
        var day = Path.Combine(sessions, "2026", "09", "30");
        Directory.CreateDirectory(day);
        var at = new DateTimeOffset(2026, 9, 30, 7, 0, 0, TimeSpan.Zero);
        const string first = "01a0f082-0630-7d50-a1b2-c3d4e5f6a7b8", second = "01a0f082-0630-7d50-a1b2-c3d4e5f6a7b9";
        AppendLines(Path.Combine(day, RolloutName(first)), Meta(first, "\"vscode\"", "user", at), UserMessage("item-1", "BC-TEST before", at.AddSeconds(5)));
        await using var reader = new AgentPromptsIntegration(history, new CodexPromptSource(CodexRoot));
        await reader.SetEnabledAsync(true);
        await WaitFor(() => store.GetPromptStats(PromptAgent.Codex).Sends == 1);

        ShareXScreenshotWatcherTests.DeleteFolder(sessions);
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Directory.CreateDirectory(day);
        AppendLines(Path.Combine(day, RolloutName(second)), Meta(second, "\"vscode\"", "user", at), UserMessage("item-2", "BC-TEST after", at.AddSeconds(9)));
        await WaitFor(() => store.GetPromptStats(PromptAgent.Codex).Sends == 2);
    }

    /// <summary>
    /// The agent's whole folder goes and comes back, sessions and all, one step after the other (a reset, a profile that is
    /// restored): the prompt of the next session is stored within seconds, whichever of the folders comes first.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Codex_WholeFolderMadeAnew_IsFollowed()
    {
        var day = Path.Combine(CodexRoot, "sessions", "2026", "09", "30");
        Directory.CreateDirectory(day);
        var at = new DateTimeOffset(2026, 9, 30, 7, 0, 0, TimeSpan.Zero);
        const string first = "01a0f082-0630-7d50-a1b2-c3d4e5f6a7b8", second = "01a0f082-0630-7d50-a1b2-c3d4e5f6a7b9";
        AppendLines(Path.Combine(day, RolloutName(first)), Meta(first, "\"vscode\"", "user", at), UserMessage("item-1", "BC-TEST before", at.AddSeconds(5)));
        await using var reader = new AgentPromptsIntegration(history, new CodexPromptSource(CodexRoot));
        await reader.SetEnabledAsync(true);
        await WaitFor(() => store.GetPromptStats(PromptAgent.Codex).Sends == 1);

        ShareXScreenshotWatcherTests.DeleteFolder(CodexRoot);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Directory.CreateDirectory(CodexRoot);
        await Task.Delay(500, TestContext.Current.CancellationToken);
        Directory.CreateDirectory(day);
        AppendLines(Path.Combine(day, RolloutName(second)), Meta(second, "\"vscode\"", "user", at), UserMessage("item-2", "BC-TEST after", at.AddSeconds(9)));
        await WaitFor(() => store.GetPromptStats(PromptAgent.Codex).Sends == 2);
    }

    /// <summary>
    /// The agent's folder is on a drive that takes its time (a network folder that is away): neither turning the reading on
    /// nor opening the tab waits for it. Both ran into the lock that was held meanwhile, on the window's own thread.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ASlowFolder_HoldsUpNobody()
    {
        using var source = new SlowSource(ClaudeRoot);
        var reader = new AgentPromptsIntegration(history, source);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var asked = Task.Run(async () =>
        {
            await reader.SetEnabledAsync(true);
            Assert.True(source.Asked.Wait(Deadline));
            await reader.CatchUpAsync(TimeSpan.FromMilliseconds(100));
            reader.RequestReconcile();
        }, TestContext.Current.CancellationToken);
        await Task.WhenAny(asked, Task.Delay(5_000, TestContext.Current.CancellationToken));
        var took = clock.Elapsed;
        source.Answer.Set();
        await asked;
        await reader.DisposeAsync();
        Assert.InRange(took, TimeSpan.Zero, TimeSpan.FromSeconds(4));
    }

    /// <summary>
    /// BetterClipboard is closed while the reader waits for that drive: the exit goes on after a moment, because the history
    /// has to store its last copies within the same few seconds. The reader ends by itself once the drive answers.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ASlowFolder_HoldsUpNoExit()
    {
        using var source = new SlowSource(ClaudeRoot);
        var reader = new AgentPromptsIntegration(history, source);
        await reader.SetEnabledAsync(true);
        Assert.True(source.Asked.Wait(Deadline, TestContext.Current.CancellationToken));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await reader.DisposeAsync();
        Assert.InRange(clock.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(5));
        Assert.Equal(1, source.Waiting);
        source.Answer.Set();
        await WaitFor(() => source.Waiting == 0);
    }

    /// <summary>
    /// The reading is turned off and on again while the drive does not answer: the new reader waits for the old one to end.
    /// Both work on the same notes about the agent's files, so there must never be two.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ASlowFolder_OffAndOnAgain_NeverHasTwoReaders()
    {
        using var source = new SlowSource(ClaudeRoot);
        await using var reader = new AgentPromptsIntegration(history, source) { StopPatience = TimeSpan.FromMilliseconds(200) };
        for (int round = 0; round < 3; round++)
        {
            await reader.SetEnabledAsync(true);
            Assert.True(source.Asked.Wait(Deadline, TestContext.Current.CancellationToken));
            await Task.Delay(700, TestContext.Current.CancellationToken);
            await reader.SetEnabledAsync(false);
            Assert.False(reader.IsRunning);
        }

        await reader.SetEnabledAsync(true);
        await Task.Delay(700, TestContext.Current.CancellationToken);
        source.Answer.Set();

        // And the last one reads: its first pass comes to its end.
        await reader.CatchUpAsync(Deadline);
        await WaitFor(() => source.Waiting == 0 && store.GetStateValue(PromptArchiveState.ImportedStateName(PromptAgent.ClaudeCode)) is not null);
        Assert.True(reader.IsRunning);
        Assert.Equal(1, source.Together);
    }

    /// <summary>
    /// While the history takes its time to store what was read, the agent's file is closed: Windows refuses to rename a file
    /// over one that anybody has open, whatever the reader shares, so the agent's own prune would fail in that moment. Also
    /// for a session that is only noted, not read (one of Codex's own threads).
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task WhileItIsStored_TheAgentsFileIsClosed()
    {
        using var busy = new ManualResetEventSlim();
        var claude = Path.Combine(ClaudeRoot, "history.jsonl");
        AppendLines(claude, ClaudeLine("BC-TEST 1", 1_000, "s"));
        var day = Path.Combine(CodexRoot, "sessions", "2026", "09", "30");
        Directory.CreateDirectory(day);
        const string agents = "01a0f082-0630-7d50-a1b2-c3d4e5f6a7b9";
        var rollout = Path.Combine(day, RolloutName(agents));
        AppendLines(rollout, Meta(agents, "\"exec\"", "user", new DateTimeOffset(2026, 9, 30, 7, 0, 0, TimeSpan.Zero)));
        await using var claudeReader = new AgentPromptsIntegration(history, new ClaudeCodePromptSource(ClaudeRoot));
        await using var codexReader = new AgentPromptsIntegration(history, new CodexPromptSource(CodexRoot));
        var held = history.UpdateStateValueAsync("test.busy", _ =>
        {
            busy.Wait(Deadline);
            return null;
        });
        try
        {
            await claudeReader.SetEnabledAsync(true);
            await codexReader.SetEnabledAsync(true);

            // Before they read, while they read, and while they wait for the history: refused for a moment at most. (Seconds,
            // because a virus scanner looks at the new file too; the history waits for as long as this takes.)
            for (var end = DateTime.UtcNow.AddSeconds(2); DateTime.UtcNow < end; await Task.Delay(20, TestContext.Current.CancellationToken))
            {
                foreach (var file in (string[])[claude, rollout])
                {
                    File.Copy(file, file + ".staging", overwrite: true);
                    var began = DateTime.UtcNow;
                    while (!TryMoveOver(file + ".staging", file))
                    {
                        Assert.True(DateTime.UtcNow - began < TimeSpan.FromSeconds(5), $"{Path.GetFileName(file)} stays open.");
                        await Task.Delay(5, TestContext.Current.CancellationToken);
                    }
                }
            }
        }
        finally
        {
            busy.Set();
            await held;
        }

        await WaitFor(() => store.GetPromptStats(PromptAgent.ClaudeCode).Sends == 1 && codexReader.ExcludedFiles == 1);

        static bool TryMoveOver(string from, string to)
        {
            try
            {
                File.Move(from, to, overwrite: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// The history cannot store while the prompts are read for the first time (a full drive), whatever it is that fails: they
    /// come by themselves within seconds of the end of that, the import is noted as done only then, and prompts sent after it
    /// are followed. The reader used to end for good when the note failed, and to leave the rest to the look at every file
    /// five minutes later.
    /// </summary>
    /// <param name="table">What cannot be written: the note that the import is over, how far a file was read, the prompts.</param>
    /// <returns>A task.</returns>
    /// <exception cref="TimeoutException">Something never came.</exception>
    [Theory]
    [InlineData("meta")]
    [InlineData("prompt_files")]
    [InlineData("prompts")]
    public async Task AHistoryThatRefuses_GetsEveryPromptLater(string table)
    {
        var path = Path.Combine(ClaudeRoot, "history.jsonl");
        AppendLines(path, ClaudeLine("BC-TEST first", 1_000, "s"));
        await using var reader = new AgentPromptsIntegration(history, new ClaudeCodePromptSource(ClaudeRoot));
        using (new HistoryRefusal(store.DatabasePath, table))
        {
            await reader.SetEnabledAsync(true);
            await Task.Delay(1_500, TestContext.Current.CancellationToken);
            Assert.True(reader.IsImporting);
            Assert.Null(store.GetStateValue(PromptArchiveState.ImportedStateName(PromptAgent.ClaudeCode)));
        }

        await WaitFor(() => store.GetStateValue(PromptArchiveState.ImportedStateName(PromptAgent.ClaudeCode)) is not null);
        Assert.Equal(["BC-TEST first"], Texts(PromptAgent.ClaudeCode));
        AppendLines(path, ClaudeLine("BC-TEST live", 2_000, "s"));
        await WaitFor(() => Texts(PromptAgent.ClaudeCode).Contains("BC-TEST live"));
        if (table != "prompts")
        {
            return; // the same for all of them from here on
        }

        // And in the middle of the work: no new prompt is needed to get what was refused.
        using (new HistoryRefusal(store.DatabasePath, table))
        {
            AppendLines(path, ClaudeLine("BC-TEST refused", 3_000, "s"));
            await Task.Delay(1_000, TestContext.Current.CancellationToken);
        }

        await WaitFor(() => Texts(PromptAgent.ClaudeCode).Contains("BC-TEST refused"));
        Assert.Equal(3, store.GetPromptStats(PromptAgent.ClaudeCode).Sends);
        await WaitFor(() => reader.AddedThisSession == 3);
    }

    /// <summary>
    /// The capture is paused, and one session file of many cannot be stored while they are read for the first time: it is
    /// still part of the import when it comes, so its prompts are kept. It used to come after the import was called done, and
    /// the pause threw its prompts away for good.
    /// </summary>
    /// <returns>A task.</returns>
    /// <exception cref="TimeoutException">A prompt never came.</exception>
    [Fact]
    public async Task WhatTheFirstImportCouldNotStore_IsStillAnImport()
    {
        rules = rules with { IsPaused = true };
        for (int i = 0; i < 8; i++)
        {
            AddSession(i, $"BC-TEST {i}");
        }

        await using var reader = new AgentPromptsIntegration(history, new CodexPromptSource(CodexRoot));
        using (new HistoryRefusal(store.DatabasePath, "prompts"))
        {
            await reader.SetEnabledAsync(true);
            await Task.Delay(1_500, TestContext.Current.CancellationToken);
            Assert.Empty(Texts(PromptAgent.Codex));
        }

        await WaitFor(() => store.GetStateValue(PromptArchiveState.ImportedStateName(PromptAgent.Codex)) is not null);
        Assert.Equal(Enumerable.Range(0, 8).Select(i => $"BC-TEST {i}"), Texts(PromptAgent.Codex).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The history refuses some session files for a reason of their own, three of ten, and goes on refusing them: the others
    /// are stored all the same, also those after them. And when it refuses everything, not every file is read for nothing.
    /// </summary>
    /// <param name="everything">Whether it refuses everything.</param>
    /// <returns>A task.</returns>
    /// <exception cref="TimeoutException">A prompt never came.</exception>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FilesTheHistoryRefuses_CostTheOthersNothing(bool everything)
    {
        var refused = new HashSet<int> { 1, 4, 7 };
        for (int i = 0; i < 10; i++)
        {
            AddSession(i, refused.Contains(i) ? $"BC-TEST no {i}" : $"BC-TEST {i}");
        }

        var source = new CountingCodexSource(CodexRoot);
        await using var reader = new AgentPromptsIntegration(history, source);
        using (everything ? new HistoryRefusal(store.DatabasePath, "prompts") : HistoryRefusal.OfSome(store.DatabasePath, "prompts", "new.text LIKE 'BC-TEST no %'"))
        {
            await reader.SetEnabledAsync(true);
            if (everything)
            {
                await WaitFor(() => source.Read.Count == 3);
                await Task.Delay(700, TestContext.Current.CancellationToken);
                Assert.Equal(3, source.Read.Count);
            }
            else
            {
                await WaitFor(() => Texts(PromptAgent.Codex).Count == 7);
                Assert.True(reader.IsImporting);
            }
        }

        await WaitFor(() => Texts(PromptAgent.Codex).Count == 10);
        await WaitFor(() => store.GetStateValue(PromptArchiveState.ImportedStateName(PromptAgent.Codex)) is not null);
    }

    /// <summary>
    /// The history refuses the prompt of a new session, and stores that of another one right after it: the first is still
    /// missing and comes as soon as the history takes it. Only the look at every file finds it, because nothing about its
    /// file was noted yet.
    /// </summary>
    /// <returns>A task.</returns>
    /// <exception cref="TimeoutException">A prompt never came.</exception>
    [Fact]
    public async Task ARefusedSession_IsNotForgottenForAnotherOne()
    {
        AddSession(0, "BC-TEST 0");

        // On a clock that stands still, so that the second one comes while the history rests, and is all that is looked at.
        await using var reader = new AgentPromptsIntegration(history, new CodexPromptSource(CodexRoot), new ManualClock(DateTimeOffset.UtcNow));
        await reader.SetEnabledAsync(true);
        await WaitFor(() => store.GetStateValue(PromptArchiveState.ImportedStateName(PromptAgent.Codex)) is not null);
        using (HistoryRefusal.OfSome(store.DatabasePath, "prompts", "new.text LIKE 'BC-TEST no %'"))
        {
            AddSession(1, "BC-TEST no 1");
            await Task.Delay(500, TestContext.Current.CancellationToken);
            AddSession(2, "BC-TEST 2");
            await WaitFor(() => Texts(PromptAgent.Codex).Contains("BC-TEST 2"));
        }

        await WaitFor(() => Texts(PromptAgent.Codex).Contains("BC-TEST no 1"));
    }

    /// <summary>
    /// While the history is left alone after a refusal, the poll of the files every few seconds does not read the same lines
    /// again and again; a new prompt is worth a try, and what was refused comes with it.
    /// </summary>
    /// <returns>A task.</returns>
    /// <exception cref="TimeoutException">A prompt never came.</exception>
    [Fact]
    public async Task WhileTheHistoryRests_OnlyANewPromptIsWorthATry()
    {
        var path = Path.Combine(ClaudeRoot, "history.jsonl");
        AppendLines(path, ClaudeLine("BC-TEST one", 1_000, "s"));

        // The rest is counted on a clock that stands still: it does not end by itself.
        await using var reader = new AgentPromptsIntegration(history, new ClaudeCodePromptSource(ClaudeRoot), new ManualClock(DateTimeOffset.UtcNow));
        await reader.SetEnabledAsync(true);
        await WaitFor(() => store.GetStateValue(PromptArchiveState.ImportedStateName(PromptAgent.ClaudeCode)) is not null);
        using (new HistoryRefusal(store.DatabasePath, "prompts"))
        {
            AppendLines(path, ClaudeLine("BC-TEST two", 2_000, "s"));
            await Task.Delay(1_000, TestContext.Current.CancellationToken);
        }

        await Task.Delay(AgentPromptsIntegration.HotPollInterval + TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
        Assert.Equal(["BC-TEST one"], Texts(PromptAgent.ClaudeCode));
        AppendLines(path, ClaudeLine("BC-TEST three", 3_000, "s"));
        await WaitFor(() => Texts(PromptAgent.ClaudeCode).Count == 3);
    }

    /// <summary>
    /// The history cannot even be read when the reading begins (its file is held, or being repaired): the reader goes on, and
    /// imports the prompts once it can. That used to end it for good.
    /// </summary>
    /// <returns>A task.</returns>
    /// <exception cref="TimeoutException">The import never came to its end.</exception>
    [Fact]
    public async Task AHistoryThatCannotBeRead_OnlyDelaysTheReader()
    {
        AppendLines(Path.Combine(ClaudeRoot, "history.jsonl"), ClaudeLine("BC-TEST one", 1_000, "s"));
        Rename("prompt_files", "bc_test_away");
        await using var reader = new AgentPromptsIntegration(history, new ClaudeCodePromptSource(ClaudeRoot));
        await reader.SetEnabledAsync(true);
        await Task.Delay(700, TestContext.Current.CancellationToken);
        Rename("bc_test_away", "prompt_files");
        await WaitFor(() => store.GetStateValue(PromptArchiveState.ImportedStateName(PromptAgent.ClaudeCode)) is not null);
        Assert.Equal(["BC-TEST one"], Texts(PromptAgent.ClaudeCode));

        void Rename(string from, string to)
        {
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={store.DatabasePath};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = $"ALTER TABLE {from} RENAME TO {to};";
            command.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// One session file fails for a reason nobody thought of: the ones after it are read all the same, the import comes to its
    /// end, and what is sent later is followed. The reader used to stop at it for good.
    /// </summary>
    /// <returns>A task.</returns>
    /// <exception cref="TimeoutException">A prompt never came.</exception>
    [Fact]
    public async Task AFileNobodyCanRead_CostsTheOthersNothing()
    {
        AddSession(1, "BC-TEST 1");
        await using var reader = new AgentPromptsIntegration(history, new BrokenCodexSource(CodexRoot));
        await reader.SetEnabledAsync(true);
        await WaitFor(() => store.GetStateValue(PromptArchiveState.ImportedStateName(PromptAgent.Codex)) is not null);
        AddSession(2, "BC-TEST 2");
        await WaitFor(() => Texts(PromptAgent.Codex).Order().SequenceEqual(["BC-TEST 1", "BC-TEST 2"]));
    }

    /// <summary>
    /// The history refuses the prompt of a new session, and at the next look the agent's folder cannot be listed: that look
    /// has not seen that nothing is missing, so the prompt still comes by itself.
    /// </summary>
    /// <returns>A task.</returns>
    /// <exception cref="TimeoutException">The prompt never came.</exception>
    [Fact]
    public async Task ALookThatSawNothing_SettlesNothing()
    {
        AddSession(0, "BC-TEST 0");
        var source = new BrokenCodexSource(CodexRoot);
        await using var reader = new AgentPromptsIntegration(history, source);
        await reader.SetEnabledAsync(true);
        await WaitFor(() => store.GetStateValue(PromptArchiveState.ImportedStateName(PromptAgent.Codex)) is not null);
        source.CannotList = true;
        using (new HistoryRefusal(store.DatabasePath, "prompts"))
        {
            AddSession(1, "BC-TEST 1");
            await Task.Delay(700, TestContext.Current.CancellationToken);
        }

        int before = source.Lists;
        reader.RequestReconcile();
        await WaitFor(() => source.Lists > before);
        source.CannotList = false;
        await WaitFor(() => Texts(PromptAgent.Codex).Contains("BC-TEST 1"));
    }

    /// <summary>Writes one of the user's Codex sessions, with one prompt.</summary>
    /// <param name="number">Tells it from the others; they are read in this order.</param>
    /// <param name="prompt">The prompt.</param>
    private void AddSession(int number, string prompt)
    {
        var day = Directory.CreateDirectory(Path.Combine(CodexRoot, "sessions", "2026", "09", "30")).FullName;
        var at = new DateTimeOffset(2026, 9, 30, 7, 0, 0, TimeSpan.Zero);
        string id = $"01a0f082-0630-7d50-a1b2-c3d4e5f6a7{number:00}";
        AppendLines(Path.Combine(day, RolloutName(id)), Meta(id, "\"vscode\"", "user", at), UserMessage($"u{number}", prompt, at.AddMinutes(number)));
    }

    /// <summary>
    /// A folder's event, or Settings, asks for a look at the moment BetterClipboard ends, or after that: nobody minds. The
    /// signal it rings was gone by then, which threw.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AfterTheEnd_ALateRequestIsNoMistake()
    {
        var reader = new AgentPromptsIntegration(history, new ClaudeCodePromptSource(ClaudeRoot));
        await reader.SetEnabledAsync(true);
        await reader.DisposeAsync();
        reader.RequestReconcile();
        await reader.CatchUpAsync(TimeSpan.FromSeconds(1));
        await reader.SetEnabledAsync(true);
        Assert.False(reader.IsRunning);
        await reader.DisposeAsync();
    }

    /// <summary>
    /// BetterClipboard is closed while the reading is being turned on, or off (its start is still under way, a click in
    /// Settings): whoever comes first, no reader is left behind, which would go on with a history that is closed.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AnExitInTheMiddleOfASwitch_LeavesNoReader()
    {
        for (int round = 0; round < 150; round++)
        {
            var reader = new AgentPromptsIntegration(history, new ClaudeCodePromptSource(ClaudeRoot));
            if (round % 3 == 2)
            {
                await reader.SetEnabledAsync(true);
            }

            using var together = new Barrier(2);
            int moment = round * 15;
            var turning = Task.Run(async () =>
            {
                together.SignalAndWait(TestContext.Current.CancellationToken);
                await reader.SetEnabledAsync(round % 3 != 2);
            }, TestContext.Current.CancellationToken);
            var ending = Task.Run(async () =>
            {
                together.SignalAndWait(TestContext.Current.CancellationToken);
                Thread.SpinWait(moment);
                await reader.DisposeAsync();
            }, TestContext.Current.CancellationToken);
            await Task.WhenAll(turning, ending);
            Assert.False(reader.IsRunning, $"round {round}");
        }
    }

    /// <summary>
    /// The tab is opened after the reading was turned off and on again: it waits for a look that began after that, as
    /// always. From the first "off" on it used to be content with whatever look ended first, and showed the list without the
    /// newest prompt.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task AfterOffAndOn_TheTabStillWaitsForItsOwnLook()
    {
        var path = Path.Combine(ClaudeRoot, "history.jsonl");
        AppendLines(path, ClaudeLine("BC-TEST one", 1_000, "s"));
        using var source = new ToldSource(ClaudeRoot, "BC-TEST two");
        await using var reader = new AgentPromptsIntegration(history, source);
        await reader.SetEnabledAsync(true);
        await WaitFor(() => store.GetStateValue(PromptArchiveState.ImportedStateName(PromptAgent.ClaudeCode)) is not null);
        await reader.SetEnabledAsync(false);
        await reader.SetEnabledAsync(true);
        await reader.CatchUpAsync(Deadline);

        // A look has read the second prompt and waits for the history; what is written now is the next look's.
        using var busy = new ManualResetEventSlim();
        var held = history.UpdateStateValueAsync("test.busy", _ =>
        {
            busy.Wait(Deadline);
            return null;
        });
        AppendLines(path, ClaudeLine("BC-TEST two", 2_000, "s"));
        Assert.True(source.Told.Wait(Deadline, TestContext.Current.CancellationToken));
        await Task.Delay(200, TestContext.Current.CancellationToken);
        AppendLines(path, ClaudeLine("BC-TEST three", 3_000, "s"));
        var opening = reader.CatchUpAsync(Deadline);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.False(opening.IsCompleted);
        busy.Set();
        await held;
        await opening;
        Assert.Equal(["BC-TEST one", "BC-TEST three", "BC-TEST two"], Texts(PromptAgent.ClaudeCode).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Claude Code's retention prune writes a shorter history aside and renames it over the old one: nothing is stored twice,
    /// and prompts appended after the prune are stored.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Claude_PruneByRenameOver_StoresNothingTwice()
    {
        var path = Path.Combine(ClaudeRoot, "history.jsonl");
        AppendLines(path, ClaudeLine("BC-TEST old 1", 1_000, "s"), ClaudeLine("BC-TEST old 2", 2_000, "s"), ClaudeLine("BC-TEST kept 3", 3_000, "s"));
        await using var reader = new AgentPromptsIntegration(history, new ClaudeCodePromptSource(ClaudeRoot));
        await reader.SetEnabledAsync(true);
        await WaitFor(() => store.GetPromptStats(PromptAgent.ClaudeCode).Sends == 3);

        var staging = path + ".staging";
        AppendLines(staging, ClaudeLine("BC-TEST kept 3", 3_000, "s"), ClaudeLine("BC-TEST new 4", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), "s"));
        File.Move(staging, path, overwrite: true);
        await WaitFor(() => store.GetPromptStats(PromptAgent.ClaudeCode).Sends == 4);
        await reader.CatchUpAsync(Deadline);
        Assert.Equal(4, store.GetPromptStats(PromptAgent.ClaudeCode).Sends);
        Assert.Equal(1, Assert.Single(store.GetPromptFiles(PromptAgent.ClaudeCode)).Checkpoint.Rewrites);
    }

    /// <summary>
    /// Codex: a user thread's prompts are archived, a subagent's and an exec run's are not (their files are tracked, never
    /// read past the first line), and the CLI history merges with the session records instead of doubling them.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Codex_ArchivesTheUsersThreadsOnly()
    {
        var day = Path.Combine(CodexRoot, "sessions", "2026", "09", "30");
        Directory.CreateDirectory(day);
        var at = new DateTimeOffset(2026, 9, 30, 7, 0, 0, TimeSpan.Zero);
        AppendLines(Path.Combine(day, RolloutName("01a0f082-0630-7d50-a1b2-c3d4e5f6a7b8")),
            Meta("01a0f082-0630-7d50-a1b2-c3d4e5f6a7b8", "\"vscode\"", "user", at),
            UserMessage("item-1", "BC-TEST mine", at.AddSeconds(5)),
            """{"timestamp":"2026-09-30T07:00:06.000Z","type":"response_item","payload":{"type":"message","role":"user","content":[{"type":"input_text","text":"<environment_context>BC-TEST</environment_context>"}]}}""");
        AppendLines(Path.Combine(day, RolloutName("01a0f082-0630-7d50-a1b2-c3d4e5f6a7b9")),
            Meta("01a0f082-0630-7d50-a1b2-c3d4e5f6a7b9", """{"subagent":{"thread_spawn":{"parent_thread_id":"p","depth":1}}}""", "subagent", at),
            UserMessage("item-1", "BC-TEST written by an agent", at.AddSeconds(5)));
        AppendLines(Path.Combine(day, RolloutName("01a0f082-0630-7d50-a1b2-c3d4e5f6a7ba")),
            Meta("01a0f082-0630-7d50-a1b2-c3d4e5f6a7ba", "\"exec\"", "user", at),
            UserMessage("item-9", "BC-TEST exec run", at.AddSeconds(5)));
        AppendLines(Path.Combine(CodexRoot, "history.jsonl"),
            $$"""{"session_id":"01a0f082-0630-7d50-a1b2-c3d4e5f6a7b8","ts":{{at.AddSeconds(4).ToUnixTimeSeconds()}},"text":"BC-TEST mine"}""",
            $$"""{"session_id":"01a0f082-0630-7d50-a1b2-c3d4e5f6a7b8","ts":{{at.AddSeconds(30).ToUnixTimeSeconds()}},"text":"/status"}""");

        await using var reader = new AgentPromptsIntegration(history, new CodexPromptSource(CodexRoot));
        await reader.SetEnabledAsync(true);
        await WaitFor(() => store.GetStateValue(PromptArchiveState.ImportedStateName(PromptAgent.Codex)) is not null);
        Assert.Equal(["/status", "BC-TEST mine"], Texts(PromptAgent.Codex));
        Assert.Equal(2, reader.ExcludedFiles);
        Assert.Equal(4, reader.TrackedFiles);
        var mine = store.QueryPrompts(new PromptQuery { Agent = PromptAgent.Codex, SearchText = "mine" }, includeText: false, CancellationToken.None).Single();
        Assert.Equal(1, mine.Sends);
        Assert.Equal(at.AddSeconds(4), mine.LastSentUtc);
    }

    /// <summary>
    /// Codex keeps a session file open while it appends: no change notification arrives and the folder shows the old size,
    /// so the poll of files being written (here forced by a catch-up) is what finds the new prompt.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Codex_AFileKeptOpenForAppending_IsFoundByThePoll()
    {
        var day = Directory.CreateDirectory(Path.Combine(CodexRoot, "sessions", "2026", "10", "01")).FullName;
        var id = "01a0f082-0630-7d50-a1b2-c3d4e5f6a7c1";
        var path = Path.Combine(day, RolloutName(id));
        var now = DateTimeOffset.UtcNow;
        await using var writer = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        Write(writer, Meta(id, "\"vscode\"", "user", now), UserMessage("item-1", "BC-TEST before", now));

        await using var reader = new AgentPromptsIntegration(history, new CodexPromptSource(CodexRoot));
        await reader.SetEnabledAsync(true);
        await WaitFor(() => Texts(PromptAgent.Codex).Contains("BC-TEST before"));

        Write(writer, UserMessage("item-2", "BC-TEST while open", now.AddSeconds(1)));
        await reader.CatchUpAsync(Deadline);
        await WaitFor(() => Texts(PromptAgent.Codex).Contains("BC-TEST while open"));
        Assert.Equal(2, store.GetPromptStats(PromptAgent.Codex).Sends);
    }

    /// <summary>
    /// Archiving moves a session file, and Codex compresses a cold one to .jsonl.zst: both are tracked under the plain name, so
    /// nothing is stored twice; a compressed file holding a new prompt is read (zstd) and adds just that prompt.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Codex_MovesAndCompression_StoreNothingTwice()
    {
        var day = Directory.CreateDirectory(Path.Combine(CodexRoot, "sessions", "2026", "09", "01")).FullName;
        var archived = Directory.CreateDirectory(Path.Combine(CodexRoot, "archived_sessions")).FullName;
        var id = "01a0f082-0630-7d50-a1b2-c3d4e5f6a7d1";
        var at = new DateTimeOffset(2026, 9, 1, 8, 0, 0, TimeSpan.Zero);
        var lines = new[] { Meta(id, "\"cli\"", null, at), UserMessage("1", "BC-TEST one", at), UserMessage("2", "BC-TEST two", at.AddMinutes(1)) };
        var plain = Path.Combine(day, RolloutName(id));
        AppendLines(plain, lines);

        await using var reader = new AgentPromptsIntegration(history, new CodexPromptSource(CodexRoot));
        await reader.SetEnabledAsync(true);
        await WaitFor(() => store.GetPromptStats(PromptAgent.Codex).Sends == 2);

        // Archived: moved to the flat archive folder.
        var moved = Path.Combine(archived, RolloutName(id));
        File.Move(plain, moved);
        await WaitFor(() => store.GetPromptFiles(PromptAgent.Codex).Single().Path == moved);

        // Compressed (cold), with a prompt the plain file never had: only that one is new.
        var compressed = moved + ".zst";
        await using (var output = File.Create(compressed))
        await using (var zstd = new CompressionStream(output, level: 3))
        {
            zstd.Write(Encoding.UTF8.GetBytes(string.Join('\n', [.. lines, UserMessage("3", "BC-TEST three", at.AddMinutes(2))]) + "\n"));
        }

        File.Delete(moved);
        await WaitFor(() => store.GetPromptStats(PromptAgent.Codex).Sends == 3);
        await reader.CatchUpAsync(Deadline);
        Assert.Equal(["BC-TEST one", "BC-TEST three", "BC-TEST two"], Texts(PromptAgent.Codex).Order());
        Assert.Single(store.GetPromptFiles(PromptAgent.Codex));
    }

    /// <summary>
    /// Codex's history is written under a mandatory Windows file lock: a read that runs into it is retried until the lock is
    /// gone, then reads the file.
    /// </summary>
    /// <remarks>
    /// The lock is held until the reader has come back for a second attempt, which proves the first one ran into the lock
    /// and was retried, and that is waited for on this thread. The test used to unlock after <c>await Task.Delay(150)</c>
    /// instead: on GitHub's runners that continuation came back after the reader's whole retry budget
    /// (<see cref="PromptFileAccess.LockRetries"/> × <see cref="PromptFileAccess.LockRetryDelay"/>, about half a second
    /// with the timer's rounding; the failing runs took 0.73 and 0.85 s), so the read had already given up and the test
    /// failed (2026-10-10, and twice on 2026-10-26) while the code under test was fine.
    /// </remarks>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Codex_HistoryLockedByAWriter_IsReadOnceUnlocked()
    {
        var path = Path.Combine(CodexRoot, "history.jsonl");
        AppendLines(path, """{"session_id":"t","ts":1780000000,"text":"BC-TEST locked"}""");
        using (var locker = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
        {
            locker.Lock(0, locker.Length);
            var source = new CodexPromptSource(CodexRoot);
            var attempts = 0;
            var read = Task.Run(() => PromptFileAccess.WithLockRetries(() =>
            {
                Interlocked.Increment(ref attempts);
                using var stream = PromptFileAccess.OpenShared(path);
                var bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
                return bytes.Length;
            }, CancellationToken.None));

            // Waiting here, not with an await, keeps the unlock a few instructions after the second attempt however late a
            // busy thread pool runs continuations; the reader only has to start within the 10 s.
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref attempts) >= 2 || read.IsCompleted, TimeSpan.FromSeconds(10)));
            Assert.False(read.IsCompleted);
            locker.Unlock(0, locker.Length);
            Assert.True(await read > 0);
            Assert.True(source.HasData());
        }
    }

    /// <summary>
    /// While capture is paused, prompts appended after the first import are skipped for good (the checkpoint moves past them);
    /// the first import itself was not skipped. Off stops reading; on again catches up on what was appended meanwhile.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task PauseAndOffOn()
    {
        var path = Path.Combine(ClaudeRoot, "history.jsonl");
        rules = rules with { IsPaused = true };
        AppendLines(path, ClaudeLine("BC-TEST imported while paused", 1_000, "s"));
        await using var reader = new AgentPromptsIntegration(history, new ClaudeCodePromptSource(ClaudeRoot));
        await reader.SetEnabledAsync(true);
        await WaitFor(() => store.GetStateValue(PromptArchiveState.ImportedStateName(PromptAgent.ClaudeCode)) is not null);
        Assert.Equal(["BC-TEST imported while paused"], Texts(PromptAgent.ClaudeCode));

        AppendLines(path, ClaudeLine("BC-TEST sent while paused", 2_000, "s"));
        await WaitFor(() => store.GetPromptFiles(PromptAgent.ClaudeCode).Single().Checkpoint.Offset == new FileInfo(path).Length);
        Assert.Equal(["BC-TEST imported while paused"], Texts(PromptAgent.ClaudeCode));

        rules = rules with { IsPaused = false };
        await reader.SetEnabledAsync(false);
        AppendLines(path, ClaudeLine("BC-TEST sent while off", 3_000, "s"));
        await Task.Delay(500);
        Assert.Equal(1, store.GetPromptStats(PromptAgent.ClaudeCode).Sends);

        await reader.SetEnabledAsync(true);
        await WaitFor(() => store.GetPromptStats(PromptAgent.ClaudeCode).Sends == 2);
        Assert.Contains("BC-TEST sent while off", Texts(PromptAgent.ClaudeCode));
        Assert.DoesNotContain("BC-TEST sent while paused", Texts(PromptAgent.ClaudeCode));
    }

    /// <summary>A new reader over the same store (an app restart) reads only what was appended since: nothing twice.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Restart_ReadsOnlyWhatWasAppended()
    {
        var path = Path.Combine(ClaudeRoot, "history.jsonl");
        AppendLines(path, ClaudeLine("BC-TEST a", 1_000, "s"), ClaudeLine("BC-TEST b", 2_000, "s"));
        await using (var first = new AgentPromptsIntegration(history, new ClaudeCodePromptSource(ClaudeRoot)))
        {
            await first.SetEnabledAsync(true);
            await WaitFor(() => store.GetStateValue(PromptArchiveState.ImportedStateName(PromptAgent.ClaudeCode)) is not null);
        }

        AppendLines(path, ClaudeLine("BC-TEST c", 3_000, "s"));
        await using var second = new AgentPromptsIntegration(history, new ClaudeCodePromptSource(ClaudeRoot));
        await second.SetEnabledAsync(true);
        await WaitFor(() => store.GetPromptStats(PromptAgent.ClaudeCode).Sends == 3);
        await second.CatchUpAsync(Deadline);
        Assert.Equal(1, second.AddedThisSession);
        Assert.False(second.IsImporting);
    }

    /// <summary>The file state comes from the open handle, and a file keeps its id when it is moved (that is how a move is told from a replacement).</summary>
    [Fact]
    public void FileState_IdSurvivesAMove()
    {
        var path = Path.Combine(root, "a.jsonl");
        File.WriteAllText(path, "BC-TEST\n");
        string? before;
        using (var stream = PromptFileAccess.OpenShared(path))
        {
            var state = PromptFileAccess.StateOf(stream);
            Assert.Equal(8, state.Length);
            before = state.FileId;
            Assert.NotNull(before);
        }

        var moved = Path.Combine(root, "b.jsonl");
        File.Move(path, moved);
        using (var stream = PromptFileAccess.OpenShared(moved))
        {
            Assert.Equal(before, PromptFileAccess.StateOf(stream).FileId);
        }

        File.WriteAllText(path, "BC-TEST\n");
        using (var stream = PromptFileAccess.OpenShared(path))
        {
            Assert.NotEqual(before, PromptFileAccess.StateOf(stream).FileId);
        }
    }

    /// <summary>The paste cache is read back by hash, and only hex hashes are looked up.</summary>
    [Fact]
    public void ReadPaste_ByHashOnly()
    {
        Directory.CreateDirectory(Path.Combine(ClaudeRoot, "paste-cache"));
        File.WriteAllText(Path.Combine(ClaudeRoot, "paste-cache", "00000000aaaaaaaa.txt"), "BC-TEST paste ✓");
        Assert.Equal("BC-TEST paste ✓", PromptFileAccess.ReadPaste(ClaudeRoot, "00000000aaaaaaaa"));
        Assert.Null(PromptFileAccess.ReadPaste(ClaudeRoot, "00000000bbbbbbbb"));
        Assert.Null(PromptFileAccess.ReadPaste(ClaudeRoot, @"..\history"));
    }

    /// <summary>Which files each source tracks, and which watcher paths are theirs.</summary>
    [Fact]
    public void Sources_FilesAndPaths()
    {
        var codex = new CodexPromptSource(CodexRoot);
        Assert.False(codex.HasData());
        var day = Directory.CreateDirectory(Path.Combine(CodexRoot, "sessions", "2026", "09", "30")).FullName;
        var archived = Directory.CreateDirectory(Path.Combine(CodexRoot, "archived_sessions")).FullName;
        File.WriteAllText(Path.Combine(day, "rollout-2026-09-30T07-00-00-a.jsonl"), string.Empty);
        File.WriteAllText(Path.Combine(day, "rollout-2026-09-30T07-00-00-a.jsonl.zst"), string.Empty);
        File.WriteAllText(Path.Combine(archived, "rollout-2026-08-01T07-00-00-b.jsonl.zst"), string.Empty);
        File.WriteAllText(Path.Combine(day, "notes.txt"), string.Empty);
        Assert.True(codex.HasData());

        var files = codex.EnumerateFiles().ToList();
        Assert.Equal(["rollout-2026-08-01T07-00-00-b.jsonl", "rollout-2026-09-30T07-00-00-a.jsonl"], files.Select(f => f.Key));
        Assert.False(files[1].Compressed);
        Assert.True(files[0].Compressed);
        Assert.NotNull(codex.Classify(Path.Combine(day, "rollout-2026-09-30T07-00-00-c.jsonl")));
        Assert.Null(codex.Classify(Path.Combine(day, "notes.txt")));
        Assert.Null(codex.Classify(Path.Combine(archived, "deeper", "rollout-x.jsonl")));

        var claude = new ClaudeCodePromptSource(ClaudeRoot);
        Assert.False(claude.HasData());
        File.WriteAllText(Path.Combine(ClaudeRoot, "history.jsonl"), string.Empty);
        Assert.Equal(PromptSourceKind.ClaudeHistory, Assert.Single(claude.EnumerateFiles()).Kind);
        Assert.NotNull(claude.Classify(Path.Combine(ClaudeRoot, "HISTORY.jsonl")));
        Assert.Null(claude.Classify(Path.Combine(ClaudeRoot, "projects", "history.jsonl")));
    }

    /// <summary>The prompt texts of an agent's archive, newest first.</summary>
    /// <param name="agent">The agent.</param>
    /// <returns>The texts.</returns>
    private List<string> Texts(PromptAgent agent) =>
        [.. store.QueryPrompts(new PromptQuery { Agent = agent, Limit = 1000 }, includeText: true, CancellationToken.None).Select(p => p.Text!)];

    /// <summary>Waits until a condition holds (the reader works on its own thread).</summary>
    /// <param name="condition">The condition.</param>
    /// <returns>A task completing when it holds.</returns>
    /// <exception cref="TimeoutException">It did not hold within <see cref="Deadline"/>.</exception>
    private static async Task WaitFor(Func<bool> condition)
    {
        var until = DateTime.UtcNow + Deadline;
        while (!condition())
        {
            if (DateTime.UtcNow > until)
            {
                throw new TimeoutException("The prompt reader did not get there in time.");
            }

            await Task.Delay(50);
        }
    }

    /// <summary>Appends lines like an agent that opens, writes and closes the file.</summary>
    /// <param name="path">The file.</param>
    /// <param name="lines">The lines.</param>
    private static void AppendLines(string path, params string[] lines)
    {
        using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        Write(stream, lines);
    }

    /// <summary>Writes lines to an open stream and flushes them to the OS (no close).</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="lines">The lines.</param>
    private static void Write(FileStream stream, params string[] lines)
    {
        stream.Write(Encoding.UTF8.GetBytes(string.Concat(lines.Select(l => l + "\n"))));
        stream.Flush();
    }

    /// <summary>A Claude Code history line.</summary>
    /// <param name="display">The display text.</param>
    /// <param name="timestamp">Unix ms.</param>
    /// <param name="session">The session.</param>
    /// <param name="pastes">The pastedContents JSON.</param>
    /// <returns>The line.</returns>
    private static string ClaudeLine(string display, long timestamp, string session, string pastes = "{}") =>
        $$"""{"display":"{{display}}","pastedContents":{{pastes}},"timestamp":{{timestamp}},"project":"K:\\BC-TEST","sessionId":"{{session}}"}""";

    /// <summary>A session file's name for a thread.</summary>
    /// <param name="id">The thread id.</param>
    /// <returns>The file name.</returns>
    private static string RolloutName(string id) => $"rollout-2026-09-30T07-00-00-{id}.jsonl";

    /// <summary>A session file's first line.</summary>
    /// <param name="id">The thread id.</param>
    /// <param name="source">The source JSON.</param>
    /// <param name="threadSource">The thread source, or null.</param>
    /// <param name="at">The start time.</param>
    /// <returns>The line.</returns>
    private static string Meta(string id, string source, string? threadSource, DateTimeOffset at)
    {
        var threadSourceJson = threadSource is null ? string.Empty : $",\"thread_source\":\"{threadSource}\"";
        return $$$"""{"timestamp":"{{{Iso(at)}}}","type":"session_meta","payload":{"id":"{{{id}}}","timestamp":"{{{Iso(at)}}}","cwd":"K:\\BC-TEST","originator":"Codex Desktop","source":{{{source}}}{{{threadSourceJson}}}}}""";
    }

    /// <summary>A completed UserMessage item line.</summary>
    /// <param name="itemId">The item id.</param>
    /// <param name="text">The text.</param>
    /// <param name="at">The time.</param>
    /// <returns>The line.</returns>
    private static string UserMessage(string itemId, string text, DateTimeOffset at) =>
        $$$$"""{"timestamp":"{{{{Iso(at)}}}}","type":"event_msg","payload":{"type":"item_completed","item":{"type":"UserMessage","id":"{{{{itemId}}}}","content":[{"type":"text","text":"{{{{text}}}}","text_elements":[]}]}}}""";

    /// <summary>An ISO 8601 UTC time like Codex writes.</summary>
    /// <param name="at">The time.</param>
    /// <returns>The text.</returns>
    private static string Iso(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Codex's files, with one in front of them that no file can be, and a folder that cannot always be listed.</summary>
    /// <param name="root">The folder.</param>
    private sealed class BrokenCodexSource(string root) : AgentPromptSource(root)
    {
        private readonly CodexPromptSource real = new(root);
        private int lists;
        private volatile bool cannotList;

        /// <summary>Whether listing the folder fails.</summary>
        public bool CannotList
        {
            get => cannotList;
            set => cannotList = value;
        }

        /// <summary>How often it was listed, or tried to be.</summary>
        public int Lists => Volatile.Read(ref lists);

        /// <inheritdoc/>
        public override PromptAgent Agent => real.Agent;

        /// <inheritdoc/>
        public override IReadOnlyList<AgentWatch> Watches => real.Watches;

        /// <inheritdoc/>
        /// <exception cref="IOException">The test says so.</exception>
        public override IEnumerable<AgentFile> EnumerateFiles()
        {
            Interlocked.Increment(ref lists);
            return CannotList
                ? throw new IOException("BC-TEST")
                : real.EnumerateFiles().Prepend(new AgentFile("BC-TEST\0", PromptSourceKind.CodexRollout, "bc-test-0", Compressed: false));
        }

        /// <inheritdoc/>
        public override AgentFile? Classify(string path) => real.Classify(path);

        /// <inheritdoc/>
        public override AgentPrompt? ParseLine(AgentFile file, ReadOnlySpan<byte> line, CodexThread? thread) => real.ParseLine(file, line, thread);
    }

    /// <summary>Codex's files, with a note of which of them were read.</summary>
    /// <param name="root">The folder.</param>
    private sealed class CountingCodexSource(string root) : AgentPromptSource(root)
    {
        private readonly CodexPromptSource real = new(root);

        /// <summary>The files a line was read of.</summary>
        public System.Collections.Concurrent.ConcurrentDictionary<string, bool> Read { get; } = new();

        /// <inheritdoc/>
        public override PromptAgent Agent => real.Agent;

        /// <inheritdoc/>
        public override IReadOnlyList<AgentWatch> Watches => real.Watches;

        /// <inheritdoc/>
        public override IEnumerable<AgentFile> EnumerateFiles() => real.EnumerateFiles();

        /// <inheritdoc/>
        public override AgentFile? Classify(string path) => real.Classify(path);

        /// <inheritdoc/>
        public override AgentPrompt? ParseLine(AgentFile file, ReadOnlySpan<byte> line, CodexThread? thread)
        {
            Read[file.Key] = true;
            return real.ParseLine(file, line, thread);
        }
    }

    /// <summary>Claude Code's files, with a signal for the moment a certain prompt was read.</summary>
    /// <param name="root">The folder.</param>
    /// <param name="text">The prompt.</param>
    private sealed class ToldSource(string root, string text) : AgentPromptSource(root), IDisposable
    {
        private readonly ClaudeCodePromptSource real = new(root);
        private readonly byte[] bytes = Encoding.UTF8.GetBytes(text);

        /// <summary>Set once the prompt was read.</summary>
        public ManualResetEventSlim Told { get; } = new();

        /// <inheritdoc/>
        public override PromptAgent Agent => real.Agent;

        /// <inheritdoc/>
        public override IReadOnlyList<AgentWatch> Watches => real.Watches;

        /// <inheritdoc/>
        public override IEnumerable<AgentFile> EnumerateFiles() => real.EnumerateFiles();

        /// <inheritdoc/>
        public override AgentFile? Classify(string path) => real.Classify(path);

        /// <inheritdoc/>
        public override AgentPrompt? ParseLine(AgentFile file, ReadOnlySpan<byte> line, CodexThread? thread)
        {
            if (line.IndexOf(bytes) >= 0)
            {
                Told.Set();
            }

            return real.ParseLine(file, line, thread);
        }

        /// <summary>Gives the signal back.</summary>
        public void Dispose() => Told.Dispose();
    }

    /// <summary>Claude Code's files, read by a parser that fails for one of the lines.</summary>
    /// <param name="root">The folder.</param>
    private sealed class FailingSource(string root) : AgentPromptSource(root)
    {
        private readonly ClaudeCodePromptSource real = new(root);

        /// <inheritdoc/>
        public override PromptAgent Agent => real.Agent;

        /// <inheritdoc/>
        public override IReadOnlyList<AgentWatch> Watches => real.Watches;

        /// <inheritdoc/>
        public override IEnumerable<AgentFile> EnumerateFiles() => real.EnumerateFiles();

        /// <inheritdoc/>
        public override AgentFile? Classify(string path) => real.Classify(path);

        /// <inheritdoc/>
        /// <exception cref="FormatException">The line holds "fails".</exception>
        public override AgentPrompt? ParseLine(AgentFile file, ReadOnlySpan<byte> line, CodexThread? thread) =>
            line.IndexOf("fails"u8) >= 0 ? throw new FormatException("BC-TEST") : real.ParseLine(file, line, thread);
    }
}
