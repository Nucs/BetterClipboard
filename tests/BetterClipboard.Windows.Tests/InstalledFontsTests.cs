using System.Diagnostics;
using System.Globalization;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Windows.Shell;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// Tests for the fonts Windows has, read through DirectWrite (<see cref="InstalledFonts"/>), and for hearing that they
/// changed (<see cref="FontChangeWatcher"/>), CLAUDE.md §2.79. The reads are of this PC's real fonts; the watcher is sent
/// <c>WM_FONTCHANGE</c> directly, so no other program sees a broadcast.
/// </summary>
public sealed class InstalledFontsTests
{
    /// <summary>
    /// The read lists this PC's families once each, sorted by their shown names, with the fonts every Windows has, their
    /// monospace and symbol flags, and finds a family by any letter case and with blanks around its name.
    /// </summary>
    [Fact]
    public void Read_ListsThisPcsFonts_SortedOnceEach_WithTheirFlags()
    {
        var snapshot = InstalledFonts.Read();
        Assert.NotEmpty(snapshot.Families);
        Assert.Equal(snapshot.Families.Count, snapshot.Families.Select(font => font.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        for (int i = 1; i < snapshot.Families.Count; i++)
        {
            int order = string.Compare(snapshot.Families[i - 1].DisplayName, snapshot.Families[i].DisplayName, CultureInfo.CurrentCulture, CompareOptions.IgnoreCase);
            Assert.True(order <= 0, $"{snapshot.Families[i - 1].DisplayName} before {snapshot.Families[i].DisplayName}");
        }

        var segoe = Assert.Single(snapshot.Families, font => font.Name == "Segoe UI");
        Assert.False(segoe.IsMonospaced);
        Assert.False(segoe.IsSymbol);
        var consolas = Assert.Single(snapshot.Families, font => font.Name == "Consolas");
        Assert.True(consolas.IsMonospaced);

        // Symbol fonts are marked where Windows has them (it ships Wingdings and Webdings, but a trimmed image may not).
        foreach (var symbol in snapshot.Families.Where(font => font.Name is "Wingdings" or "Webdings"))
        {
            Assert.True(symbol.IsSymbol, symbol.Name);
        }

        Assert.All(snapshot.Families, font =>
        {
            Assert.Equal(font.Name, TextFonts.NormalizeName(font.Name));
            Assert.False(string.IsNullOrWhiteSpace(font.DisplayName));
        });
        Assert.True(snapshot.Contains("Segoe UI"));
        Assert.True(snapshot.Contains("segoe ui"));
        Assert.True(snapshot.Contains("  CONSOLAS "));
        Assert.False(snapshot.Contains("BC-TEST no such font"));
        Assert.False(snapshot.Contains(null));
        Assert.False(snapshot.Contains(string.Empty));

        // Every name the app keeps of its first read (DrawableFonts): each family's own, and only names the read knows.
        var names = snapshot.Names;
        Assert.All(snapshot.Families, font => Assert.Contains(font.Name, names, StringComparer.OrdinalIgnoreCase));
        Assert.All(names, name => Assert.True(snapshot.Contains(name), name));
        Assert.True(names.Count >= snapshot.Families.Count);
    }

    /// <summary>
    /// Two reads in a row find the same families (what keeps Settings' lists from being rebuilt for nothing); another list,
    /// or none, is not the same.
    /// </summary>
    [Fact]
    public void Read_TwiceInARow_SameFamilies_OtherListsAreNot()
    {
        var first = InstalledFonts.Read();
        var second = InstalledFonts.Read();
        Assert.True(first.HasSameFamilies(second));
        Assert.False(first.HasSameFamilies(null));

        var fewer = new InstalledFontSnapshot(first.Families.Skip(1).ToArray(), first.Families.Skip(1).Select(font => font.Name));
        Assert.False(first.HasSameFamilies(fewer));
        Assert.False(fewer.HasSameFamilies(first));
        Assert.False(fewer.Contains(first.Families[0].Name));
    }

    /// <summary>
    /// The default the start believes before the first read (by the font file) is one the read agrees Windows has: Cascadia
    /// Mono only when its file says so, else Consolas.
    /// </summary>
    [Fact]
    public void DefaultFamilyFromFontFiles_IsAFontTheReadFinds()
    {
        string byFile = InstalledFonts.DefaultFamilyFromFontFiles();
        Assert.Contains(byFile, new[] { TextFonts.PreferredDefault, TextFonts.FallbackDefault });
        Assert.True(InstalledFonts.Read().Contains(byFile), $"{byFile} is not installed");
    }

    /// <summary>
    /// A burst of font-change messages raises <see cref="FontChangeWatcher.Changed"/> once, after the quiet time; the watcher
    /// keeps listening when a handler throws, and a later burst raises it again.
    /// </summary>
    [Fact]
    public void Watcher_ABurstRaisesChangedOnce_AfterTheQuietTime()
    {
        using var watcher = new FontChangeWatcher();
        int raised = 0;
        using var first = new ManualResetEventSlim();
        using var second = new ManualResetEventSlim();
        watcher.Changed += (_, _) =>
        {
            if (Interlocked.Increment(ref raised) == 1)
            {
                first.Set();
                FailAsAHandler();
            }

            second.Set();
        };

        for (int i = 0; i < 5; i++)
        {
            Send(watcher, WM_FONTCHANGE);
        }

        var sinceLast = Stopwatch.StartNew();
        Assert.True(first.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken), "no Changed after the burst");
        Assert.True(sinceLast.Elapsed >= FontChangeWatcher.QuietTime - TimeSpan.FromMilliseconds(100), $"Changed after {sinceLast.ElapsedMilliseconds} ms");

        // Every message of the burst was handled before the clock started (SendMessage waits), so one event is all there is.
        Thread.Sleep(FontChangeWatcher.QuietTime * 2);
        Assert.Equal(1, Volatile.Read(ref raised));

        Send(watcher, WM_FONTCHANGE);
        Assert.True(second.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken), "no Changed after a handler threw");
        Assert.Equal(2, Volatile.Read(ref raised));
    }

