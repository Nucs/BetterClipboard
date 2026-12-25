using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Reports;
using BetterClipboard.Core.Settings;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Tests for error reports (CLAUDE.md §2.86): the request body the Worker takes and the window shows (field names, order,
/// limits, escaping), the reports made of an exception, a freeze and a native fault, the names the Worker accepts as types,
/// and the frames its signature reads.
/// </summary>
public sealed class ErrorReportTests
{
    /// <summary>The Worker's frame pattern (<c>cloudflare/bc-reports/src/worker.js</c>, <c>FRAME</c>), which names an error by its first frames.</summary>
    private static readonly Regex WorkerFrame = new(@"^\s*at\s+([^\s(]+)\s*\(", RegexOptions.CultureInvariant);

    /// <summary>The Worker's type pattern (<c>TYPE</c>).</summary>
    private static readonly Regex WorkerType = new(@"^[A-Za-z_][\w.`+<>\[\], ]{0,299}$", RegexOptions.CultureInvariant | RegexOptions.ECMAScript);

    /// <summary>A copy's stamp as the Store edition writes it.</summary>
    internal static readonly ErrorReportStamp StoreStamp = new("0.2.16", "1.2.16.0", ErrorReportStamp.Store, "10.0.26200.7462", "x64");

    /// <summary>A copy's stamp as an installer copy writes it (no package version).</summary>
    internal static readonly ErrorReportStamp InstallerStamp = new("0.2.16-dev.3", null, ErrorReportStamp.Installer, "10.0.26100", "arm64");

    /// <summary>
    /// The example under the question speaks the reader's language: it is the one report text that is never sent, and its
    /// sentence is for the user, who saw it in English in every language before. The rest is a report like any other, and the
    /// box shows the sentence as it is written, without <c>\u</c> escapes, Hebrew's direction marks included.
    /// </summary>
    [Fact]
    public void Example_SpeaksTheInterfaceLanguage()
    {
        var now = new DateTimeOffset(2026, 12, 23, 16, 5, 3, 123, TimeSpan.FromHours(2));
        string before = UiText.Language;
        try
        {
            UiText.Language = UiText.EnglishTag;
            var english = ErrorReportBuilder.Example(StoreStamp, now);
            Assert.Equal("This is an example. A real report has the error's own message here.", english.Message);
            Assert.Contains("\"occurred\": \"2026-12-23T14:05:03Z\"", english.ToBodyText("0123456789abcdef", ErrorReportSending.Manual), StringComparison.Ordinal);
            foreach (var language in UiText.Languages.Where(language => language.Tag != UiText.EnglishTag))
            {
                UiText.Language = language.Tag;
                var example = ErrorReportBuilder.Example(StoreStamp, now);
                Assert.True(example.Message != english.Message, $"{language.Tag}: the example is in English");
                Assert.Equal(english with { Message = example.Message }, example);
                string shown = example.ToBodyText("0123456789abcdef", ErrorReportSending.Manual);
                Assert.Contains(example.Message, shown, StringComparison.Ordinal);
                Assert.DoesNotContain("\\u", shown, StringComparison.Ordinal);
            }
        }
        finally
        {
            UiText.Language = before;
        }

        Assert.Throws<ArgumentNullException>(() => ErrorReportBuilder.Example(null!, now));
    }

    /// <summary>
    /// The body has the Worker's fields, in the order the window shows them, with the time in UTC to the second and the error
    /// as an object of its own.
    /// </summary>
    [Fact]
    public void ToBodyText_HasTheWorkersFields_InTheirOrder()
    {
        var report = new ErrorReport(ErrorReportKind.Crash, new DateTimeOffset(2026, 12, 14, 16, 5, 3, 123, TimeSpan.FromHours(2)), StoreStamp, "System.InvalidOperationException", "Bad state.", "   at A.B.C()");

        string text = report.ToBodyText("0123456789abcdef", ErrorReportSending.Manual);
        using var document = JsonDocument.Parse(text);
        var names = document.RootElement.EnumerateObject().Select(p => p.Name).ToArray();

        Assert.Equal(["app", "version", "package_version", "edition", "kind", "occurred", "os", "arch", "install", "consent", "error"], names);
        var root = document.RootElement;
        Assert.Equal("BetterClipboard", root.GetProperty("app").GetString());
        Assert.Equal("1.2.16.0", root.GetProperty("package_version").GetString());
        Assert.Equal("store", root.GetProperty("edition").GetString());
        Assert.Equal("crash", root.GetProperty("kind").GetString());
        Assert.Equal("2026-12-14T14:05:03Z", root.GetProperty("occurred").GetString());
        Assert.Equal("manual", root.GetProperty("consent").GetString());
        var error = root.GetProperty("error");
        Assert.Equal(["type", "message", "stack"], error.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal("System.InvalidOperationException", error.GetProperty("type").GetString());

        // What the window shows is what is sent: the same bytes, indented with \n line ends.
        Assert.Equal(Encoding.UTF8.GetBytes(text), report.ToBody("0123456789abcdef", ErrorReportSending.Manual));
        Assert.DoesNotContain("\r", text, StringComparison.Ordinal);
        Assert.Contains("\n  \"app\": \"BetterClipboard\"", text, StringComparison.Ordinal);
    }

    /// <summary>A copy that is not packaged sends no package version, and a send without an id sends no <c>install</c>; "automatic" says so.</summary>
    [Fact]
    public void ToBodyText_LeavesOutWhatIsNotThere()
    {
        var report = new ErrorReport(ErrorReportKind.Freeze, DateTimeOffset.UnixEpoch.AddYears(56), InstallerStamp, string.Empty, "Stuck.", string.Empty);

        using var document = JsonDocument.Parse(report.ToBodyText(install: null, ErrorReportSending.Automatic));
        var root = document.RootElement;
        Assert.False(root.TryGetProperty("package_version", out _));
        Assert.False(root.TryGetProperty("install", out _));
        Assert.Equal("automatic", root.GetProperty("consent").GetString());
        Assert.Equal("freeze", root.GetProperty("kind").GetString());
        Assert.Equal("0.2.16-dev.3", root.GetProperty("version").GetString());
    }

    /// <summary>
    /// The text a person reads keeps apostrophes and angle brackets as they are (relaxed escaping), while quotes and line
    /// breaks are still escaped, so the JSON stays valid and reads back the same.
    /// </summary>
    [Fact]
    public void ToBodyText_ReadsAsWritten()
    {
        var report = new ErrorReport(ErrorReportKind.Crash, TestData.Now, StoreStamp, "System.Exception", "It's <here> \"quoted\"\nline two", "   at A.B()");

        string text = report.ToBodyText("0123456789abcdef", ErrorReportSending.Manual);

        Assert.Contains("It's <here> \\\"quoted\\\"\\nline two", text, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(text);
        Assert.Equal("It's <here> \"quoted\"\nline two", document.RootElement.GetProperty("error").GetProperty("message").GetString());
    }

    /// <summary>
    /// The user's note (the window's "What were you doing?" box) goes as the top-level <c>note</c>, right before the error,
    /// with WinUI's lone <c>\r</c> line ends as <c>\n</c> and without the blanks around it; a blank note sends none, so a
    /// report nobody wrote about looks exactly as before.
    /// </summary>
    [Fact]
    public void ToBodyText_CarriesTheUsersNote_BeforeTheError()
    {
        var report = new ErrorReport(ErrorReportKind.Crash, TestData.Now, StoreStamp, "System.Exception", "BC-TEST", "   at A.B()")
        {
            Note = "  BC-TEST: I pasted a picture\rinto Word.\r\n",
        };

        using var document = JsonDocument.Parse(report.ToBodyText("0123456789abcdef", ErrorReportSending.Manual));
        var names = document.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.Equal(["app", "version", "package_version", "edition", "kind", "occurred", "os", "arch", "install", "consent", "note", "error"], names);
        Assert.Equal("BC-TEST: I pasted a picture\ninto Word.", document.RootElement.GetProperty("note").GetString());

        using var blank = JsonDocument.Parse((report with { Note = " \r\n " }).ToBodyText(null, ErrorReportSending.Automatic));
        Assert.False(blank.RootElement.TryGetProperty("note", out _));
    }

    /// <summary>
    /// The note is kept in the report's file too (a report the user approved, whose sending failed, goes later with it),
    /// reads back as it was sent, and is cut at the Worker's limit, never inside a surrogate pair.
    /// </summary>
    [Fact]
    public void Note_IsKeptInTheFile_AndCutAtTheWorkersLimit()
    {
        var report = new ErrorReport(ErrorReportKind.Freeze, new DateTimeOffset(2026, 12, 21, 18, 0, 0, TimeSpan.Zero), InstallerStamp, string.Empty, "Stuck.", string.Empty)
        {
            Note = "BC-TEST: line one\nline two",
        };
        Assert.Equal(report, ErrorReport.TryParse(report.ToFileText()));

        var longNote = report with { Note = new string('n', ErrorReport.MaxNote - 1) + "😀tail" };
        string kept = ErrorReport.TryParse(longNote.ToFileText())!.Note;
        Assert.Equal(ErrorReport.MaxNote - 1, kept.Length);
        Assert.False(char.IsHighSurrogate(kept[^1]));
        Assert.Equal(kept, ErrorReport.NoteAsSent(kept));
    }

    /// <summary>The file keeps everything but what is only known when it is sent, and reads back to the same report.</summary>
    [Fact]
    public void ToFileText_RoundTrips_WithoutInstallOrConsent()
    {
        var report = new ErrorReport(ErrorReportKind.Crash, new DateTimeOffset(2026, 12, 14, 14, 5, 3, TimeSpan.Zero), StoreStamp, "System.IO.IOException", "Disk.", "   at A.B()\n   at C.D()");

        string text = report.ToFileText();
        Assert.DoesNotContain("\"install\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"consent\"", text, StringComparison.Ordinal);
        Assert.Equal(report, ErrorReport.TryParse(text));
    }

    /// <summary>Text that is not a report of this app, or misses what makes one, reads as nothing (the folder deletes it).</summary>
    /// <param name="json">The text.</param>
    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"app\":\"Other\",\"version\":\"1.0.0\",\"edition\":\"store\",\"kind\":\"crash\",\"occurred\":\"2026-12-14T14:05:03Z\"}")]
    [InlineData("{\"app\":\"BetterClipboard\",\"version\":\"1.0.0\",\"edition\":\"store\",\"kind\":\"boom\",\"occurred\":\"2026-12-14T14:05:03Z\"}")]
    [InlineData("{\"app\":\"BetterClipboard\",\"edition\":\"store\",\"kind\":\"crash\",\"occurred\":\"2026-12-14T14:05:03Z\"}")]
    [InlineData("{\"app\":\"BetterClipboard\",\"version\":\"1.0.0\",\"edition\":\"msi\",\"kind\":\"crash\",\"occurred\":\"2026-12-14T14:05:03Z\"}")]
    [InlineData("{\"app\":\"BetterClipboard\",\"version\":\"1.0.0\",\"edition\":\"store\",\"kind\":\"crash\",\"occurred\":\"yesterday\"}")]
    [InlineData("{\"app\":\"BetterClipboard\",\"version\":\"1.0.0\",\"edition\":\"store\",\"kind\":\"crash\",\"occurred\":\"2026-12-14T14:05:03Z\"")]
    public void TryParse_RefusesWhatIsNotAReport(string json) => Assert.Null(ErrorReport.TryParse(json));

    /// <summary>
    /// Message and stack are cut at the Worker's limits, so what is shown is what is kept there, and never inside a
    /// surrogate pair (half an emoji would be replaced on the way).
    /// </summary>
    [Fact]
    public void Body_CutsAtTheWorkersLimits_NeverInsideAPair()
    {
        string message = new string('m', ErrorReport.MaxMessage - 1) + "😀tail";
        string stack = new string('s', ErrorReport.MaxStack + 100);
        var report = new ErrorReport(ErrorReportKind.Crash, TestData.Now, StoreStamp, "System.Exception", message, stack);

        using var document = JsonDocument.Parse(report.ToBodyText(null, ErrorReportSending.Manual));
        var error = document.RootElement.GetProperty("error");
        string sentMessage = error.GetProperty("message").GetString()!;
        Assert.Equal(ErrorReport.MaxMessage - 1, sentMessage.Length);
        Assert.False(char.IsHighSurrogate(sentMessage[^1]));
        Assert.Equal(ErrorReport.MaxStack, error.GetProperty("stack").GetString()!.Length);
    }

    /// <summary>
    /// A report of a .NET exception keeps its type, its message and its stack, followed by its inner exceptions', and every
    /// frame line is one the Worker's pattern reads (its signature is made of the first five).
    /// </summary>
    /// <exception cref="System.Diagnostics.UnreachableException">The thrower returned instead of throwing (a broken test helper).</exception>
    [Fact]
    public void FromException_KeepsTheChain_InFramesTheWorkerReads()
    {
        Exception caught;
        try
        {
            Thrower.Outer();
            throw new System.Diagnostics.UnreachableException();
        }
        catch (InvalidOperationException ex)
        {
            caught = ex;
        }

        var report = ErrorReportBuilder.FromException(caught, StoreStamp, TestData.Now);

        Assert.Equal(ErrorReportKind.Crash, report.Kind);
        Assert.Equal("System.InvalidOperationException", report.ErrorType);
        Assert.Equal("outer failed", report.Message);
        Assert.Contains("   --- Caused by: System.IO.IOException: inner failed ---", report.Stack, StringComparison.Ordinal);
        var frames = report.Stack.Split('\n').Select(line => WorkerFrame.Match(line)).Where(m => m.Success).Select(m => m.Groups[1].Value).ToList();
        Assert.Contains(frames, frame => frame.EndsWith("Thrower.Outer", StringComparison.Ordinal));
        Assert.Contains(frames, frame => frame.EndsWith("Thrower.Inner", StringComparison.Ordinal));

        // The outer exception's frames come first: the Worker names the error by them.
        Assert.EndsWith("Thrower.Outer", frames[0], StringComparison.Ordinal);
        Assert.Matches(WorkerType, report.ErrorType);
    }

    /// <summary>
    /// The signature the Worker and opensource-monitors compute from a report (its type and first five frames) is the test
    /// vector both share, for a stack in the form the app writes.
    /// </summary>
    [Fact]
    public void Signature_OfTheAppsStackForm_MatchesTheWorkersVector()
    {
        // The vector in opensource-monitors' and the Worker's tests (cloudflare/bc-reports/test/worker.test.mjs, STACK).
        const string Type = "System.NullReferenceException";
        const string Stack = "   at BetterClipboard.Core.History.ClipboardHistory.Add(ClipEntry entry)\n"
            + "   at BetterClipboard.App.AppController.OnClipboardChanged(Object sender, EventArgs e)\n"
            + "   at System.Threading.Tasks.Task.Run()";
        Assert.Equal("8e8859eead27f286", Signature(Type, Stack));

        // The file and line a debug build adds after a frame change nothing: the frame is the name before "(".
        Assert.Equal("8e8859eead27f286", Signature(Type, Stack.Replace("(ClipEntry entry)", "(ClipEntry entry) in C:\\src\\History.cs:line 12", StringComparison.Ordinal)));
    }

    /// <summary>The Worker's signature of a report: SHA-256 of its type and first five frames, 16 hex digits.</summary>
    /// <param name="type">The error's type.</param>
    /// <param name="stack">The stack.</param>
    /// <returns>The signature.</returns>
    private static string Signature(string type, string stack)
    {
        var frames = stack.Split('\n').Select(line => WorkerFrame.Match(line)).Where(m => m.Success).Select(m => m.Groups[1].Value).Take(5);
        string text = $"{type}\n{string.Join("\n", frames)}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
    }

    /// <summary>A generic type's name carries no assembly names (which hold "=", refused by the Worker); a nested one keeps its "+".</summary>
    [Fact]
    public void TypeNameOf_GivesNamesTheWorkerTakes()
    {
        Assert.Equal("System.Collections.Generic.List`1", ErrorReportBuilder.TypeNameOf(typeof(List<int>)));
        Assert.Equal("BetterClipboard.Core.Tests.ErrorReportTests+Thrower", ErrorReportBuilder.TypeNameOf(typeof(Thrower)));
        Assert.Matches(WorkerType, ErrorReportBuilder.TypeNameOf(typeof(Dictionary<string, List<int>>)));
        Assert.False(ErrorReportBuilder.IsTypeName("Name=Value"));
        Assert.False(ErrorReportBuilder.IsTypeName("9Starts"));
        Assert.False(ErrorReportBuilder.IsTypeName("Ünicode"));
    }

    /// <summary>
    /// A native fault is named by Windows' status for the codes BetterClipboard has met, and by its number otherwise; both
    /// are names the Worker takes, and the message says the code.
    /// </summary>
    /// <param name="code">The exit code.</param>
    /// <param name="name">The name.</param>
    [Theory]
    [InlineData(0xC000027Bu, "STATUS_STOWED_EXCEPTION")]
    [InlineData(0xC0000005u, "STATUS_ACCESS_VIOLATION")]
    [InlineData(0xC00000FDu, "STATUS_STACK_OVERFLOW")]
    [InlineData(0xE0434352u, "CLR_EXCEPTION")]
    [InlineData(0xC0000135u, "STATUS_DLL_NOT_FOUND")]
    [InlineData(0xC0001234u, "NTSTATUS_0xC0001234")]
    public void FromExitCode_NamesTheFault(uint code, string name)
    {
        var report = ErrorReportBuilder.FromExitCode(code, StoreStamp, TestData.Now);

        Assert.Equal(ErrorReportKind.Crash, report.Kind);
        Assert.Equal(name, report.ErrorType);
        Assert.Matches(WorkerType, report.ErrorType);
        Assert.Contains($"0x{code:X8}", report.Message, StringComparison.Ordinal);
        Assert.Empty(report.Stack);
    }

    /// <summary>
    /// A freeze's report has no type of its own, says how long the app went without answering, and carries the UI thread's
    /// stack, or why it could not be read.
    /// </summary>
    [Fact]
    public void FromFreeze_SaysWhereOrWhyNot()
    {
        var withStack = ErrorReportBuilder.FromFreeze("   at A.Wait()\n   [Runtime]", problem: null, TimeSpan.FromSeconds(61.4), StoreStamp, TestData.Now);
        Assert.Equal(ErrorReportKind.Freeze, withStack.Kind);
        Assert.Empty(withStack.ErrorType);
        Assert.Contains("stopped responding for 61 s", withStack.Message, StringComparison.Ordinal);
        Assert.Contains("UI thread's at that moment", withStack.Message, StringComparison.Ordinal);
        Assert.Equal("   at A.Wait()\n   [Runtime]", withStack.Stack);

        // A runtime frame ("[Name]") is no frame for the Worker's signature: only managed methods name the freeze.
        Assert.Single(withStack.Stack.Split('\n'), line => WorkerFrame.IsMatch(line));

        var without = ErrorReportBuilder.FromFreeze(stack: null, "the app's process could not be opened (error 5).", TimeSpan.FromSeconds(60), StoreStamp, TestData.Now);
        Assert.Empty(without.Stack);
        Assert.EndsWith("could not be read: the app's process could not be opened (error 5).", without.Message, StringComparison.Ordinal);
    }

    /// <summary>Throws a chain: an <see cref="InvalidOperationException"/> around an <see cref="IOException"/>, each from a method of its own.</summary>
    internal static class Thrower
    {
        /// <summary>Throws the outer exception, with the inner one inside.</summary>
        /// <exception cref="InvalidOperationException">Always.</exception>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void Outer()
        {
            try
            {
                Inner();
            }
            catch (IOException ex)
            {
                throw new InvalidOperationException("outer failed", ex);
            }
        }

        /// <summary>Throws the inner exception.</summary>
        /// <exception cref="IOException">Always.</exception>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void Inner() => throw new IOException("inner failed");
    }
}

/// <summary>
/// Tests for the answer about error reports (<see cref="ErrorReportChoice"/>, <see cref="AppSettings.ErrorReports"/>) and
/// the installer's <c>--set-error-reports</c> (<see cref="ErrorReportSetupCommand"/>), CLAUDE.md §2.86.
/// </summary>
public sealed class ErrorReportChoiceTests : IDisposable
{
    private readonly TempDirectory temp = TestData.NewTempDirectory();

    /// <summary>Deletes the temp directory.</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>
    /// The stored answer reads leniently; a word this version does not know is "Don't send" (sends and asks nothing),
    /// never the question again; nothing stored is "not asked".
    /// </summary>
    /// <param name="stored">The stored value.</param>
    /// <param name="expected">The answer.</param>
    [Theory]
    [InlineData(null, ErrorReportConsent.NotAsked)]
    [InlineData("", ErrorReportConsent.NotAsked)]
    [InlineData("  ", ErrorReportConsent.NotAsked)]
    [InlineData("off", ErrorReportConsent.Off)]
    [InlineData("later", ErrorReportConsent.Later)]
    [InlineData(" LATER ", ErrorReportConsent.Later)]
    [InlineData("ask", ErrorReportConsent.Ask)]
    [InlineData(" Automatic ", ErrorReportConsent.Automatic)]
    [InlineData("weekly", ErrorReportConsent.Off)]
    public void Parse_IsLenient_AndSafe(string? stored, ErrorReportConsent expected) =>
        Assert.Equal(expected, ErrorReportChoice.Parse(stored));

    /// <summary>Every answer but "not asked" has a name that reads back to it; only "Don't send" keeps no reports.</summary>
    [Fact]
    public void Names_RoundTrip_AndOnlyOffKeepsNothing()
    {
        foreach (var consent in Enum.GetValues<ErrorReportConsent>())
        {
            Assert.Equal(consent, ErrorReportChoice.Parse(ErrorReportChoice.NameOf(consent)));
            Assert.Equal(consent != ErrorReportConsent.Off, ErrorReportChoice.KeepsReports(consent));
        }

        Assert.Null(ErrorReportChoice.NameOf(ErrorReportConsent.NotAsked));
    }

    /// <summary>
    /// The crash watcher is replaced exactly when an answer starts or stops keeping reports: a "Don't send" in the question
    /// (from "not asked") or in Settings, and a "yes" after it; never between the answers that all keep them.
    /// </summary>
    /// <param name="before">The answer until now.</param>
    /// <param name="after">The new answer.</param>
    /// <param name="changes">Whether keeping changes.</param>
    [Theory]
    [InlineData(ErrorReportConsent.NotAsked, ErrorReportConsent.Off, true)]
    [InlineData(ErrorReportConsent.Later, ErrorReportConsent.Off, true)]
    [InlineData(ErrorReportConsent.NotAsked, ErrorReportConsent.Later, false)]
    [InlineData(ErrorReportConsent.Later, ErrorReportConsent.Ask, false)]
    [InlineData(ErrorReportConsent.Ask, ErrorReportConsent.Off, true)]
    [InlineData(ErrorReportConsent.Automatic, ErrorReportConsent.Off, true)]
    [InlineData(ErrorReportConsent.Off, ErrorReportConsent.Ask, true)]
    [InlineData(ErrorReportConsent.Off, ErrorReportConsent.Automatic, true)]
    [InlineData(ErrorReportConsent.NotAsked, ErrorReportConsent.Ask, false)]
    [InlineData(ErrorReportConsent.NotAsked, ErrorReportConsent.Automatic, false)]
    [InlineData(ErrorReportConsent.Ask, ErrorReportConsent.Automatic, false)]
    [InlineData(ErrorReportConsent.Automatic, ErrorReportConsent.Ask, false)]
    [InlineData(ErrorReportConsent.Off, ErrorReportConsent.Off, false)]
    public void ChangesKeeping_OnlyWhenReportsStartOrStopBeingKept(ErrorReportConsent before, ErrorReportConsent after, bool changes) =>
        Assert.Equal(changes, ErrorReportChoice.ChangesKeeping(before, after));

    /// <summary>
    /// A launch by hand (the Start menu, a second launch, and the Microsoft Store edition's notification, whose click Windows
    /// turns into a launch) opens the error-report window instead of Settings while reports wait for the user's answer under
    /// "Ask each time" or "Not now", or while that window is open already; Settings otherwise, as before. The review of
    /// 2026-12-21: the Store edition's notification opened Settings, so its report could not be reached.
    /// </summary>
    /// <param name="consent">The answer in force.</param>
    /// <param name="waiting">How many kept reports wait for the user's answer.</param>
    /// <param name="windowOpen">Whether the error-report window shows.</param>
    /// <param name="opensReports">Whether the launch opens the reports.</param>
    [Theory]
    [InlineData(ErrorReportConsent.Ask, 1, false, true)]
    [InlineData(ErrorReportConsent.Ask, 2, false, true)]
    [InlineData(ErrorReportConsent.Ask, 0, false, false)]
    [InlineData(ErrorReportConsent.Later, 1, false, true)]
    [InlineData(ErrorReportConsent.Later, 0, false, false)]
    [InlineData(ErrorReportConsent.Automatic, 2, false, false)]
    [InlineData(ErrorReportConsent.Off, 0, false, false)]
    [InlineData(ErrorReportConsent.NotAsked, 2, false, false)]
    [InlineData(ErrorReportConsent.NotAsked, 0, true, true)]
    [InlineData(ErrorReportConsent.Ask, 0, true, true)]
    public void LaunchByHand_OpensWaitingReports(ErrorReportConsent consent, int waiting, bool windowOpen, bool opensReports) =>
        Assert.Equal(opensReports, ErrorReportChoice.LaunchOpensReports(consent, waiting, windowOpen));

    /// <summary>
    /// After the crash watcher starts BetterClipboard again, the failure's notification waits ten seconds: a copy that fails
    /// again within them (a crash loop) never shows one, so it never leaves one behind. Windows 11 keeps a crashed copy's
    /// notification on screen, orphaned: its click reaches no one and every newer notification waits behind it (measured
    /// 2026-12-21). Any other start notifies at once (the owner's "Option for the crash case - do it", 2026-12-22).
    /// </summary>
    /// <param name="startedAgain">Whether the crash watcher started this copy again after a crash or a freeze.</param>
    /// <param name="seconds">The wait expected.</param>
    [Theory]
    [InlineData(true, 10)]
    [InlineData(false, 0)]
    public void FailureNotification_WaitsAfterACrashWatchersRestartOnly(bool startedAgain, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), ErrorReportChoice.NotifyDelay(startedAgain));

    /// <summary>
    /// What may leave this PC, by the answer in force: everything under "Automatically", only what the user sent under "Ask
    /// each time" and "Not now", nothing otherwise, also while the question was never answered.
    /// </summary>
    /// <param name="consent">The answer.</param>
    /// <param name="sending">How the report would go.</param>
    /// <param name="may">Whether it may.</param>
    [Theory]
    [InlineData(ErrorReportConsent.NotAsked, ErrorReportSending.Automatic, false)]
    [InlineData(ErrorReportConsent.NotAsked, ErrorReportSending.Manual, false)]
    [InlineData(ErrorReportConsent.Off, ErrorReportSending.Automatic, false)]
    [InlineData(ErrorReportConsent.Off, ErrorReportSending.Manual, false)]
    [InlineData(ErrorReportConsent.Ask, ErrorReportSending.Automatic, false)]
    [InlineData(ErrorReportConsent.Ask, ErrorReportSending.Manual, true)]
    [InlineData(ErrorReportConsent.Later, ErrorReportSending.Automatic, false)]
    [InlineData(ErrorReportConsent.Later, ErrorReportSending.Manual, true)]
    [InlineData(ErrorReportConsent.Automatic, ErrorReportSending.Automatic, true)]
    [InlineData(ErrorReportConsent.Automatic, ErrorReportSending.Manual, true)]
    public void MaySend_FollowsTheAnswer(ErrorReportConsent consent, ErrorReportSending sending, bool may) =>
        Assert.Equal(may, ErrorReportChoice.MaySend(consent, sending));

    /// <summary>
    /// Closing the window is the safe answer of its step: "Not now" for the question, "Don't send" for a failure, then "Ask
    /// each time". Never "Don't ask again", which has a button of its own (the owner, 2026-12-23). Closing a failure's window
    /// while it sends does not take the "Send" back, so a report that could not go just then is not deleted.
    /// </summary>
    /// <param name="mode">Why the window is open.</param>
    /// <param name="secondStep">Whether it is at its second step.</param>
    /// <param name="sendPressed">Whether "Send" was pressed.</param>
    /// <param name="consent">The answer to save.</param>
    /// <param name="sent">Whether the reports shown count as sent.</param>
    [Theory]
    [InlineData(ErrorReportWindowMode.Question, false, false, ErrorReportConsent.Later, false)]
    [InlineData(ErrorReportWindowMode.Question, true, false, ErrorReportConsent.Ask, true)]
    [InlineData(ErrorReportWindowMode.Failure, false, false, null, false)]
    [InlineData(ErrorReportWindowMode.Failure, false, true, null, true)]
    [InlineData(ErrorReportWindowMode.Failure, true, true, ErrorReportConsent.Ask, true)]
    public void SafeAnswer_IsTheStepsOwn(ErrorReportWindowMode mode, bool secondStep, bool sendPressed, ErrorReportConsent? consent, bool sent) =>
        Assert.Equal(new ErrorReportAnswer(consent, sent, "BC-TEST"), ErrorReportChoice.SafeAnswer(mode, secondStep, sendPressed, "BC-TEST"));

    /// <summary>
    /// An open window goes when Settings answered for it: the question with any answer, a failure's report with "Don't send"
    /// (which deleted what it shows), and a failure's second step once "Automatically, or ask each time?" is answered: left
    /// open, closing it would save "Ask each time" over the "Automatically" the user just chose.
    /// </summary>
    /// <param name="mode">Why the window is open.</param>
    /// <param name="secondStep">Whether it is at its second step.</param>
    /// <param name="consent">The answer now.</param>
    /// <param name="closes">Whether it closes.</param>
    [Theory]
    [InlineData(ErrorReportWindowMode.Question, false, ErrorReportConsent.NotAsked, false)]
    [InlineData(ErrorReportWindowMode.Question, false, ErrorReportConsent.Off, true)]
    [InlineData(ErrorReportWindowMode.Question, false, ErrorReportConsent.Ask, true)]
    [InlineData(ErrorReportWindowMode.Question, false, ErrorReportConsent.Automatic, true)]
    [InlineData(ErrorReportWindowMode.Question, true, ErrorReportConsent.NotAsked, false)]
    [InlineData(ErrorReportWindowMode.Question, true, ErrorReportConsent.Ask, true)]
    [InlineData(ErrorReportWindowMode.Failure, false, ErrorReportConsent.Off, true)]
    [InlineData(ErrorReportWindowMode.Failure, false, ErrorReportConsent.Later, false)]
    [InlineData(ErrorReportWindowMode.Failure, false, ErrorReportConsent.Ask, false)]
    [InlineData(ErrorReportWindowMode.Failure, false, ErrorReportConsent.Automatic, false)]
    [InlineData(ErrorReportWindowMode.Failure, true, ErrorReportConsent.Later, false)]
    [InlineData(ErrorReportWindowMode.Failure, true, ErrorReportConsent.Off, true)]
    [InlineData(ErrorReportWindowMode.Failure, true, ErrorReportConsent.Ask, true)]
    [InlineData(ErrorReportWindowMode.Failure, true, ErrorReportConsent.Automatic, true)]
    public void ClosesWindow_WhenSettingsAnswered(ErrorReportWindowMode mode, bool secondStep, ErrorReportConsent consent, bool closes) =>
        Assert.Equal(closes, ErrorReportChoice.ClosesWindow(mode, secondStep, consent));

    /// <summary>
    /// "Not now" is "Ask each time" from the next failure on: every report waits for the user's "Send". The one difference is
    /// that "Automatically, or ask each time?" is still open.
    /// </summary>
    /// <param name="consent">The answer in force.</param>
    /// <param name="eachTime">Whether every report is asked about.</param>
    /// <param name="aboutAutomatic">Whether the window's second step is still to be asked.</param>
    [Theory]
    [InlineData(ErrorReportConsent.NotAsked, false, false)]
    [InlineData(ErrorReportConsent.Off, false, false)]
    [InlineData(ErrorReportConsent.Later, true, true)]
    [InlineData(ErrorReportConsent.Ask, true, false)]
    [InlineData(ErrorReportConsent.Automatic, false, false)]
    public void NotNow_AsksLikeAskEachTime_AndLeavesTheSecondStepOpen(ErrorReportConsent consent, bool eachTime, bool aboutAutomatic)
    {
        Assert.Equal(eachTime, ErrorReportChoice.AsksEachTime(consent));
        Assert.Equal(aboutAutomatic, ErrorReportChoice.AsksAboutAutomatic(consent));
    }

    /// <summary>
    /// The second step never comes again once it was answered (the owner, 2026-12-23: "the 2nd dialog never shows again after
    /// answer"): whichever way it ended, closing it included, what is saved then does not ask it. It used to come after every
    /// report sent under "Ask each time".
    /// </summary>
    /// <param name="mode">The window it was asked in.</param>
    [Theory]
    [InlineData(ErrorReportWindowMode.Question)]
    [InlineData(ErrorReportWindowMode.Failure)]
    public void SecondStep_IsAskedOnce(ErrorReportWindowMode mode)
    {
        // Put off first, so it is open.
        Assert.True(ErrorReportChoice.AsksAboutAutomatic(ErrorReportChoice.Parse(ErrorReportChoice.LaterName)));

        // "Ask each time", Esc and the close button are one answer; "Automatically" is the other. As the settings keep them.
        var closed = Assert.NotNull(ErrorReportChoice.SafeAnswer(mode, secondStep: true, sendPressed: true, string.Empty).Consent);
        foreach (var consent in new[] { closed, ErrorReportConsent.Automatic })
        {
            var saved = (new AppSettings() with { ErrorReports = ErrorReportChoice.NameOf(consent) }).Normalize();
            Assert.False(ErrorReportChoice.AsksAboutAutomatic(ErrorReportChoice.Parse(saved.ErrorReports)));
        }
    }

    /// <summary>An install id is 16 lowercase hexadecimal digits, new each time; anything else is not one.</summary>
    [Fact]
    public void InstallIds_AreRandomHex()
    {
        string first = ErrorReportChoice.NewInstallId();
        Assert.True(ErrorReportChoice.IsInstallId(first));
        Assert.NotEqual(first, ErrorReportChoice.NewInstallId());
        Assert.False(ErrorReportChoice.IsInstallId("0123456789ABCDEF"));
        Assert.False(ErrorReportChoice.IsInstallId("0123456789abcde"));
        Assert.False(ErrorReportChoice.IsInstallId("0123456789abcdef\n"));
        Assert.False(ErrorReportChoice.IsInstallId(null));
    }

    /// <summary>The settings file keeps one spelling of the answer, turns an unknown word into "off", and drops an id that is not one.</summary>
    [Fact]
    public void Settings_Normalize_TheAnswerAndTheId()
    {
        Assert.Null(new AppSettings().Normalize().ErrorReports);
        Assert.Equal("automatic", (new AppSettings() with { ErrorReports = "Automatic" }).Normalize().ErrorReports);
        Assert.Equal("later", (new AppSettings() with { ErrorReports = " Later" }).Normalize().ErrorReports);
        Assert.Equal("off", (new AppSettings() with { ErrorReports = "sometimes" }).Normalize().ErrorReports);
        Assert.Null((new AppSettings() with { ErrorReportsInstallId = "nope" }).Normalize().ErrorReportsInstallId);
        Assert.Equal("0123456789abcdef", (new AppSettings() with { ErrorReportsInstallId = "0123456789abcdef" }).Normalize().ErrorReportsInstallId);
    }

    /// <summary>The answer and the id survive a save and a load of the settings file.</summary>
    [Fact]
    public void Settings_KeepTheAnswer_AcrossASave()
    {
        string path = Path.Combine(temp.Path, "settings.json");
        var store = new SettingsStore(path);
        store.Load();
        store.Update(s => s with { ErrorReports = "ask", ErrorReportsInstallId = "00112233aabbccdd" });

        var again = new SettingsStore(path);
        again.Load();
        Assert.Equal("ask", again.Current.ErrorReports);
        Assert.Equal("00112233aabbccdd", again.Current.ErrorReportsInstallId);
    }

    /// <summary>The installer's command saves each of the three words, in any case, and says what it saved.</summary>
    /// <param name="word">The word as given.</param>
    /// <param name="saved">What is saved.</param>
    [Theory]
    [InlineData("off", "off")]
    [InlineData("ASK", "ask")]
    [InlineData("Automatic", "automatic")]
    public void SetupCommand_SavesTheAnswer(string word, string saved)
    {
        string path = Path.Combine(temp.Path, "settings.json");
        var output = new StringWriter();

        Assert.Equal(ErrorReportSetupCommand.ExitOk, ErrorReportSetupCommand.Run(["--set-error-reports", word], output, path, () => false));
        Assert.Equal($"error-reports: {saved}", output.ToString().Trim());
        var store = new SettingsStore(path);
        store.Load();
        Assert.Equal(saved, store.Current.ErrorReports);
    }

    /// <summary>
    /// The command refuses what is not one of its words (never reading a typo as "off"; "later" is the window's own answer,
    /// not an installer's), and saves nothing while the app runs (it would overwrite the file).
    /// </summary>
    [Fact]
    public void SetupCommand_RefusesTyposAndARunningApp()
    {
        string path = Path.Combine(temp.Path, "settings.json");
        var output = new StringWriter();

        Assert.Equal(ErrorReportSetupCommand.ExitInvalid, ErrorReportSetupCommand.Run(["--set-error-reports", "of"], output, path, () => false));
        Assert.Equal(ErrorReportSetupCommand.ExitInvalid, ErrorReportSetupCommand.Run(["--set-error-reports", "later"], output, path, () => false));
        Assert.Equal(ErrorReportSetupCommand.ExitInvalid, ErrorReportSetupCommand.Run(["--set-error-reports"], output, path, () => false));
        Assert.Equal(ErrorReportSetupCommand.ExitAppRunning, ErrorReportSetupCommand.Run(["--set-error-reports", "off"], output, path, () => true));
        Assert.False(File.Exists(path));
        Assert.True(ErrorReportSetupCommand.Matches(["--SET-ERROR-REPORTS", "off"]));
        Assert.False(ErrorReportSetupCommand.Matches(["--set-update-check", "off"]));
    }

    /// <summary>
    /// The silent restart never happens while the question would be asked (a new process would show a window), and waits
    /// while the error-report window is open.
    /// </summary>
    [Fact]
    public void SilentRestart_WaitsForTheQuestion()
    {
        var quiet = new SilentRestartState
        {
            SettingsUsed = true,
            SinceSettingsClosed = TimeSpan.FromMinutes(5),
            SinceInput = TimeSpan.FromMinutes(5),
        };
        Assert.Equal(SilentRestartDecision.Now, SilentRestartRules.Decide(quiet));
        Assert.Equal(SilentRestartDecision.NotNeeded, SilentRestartRules.Decide(quiet with { ErrorReportQuestionWouldBeAsked = true }));
        Assert.Equal(SilentRestartDecision.Wait, SilentRestartRules.Decide(quiet with { ErrorReportWindowOpen = true }));
        Assert.Equal("the error report window is open", SilentRestartRules.WaitingFor(quiet with { ErrorReportWindowOpen = true }));
    }
}

