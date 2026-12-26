using System.Text.RegularExpressions;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// What pasting several cards (CLAUDE.md §2.94) needs from the sources of the app and of BetterClipboard.Windows, which these
/// tests cannot run.
/// </summary>
public sealed class PasteSourceTests
{
    /// <summary>
    /// The panel asks for the keys of a click in one place, and that place leaves the Ctrl of a paste out: while the window before
    /// was still busy with its paste, a click on the next card of the pinned panel selected it instead of pasting it, and every
    /// click after that only selected too (found in the live check, 2026-12-25).
    /// </summary>
    [Fact]
    public void ThePanelsKeys_LeaveThePastesCtrlOut()
    {
        string panel = Source("BetterClipboard.App", "Views", "ClipboardFlyout.xaml.cs");
        var body = Regex.Match(panel, @"private bool IsKeyDown\(VirtualKey key\) =>\s*(?<body>[^;]+);");
        Assert.True(body.Success, "The panel's IsKeyDown was not found: this test reads it from the source.");
        Assert.StartsWith("KeyboardInput.IsDownByTheUser(", body.Groups["body"].Value);
    }

    /// <summary>
    /// A paste says that the Ctrl is its own before the key goes down and until after it is up: in the other order somebody could
    /// see it down and take it for the user's.
    /// </summary>
    [Fact]
    public void APaste_OwnsUpToItsCtrlInTime()
    {
        string keys = Source("BetterClipboard.Windows", "Input", "KeyboardInput.cs");
        string press = Body(keys, "public static bool SendCtrlVHoldingCtrl()");
        Assert.InRange(press.IndexOf("Volatile.Write(ref holdsCtrl, 1)", StringComparison.Ordinal), 0, press.IndexOf("Send([", StringComparison.Ordinal));
        Assert.InRange(press.IndexOf("CtrlTimes.Begin(", StringComparison.Ordinal), 0, press.IndexOf("Send([", StringComparison.Ordinal));
        string release = Body(keys, "public static bool ReleaseCtrl()");
        Assert.InRange(release.IndexOf("Send([", StringComparison.Ordinal), 0, release.IndexOf("Volatile.Write(ref holdsCtrl, 0)", StringComparison.Ordinal));
        Assert.InRange(release.IndexOf("Send([", StringComparison.Ordinal), 0, release.IndexOf("CtrlTimes.End(", StringComparison.Ordinal));
    }

    /// <summary>
    /// The keys of a press that the panel looks up later leave the paste's Ctrl out as well: by then that Ctrl is up, and the panel
    /// has been told so, but not whose it was.
    /// </summary>
    [Fact]
    public void TheKeysOfAPress_LeaveThePastesCtrlOut()
    {
        string panel = Source("BetterClipboard.App", "Views", "ClipboardFlyout.Selection.cs");
        Assert.Contains("WasHeld(ClickKey.Ctrl, at, IsKeyDown(VirtualKey.Control)) && !KeyboardInput.HeldCtrlAt(at)", panel);
    }

    /// <summary>
    /// Every card that is pasted takes the front from a panel that has the keyboard. When the user has selected the next cards in a
    /// pinned one meanwhile, it gets the front back, and before the keys held back are typed again: their Enter is meant for those
    /// cards, and would send the message of a chat.
    /// </summary>
    [Fact]
    public void ThePanelGetsItsKeyboardBack_BeforeTheHeldKeysAreTyped()
    {
        string delivery = Body(Source("BetterClipboard.App", "AppController.Paste.cs"), "private async Task<PasteOutcome?> RunDeliveryAsync(");
        int back = delivery.IndexOf("await GiveKeyboardBackAsync(panel)", StringComparison.Ordinal);
        Assert.InRange(back, delivery.IndexOf("return await put(delivery)", StringComparison.Ordinal), delivery.IndexOf("await delivery.ReleaseKeysAsync()", StringComparison.Ordinal));
        Assert.Contains("presented && !focusless && StaysOpen && SelectsMore", Source("BetterClipboard.App", "Views", "ClipboardFlyout.KeepOpen.cs"));
    }

    /// <summary>
    /// While a paste holds the user's keys back, nobody but its guard knows of their Ctrl and Shift, so a press asks it first: the
    /// cards picked in a pinned panel while the last ones still went in were pasted instead of selected (found in the QA of 2026-12-25).
    /// </summary>
    [Fact]
    public void TheKeysOfAPress_AreTheGuardsWhileItHoldsThem()
    {
        string keys = Body(Source("BetterClipboard.App", "Views", "ClipboardFlyout.Selection.cs"), "private PressWithKeys KeysAt(long at, Point? place = null)");
        int guard = keys.IndexOf("PasteKeyGuard.ClickKeysAt(at)", StringComparison.Ordinal);
        Assert.InRange(guard, 0, keys.IndexOf("clickKeyChanges.WasHeld(", StringComparison.Ordinal));
        Assert.Contains("held?.Ctrl ?? ", keys);
        Assert.Contains("held?.Shift ?? ", keys);
    }

    /// <summary>The body of a method.</summary>
    /// <param name="source">The file's text.</param>
    /// <param name="signature">The method's first line.</param>
    /// <returns>Everything up to its closing brace.</returns>
    private static string Body(string source, string signature)
    {
        int start = source.IndexOf($"    {signature}", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{signature} was not found.");
        return source[start..source.IndexOf("\n    }", start, StringComparison.Ordinal)];
    }

    /// <summary>The text of a source file, with LF line ends however git checked it out.</summary>
    /// <param name="path">Its path below <c>src</c>.</param>
    /// <returns>The text.</returns>
    /// <exception cref="InvalidOperationException">The tests do not run inside the repository.</exception>
    private static string Source(params string[] path) => File.ReadAllText(Path.Combine([Root(), "src", .. path])).ReplaceLineEndings("\n");

    /// <summary>The repository's folder.</summary>
    /// <returns>The path.</returns>
    /// <exception cref="InvalidOperationException">The tests do not run inside the repository.</exception>
    private static string Root()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "BetterClipboard.sln")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException("BetterClipboard.sln was not found above the tests' folder.");
    }
}