    /// <summary>
    /// Other messages raise nothing, and a font change that comes right before the watcher is disposed raises nothing
    /// afterwards; disposing twice is harmless.
    /// </summary>
    [Fact]
    public void Watcher_OtherMessagesAndDisposedWatcher_RaiseNothing()
    {
        var watcher = new FontChangeWatcher();
        int raised = 0;
        watcher.Changed += (_, _) => Interlocked.Increment(ref raised);

        Send(watcher, 0x0000);
        Thread.Sleep(FontChangeWatcher.QuietTime * 2);
        Assert.Equal(0, Volatile.Read(ref raised));

        Send(watcher, WM_FONTCHANGE);
        watcher.Dispose();
        watcher.Dispose();
        Thread.Sleep(FontChangeWatcher.QuietTime * 2);
        Assert.Equal(0, Volatile.Read(ref raised));
    }

    /// <summary>
    /// Fails the way a broken <see cref="FontChangeWatcher.Changed"/> handler would: the watcher must log it and keep
    /// listening.
    /// </summary>
    /// <exception cref="InvalidOperationException">Always (a BC-TEST failure, never seen outside this test).</exception>
    private static void FailAsAHandler() =>
        throw new InvalidOperationException("BC-TEST: a handler that fails must not stop the watcher.");

    /// <summary>Sends a message to the watcher's own window and waits until its thread handled it.</summary>
    /// <param name="watcher">The watcher.</param>
    /// <param name="message">The message (<c>WM_FONTCHANGE</c>, or another).</param>
    private static void Send(FontChangeWatcher watcher, uint message)
    {
        nint sent = SendMessageTimeout(watcher.WindowHandle, message, 0, 0, SMTO_ABORTIFHUNG, 5000, out _);
        Assert.NotEqual(0, sent);
    }
}