/// <summary>
/// Tests for the reports kept on disk until the user decides (<see cref="ErrorReportFolder"/>, CLAUDE.md §2.86): written
/// whole, read back with their process, approved, deleted, and kept within their bounds.
/// </summary>
public sealed class ErrorReportFolderTests : IDisposable
{
    private readonly TempDirectory temp = TestData.NewTempDirectory();

    /// <summary>Deletes the temp directory.</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>A folder in the test's temp directory (not created until a report is saved).</summary>
    private ErrorReportFolder Folder => new(Path.Combine(temp.Path, ErrorReportFolder.DirectoryName));

    /// <summary>A saved report reads back as it was, with its process, not approved, oldest first; nothing temporary is left.</summary>
    [Fact]
    public void Save_ThenList_ReadsThemBack_OldestFirst()
    {
        var folder = Folder;
        var later = Report(TestData.Now.AddMinutes(5), ErrorReportKind.Freeze);
        var earlier = Report(TestData.Now, ErrorReportKind.Crash);
        folder.Save(later, 200);
        folder.Save(earlier, 100);

        var kept = folder.List();

        Assert.Equal([earlier, later], kept.Select(k => k.Report));
        Assert.Equal([100, 200], kept.Select(k => k.ProcessId));
        Assert.All(kept, k => Assert.False(k.Approved));
        Assert.Empty(Directory.GetFiles(folder.DirectoryPath, "*.tmp"));
    }

    /// <summary>A missing folder lists nothing and deletes nothing, without creating itself.</summary>
    [Fact]
    public void MissingFolder_IsEmpty()
    {
        var folder = Folder;
        Assert.Empty(folder.List());
        Assert.Equal(0, folder.DeleteAll());
        Assert.False(folder.HasReportOfProcess(1, TestData.Now));
        Assert.False(Directory.Exists(folder.DirectoryPath));
    }

    /// <summary>An approved report keeps its report under its new name; a deleted one is gone; "Don't send" deletes all.</summary>
    [Fact]
    public void Approve_Delete_AndDeleteAll()
    {
        var folder = Folder;
        var first = folder.Save(Report(TestData.Now, ErrorReportKind.Crash), 1);
        var second = folder.Save(Report(TestData.Now.AddSeconds(1), ErrorReportKind.Crash), 2);

        var approved = folder.Approve(first);
        Assert.True(approved.Approved);
        Assert.EndsWith(".approved.json", approved.Path, StringComparison.Ordinal);
        Assert.Equal(approved, folder.Approve(approved));
        Assert.Contains(folder.List(), k => k.ProcessId == 1 && k.Approved);

        Assert.True(folder.Delete(second));
        Assert.DoesNotContain(folder.List(), k => k.ProcessId == 2);
        Assert.Equal(1, folder.DeleteAll());
        Assert.Empty(folder.List());
    }

    /// <summary>
    /// A report the user sent with a note, whose sending failed, keeps the note when it is approved: the later start that
    /// sends it without asking sends the words the user wrote with it.
    /// </summary>
    [Fact]
    public void Approve_KeepsTheUsersNote()
    {
        var folder = Folder;
        var saved = folder.Save(Report(TestData.Now, ErrorReportKind.Crash), 3);

        var approved = folder.Approve(saved with { Report = saved.Report with { Note = "BC-TEST: what I was doing" } });

        var kept = Assert.Single(folder.List());
        Assert.True(kept.Approved);
        Assert.Equal(approved.Path, kept.Path);
        Assert.Equal("BC-TEST: what I was doing", kept.Report.Note);
        Assert.Empty(Directory.GetFiles(folder.DirectoryPath, "*.tmp"));
    }

    /// <summary>
    /// A report that was deleted meanwhile ("Don't send", or by hand) is not brought back by approving it, with a note or
    /// without: it used to be written again with the note in it.
    /// </summary>
    /// <param name="note">The user's note; empty for none.</param>
    [Theory]
    [InlineData("")]
    [InlineData("BC-TEST: private")]
    public void Approve_NeverBringsADeletedReportBack(string note)
    {
        var folder = Folder;
        var saved = folder.Save(Report(TestData.Now, ErrorReportKind.Crash), 3);
        folder.DeleteAll();

        var left = folder.Approve(saved with { Report = saved.Report with { Note = note } });

        Assert.False(left.Approved);
        Assert.Empty(Directory.GetFiles(folder.DirectoryPath));
    }

    /// <summary>
    /// Approving while "Don't send" deletes everything, on two threads: whichever comes first, nothing is left at the end.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Approve_WhileEverythingIsDeleted_LeavesNothing()
    {
        var folder = Folder;
        for (int i = 0; i < 150; i++)
        {
            var saved = folder.Save(Report(TestData.Now.AddSeconds(i), ErrorReportKind.Crash), 3);
            var noted = saved with { Report = saved.Report with { Note = "BC-TEST: private" } };
            using var together = new Barrier(2);
            await Task.WhenAll(
                Task.Run(() =>
                {
                    together.SignalAndWait();
                    folder.Approve(noted);
                }, TestContext.Current.CancellationToken),
                Task.Run(() =>
                {
                    together.SignalAndWait();
                    Thread.SpinWait(i * 200);
                    folder.DeleteAll();
                }, TestContext.Current.CancellationToken));

            Assert.Empty(Directory.GetFiles(folder.DirectoryPath));
        }
    }

    /// <summary>
    /// The note written over the question's example waits for the next report: kept as it would be sent, never read or
    /// pruned as a report, replaced by a newer one, removed by a blank one, and deleted with every report by "Don't send".
    /// </summary>
    [Fact]
    public void PendingNote_WaitsForTheNextReport()
    {
        var folder = Folder;
        Assert.Equal(string.Empty, folder.ReadNote());
        Assert.False(Directory.Exists(folder.DirectoryPath));

        Assert.True(folder.SaveNote(" BC-TEST: first\r\n"));
        Assert.Equal("BC-TEST: first", folder.ReadNote());
        Assert.True(folder.SaveNote("BC-TEST: second"));
        Assert.Equal("BC-TEST: second", folder.ReadNote());

        folder.Save(Report(TestData.Now, ErrorReportKind.Crash), 5);
        Assert.Single(folder.List());
        Assert.Equal(0, folder.Prune(TestData.Now));
        Assert.Equal("BC-TEST: second", folder.ReadNote());

        // "Don't send": the report is counted, and the note goes with it.
        Assert.Equal(1, folder.DeleteAll());
        Assert.Equal(string.Empty, folder.ReadNote());

        Assert.True(folder.SaveNote("BC-TEST: third"));
        Assert.True(folder.SaveNote("   "));
        Assert.Equal(string.Empty, folder.ReadNote());
        Assert.False(File.Exists(Path.Combine(folder.DirectoryPath, ErrorReportFolder.NoteFileName)));
        Assert.Empty(Directory.GetFiles(folder.DirectoryPath, "*.tmp"));
    }

    /// <summary>
    /// The crash watcher tells by the process and its start whether the app wrote a report of its own end: one of an older
    /// process that had the same id does not count.
    /// </summary>
    [Fact]
    public void HasReportOfProcess_CountsOnlyThatProcessSinceItsStart()
    {
        var folder = Folder;
        folder.Save(Report(TestData.Now, ErrorReportKind.Crash), 4242);

        Assert.True(folder.HasReportOfProcess(4242, TestData.Now.AddMinutes(-1)));
        Assert.False(folder.HasReportOfProcess(4242, TestData.Now.AddMinutes(1)));
        Assert.False(folder.HasReportOfProcess(4243, TestData.Now.AddMinutes(-1)));
    }

    /// <summary>A file that is not a report (torn, or written by hand) is deleted when the folder is read.</summary>
    [Fact]
    public void List_DeletesWhatIsNotAReport()
    {
        var folder = Folder;
        folder.Save(Report(TestData.Now, ErrorReportKind.Crash), 7);
        string torn = Path.Combine(folder.DirectoryPath, "20261214T140503.000Z-crash-8-abcd.json");
        File.WriteAllText(torn, "{\"app\":\"BetterClipboard\"");

        Assert.Single(folder.List());
        Assert.False(File.Exists(torn));
    }

    /// <summary>
    /// The folder stays within its bounds: reports older than 30 days go, the oldest beyond 20 go, and a temporary file a
    /// crash left an hour ago goes; a fresh temporary file (being written now) stays.
    /// </summary>
    [Fact]
    public void Prune_KeepsTheBounds()
    {
        var folder = Folder;
        var now = new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
        folder.Save(Report(now - ErrorReportFolder.MaxAge - TimeSpan.FromHours(1), ErrorReportKind.Crash), 1);
        for (int i = 0; i < ErrorReportFolder.MaxKept + 2; i++)
        {
            folder.Save(Report(now.AddMinutes(-i), ErrorReportKind.Crash), 100 + i);
        }

        string oldTemp = Path.Combine(folder.DirectoryPath, "stack-1-aabbccdd.tmp");
        string newTemp = Path.Combine(folder.DirectoryPath, "stack-2-aabbccdd.tmp");
        File.WriteAllText(oldTemp, "x");
        File.WriteAllText(newTemp, "x");
        File.SetLastWriteTimeUtc(oldTemp, now.UtcDateTime.AddHours(-2));
        File.SetLastWriteTimeUtc(newTemp, now.UtcDateTime);

        Assert.Equal(1 + 2 + 1, folder.Prune(now));
        var kept = folder.List();
        Assert.Equal(ErrorReportFolder.MaxKept, kept.Count);
        Assert.DoesNotContain(kept, k => k.ProcessId == 1);
        Assert.DoesNotContain(kept, k => k.ProcessId is 120 or 121);
        Assert.False(File.Exists(oldTemp));
        Assert.True(File.Exists(newTemp));
    }

    /// <summary>A report for these tests.</summary>
    /// <param name="at">When it happened.</param>
    /// <param name="kind">Crash or freeze.</param>
    /// <returns>The report.</returns>
    private static ErrorReport Report(DateTimeOffset at, ErrorReportKind kind) =>
        new(kind, at, ErrorReportTests.StoreStamp, kind == ErrorReportKind.Crash ? "System.Exception" : string.Empty, "BC-TEST", "   at BC.Test()");
}

/// <summary>
/// Tests for sending a report (<see cref="ErrorReportSender"/>, CLAUDE.md §2.86) against a stand-in for the network: the
/// request it makes, what each answer means, and where a copy sends at all.
/// </summary>
public sealed class ErrorReportSenderTests
{
    /// <summary>A report goes as a POST of exactly its body to <c>/v1/report</c>, as JSON, naming the app's version and nothing else of the user.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task Send_PostsTheBodyAsShown()
    {
        byte[]? posted = null;
        HttpMethod? method = null;
        string? contentType = null;
        var handler = new FakeHttpHandler
        {
            Respond = async (request, token) =>
            {
                method = request.Method;
                contentType = request.Content?.Headers.ContentType?.ToString();
                posted = await request.Content!.ReadAsByteArrayAsync(token);
                return Answer(202, "application/json");
            },
        };
        using var sender = new ErrorReportSender(new Uri("https://reports.example"), "0.2.16", handler);
        var report = new ErrorReport(ErrorReportKind.Crash, TestData.Now, ErrorReportTests.StoreStamp, "System.Exception", "BC-TEST", "   at A.B()");
        byte[] body = report.ToBody("0123456789abcdef", ErrorReportSending.Manual);

        Assert.Equal(ErrorReportSendResult.Sent, await sender.SendAsync(body, TestContext.Current.CancellationToken));

        var request = Assert.Single(handler.Requests);
        Assert.Equal(new Uri("https://reports.example/v1/report"), request.Url);
        Assert.Equal(HttpMethod.Post, method);
        Assert.Equal("application/json; charset=utf-8", contentType);
        Assert.Equal(body, posted);
        Assert.Equal("BetterClipboard/0.2.16", request.UserAgent);
        Assert.False(request.HasCredentials);
    }

    /// <summary>
    /// What each of the Worker's answers means (all of them JSON): kept (2xx), refused for good (400, 413, 415: this report
    /// can never be taken; deleted, never sent again), or not now (everything else, no network, our own time limit: kept for
    /// a later start).
    /// </summary>
    /// <param name="status">The Worker's answer; 0 for a network failure.</param>
    /// <param name="expected">What it means.</param>
    /// <returns>A task completing when done.</returns>
    /// <exception cref="HttpRequestException">Never out of the test: the stand-in's network failure, which the sender takes as "not now".</exception>
    [Theory]
    [InlineData(200, ErrorReportSendResult.Sent)]
    [InlineData(201, ErrorReportSendResult.Sent)]
    [InlineData(202, ErrorReportSendResult.Sent)]
    [InlineData(400, ErrorReportSendResult.Refused)]
    [InlineData(413, ErrorReportSendResult.Refused)]
    [InlineData(415, ErrorReportSendResult.Refused)]
    [InlineData(404, ErrorReportSendResult.Failed)]
    [InlineData(405, ErrorReportSendResult.Failed)]
    [InlineData(408, ErrorReportSendResult.Failed)]
    [InlineData(429, ErrorReportSendResult.Failed)]
    [InlineData(500, ErrorReportSendResult.Failed)]
    [InlineData(503, ErrorReportSendResult.Failed)]
    [InlineData(0, ErrorReportSendResult.Failed)]
    public Task Send_ReadsTheWorkersAnswer(int status, ErrorReportSendResult expected) =>
        AssertAnswerMeansAsync(status, "application/json; charset=utf-8", expected);

    /// <summary>
    /// An answer of something else on the way never deletes a report: the sign-in page of a hotel's network (a 200, or a
    /// redirect to it), a company proxy that wants a password, forbids the address or limits the size, a firewall's page, or
    /// an answer that says nothing about what it is. All of those used to count as "arrived" or "refused for good".
    /// </summary>
    /// <param name="status">The answer's status.</param>
    /// <param name="contentType">What it says it holds; <see langword="null"/> for nothing.</param>
    /// <param name="expected">What it means: the network is not there (ends a round), or this report did not get through.</param>
    /// <returns>A task completing when done.</returns>
    [Theory]
    [InlineData(200, "text/html", ErrorReportSendResult.Failed)]
    [InlineData(200, "text/html; charset=utf-8", ErrorReportSendResult.Failed)]
    [InlineData(200, null, ErrorReportSendResult.Failed)]
    [InlineData(204, null, ErrorReportSendResult.Failed)]
    [InlineData(302, "text/html", ErrorReportSendResult.Failed)]
    [InlineData(511, "text/html", ErrorReportSendResult.Failed)]
    [InlineData(407, "text/html", ErrorReportSendResult.Failed)]
    [InlineData(408, "text/html", ErrorReportSendResult.Failed)]
    [InlineData(429, "text/html", ErrorReportSendResult.Failed)]
    [InlineData(502, "text/html", ErrorReportSendResult.Failed)]
    [InlineData(400, "text/html", ErrorReportSendResult.Blocked)]
    [InlineData(400, null, ErrorReportSendResult.Blocked)]
    [InlineData(401, "text/html", ErrorReportSendResult.Blocked)]
    [InlineData(403, "text/html", ErrorReportSendResult.Blocked)]
    [InlineData(404, "text/plain", ErrorReportSendResult.Blocked)]
    [InlineData(413, "text/html", ErrorReportSendResult.Blocked)]
    [InlineData(451, null, ErrorReportSendResult.Blocked)]
    public Task Send_KeepsAReport_SomethingElseAnsweredFor(int status, string? contentType, ErrorReportSendResult expected) =>
        AssertAnswerMeansAsync(status, contentType, expected);

    /// <summary>Sends a report to a stand-in that gives one answer, and checks what the sender makes of it.</summary>
    /// <param name="status">The answer's status; 0 for a network failure.</param>
    /// <param name="contentType">What it says it holds; <see langword="null"/> for nothing.</param>
    /// <param name="expected">What it means.</param>
    /// <returns>A task completing when done.</returns>
    /// <exception cref="HttpRequestException">Never out of the test: the stand-in's network failure.</exception>
    private static async Task AssertAnswerMeansAsync(int status, string? contentType, ErrorReportSendResult expected)
    {
        var handler = new FakeHttpHandler
        {
            Respond = (_, _) => status == 0
                ? throw new HttpRequestException("BC-TEST: no network")
                : Task.FromResult(Answer(status, contentType)),
        };
        using var sender = new ErrorReportSender(new Uri("https://reports.example"), "0.2.16", handler);

        Assert.Equal(expected, await sender.SendAsync([1, 2, 3], TestContext.Current.CancellationToken));
    }

    /// <summary>An answer with a status and a content type.</summary>
    /// <param name="status">The status.</param>
    /// <param name="contentType">The content type; <see langword="null"/> for none.</param>
    /// <returns>The answer.</returns>
    private static HttpResponseMessage Answer(int status, string? contentType)
    {
        var answer = new HttpResponseMessage((HttpStatusCode)status) { Content = new ByteArrayContent([]) };
        if (contentType is not null)
        {
            answer.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);
        }

        return answer;
    }

    /// <summary>The installed app sends to the Worker whatever its environment says; an isolated instance only to its stand-in, and with none, nowhere.</summary>
    [Fact]
    public void OriginFor_KeepsTestsAwayFromTheWorker()
    {
        Assert.Equal(new Uri(ErrorReportSender.DefaultOrigin), ErrorReportSender.OriginFor(isolatedInstance: false, "http://127.0.0.1:5199"));
        Assert.Equal(new Uri("http://127.0.0.1:5199"), ErrorReportSender.OriginFor(isolatedInstance: true, "http://127.0.0.1:5199"));
        Assert.Null(ErrorReportSender.OriginFor(isolatedInstance: true, null));
        Assert.Null(ErrorReportSender.OriginFor(isolatedInstance: true, "ftp://example"));
        Assert.Null(ErrorReportSender.OriginFor(isolatedInstance: true, "not a url"));
    }
}

/// <summary>
/// Tests for the crash watcher's command line with error reports (<see cref="CrashWatchArguments"/>, CLAUDE.md §2.86): the
/// folder and the edition travel together, and a bad one turns reports off without stopping the watch.
/// </summary>
public sealed class CrashWatchReportArgumentsTests
{
    /// <summary>A watcher that keeps reports reads back its folder and edition; one without reads back none.</summary>
    [Fact]
    public void Arguments_RoundTrip_WithAndWithoutReports()
    {
        string token = CrashWatch.NewToken();
        var with = new CrashWatchArguments(42, 99, token, @"C:\BC-TEST\logs", "BC-TEST.Instance", "en", false, @"C:\BC-TEST\error-reports", ErrorReportStamp.Store);
        var without = with with { ReportsDirectory = null, ReportEdition = null };

        Assert.Equal(with, CrashWatchArguments.TryParse(with.ToArguments()));
        Assert.Equal(without, CrashWatchArguments.TryParse(without.ToArguments()));
        Assert.DoesNotContain("--reports", without.ToArguments());
    }

    /// <summary>An edition the Worker does not know, or a folder that is not a full path, turns the reports off, never the watch.</summary>
    [Fact]
    public void BadReportArguments_TurnOnlyTheReportsOff()
    {
        string token = CrashWatch.NewToken();
        var good = new CrashWatchArguments(42, 99, token, @"C:\BC-TEST\logs", "BC-TEST.Instance", "en", false, @"C:\BC-TEST\error-reports", ErrorReportStamp.Portable);

        var badEdition = CrashWatchArguments.TryParse([.. good.ToArguments().Select(a => a == ErrorReportStamp.Portable ? "msi" : a)]);
        var relative = CrashWatchArguments.TryParse([.. good.ToArguments().Select(a => a == @"C:\BC-TEST\error-reports" ? "error-reports" : a)]);

        Assert.NotNull(badEdition);
        Assert.Null(badEdition.ReportsDirectory);
        Assert.Null(badEdition.ReportEdition);
        Assert.NotNull(relative);
        Assert.Null(relative.ReportsDirectory);
    }
}
