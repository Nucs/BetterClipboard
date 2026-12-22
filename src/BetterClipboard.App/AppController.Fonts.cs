using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Windows.Shell;

namespace BetterClipboard.App;

/// <summary>
/// The fonts copied text is drawn in (CLAUDE.md §2.79): which fonts Windows has, read through DirectWrite on the thread pool
/// and again whenever Windows broadcasts a font change; the font each place draws in (Settings › Panel › Text font, and its
/// <i>Font per place</i>); and handing a change to the panel and to Settings.
/// </summary>
/// <remarks>
/// <para>
/// <b>Before the first read.</b> DirectWrite needs about 170 ms to list the fonts, never spent on the UI thread, so a start
/// resolves the fonts at once without it: the default font by its file (as the text viewer did until 2026-12-05), and a font
/// the user picked believed to be there. The first read follows within a second, long before the panel's warm-up (three
/// seconds after the start), and corrects a picked font that is gone.
/// </para>
/// <para>
/// <b>A font that comes or goes.</b> Windows' <c>WM_FONTCHANGE</c> broadcast (<see cref="FontChangeWatcher"/>) reads the
/// fonts again: a picked font uninstalled meanwhile falls back to the text font, then the default. Settings' lists follow
/// too. A program that changes fonts without the broadcast is caught when Settings opens, which reads them again.
/// </para>
/// <para>
/// <b>A font installed while the app runs is drawn after a restart.</b> WinUI reads Windows' fonts once per process
/// (<c>DWriteFontAndScriptServices::EnsureSystemFontCollection</c> keeps the first collection for good), so XAML and the text
/// boxes cannot find a font installed later: a card picked into one fell back to Segoe UI (measured 2026-12-05 in a test
/// desktop). The app therefore draws only the fonts of its first read (<see cref="IsFontDrawable"/>), less those a later read
/// found gone: a font installed, or uninstalled and installed again, while it runs is listed with "after restart", a place
/// that picks it keeps its font until then, and Settings offers <i>Restart now</i>. Settings' silent restart after it closes
/// (CLAUDE.md §2.46) does the same by itself. The settings keep every picked name, so it applies at the next start.
/// </para>
/// </remarks>
public sealed partial class AppController
{
    /// <summary>Hears Windows' font-change broadcast; created when the app starts, disposed on exit. <see langword="null"/> when it could not start.</summary>
    private FontChangeWatcher? fontWatcher;

    /// <summary>
    /// The font families this process can draw (UI thread only): those of the first read that answered, less those a later
    /// read found gone (<see cref="DrawableFonts"/> has why). A read that fails leaves this to the next one that answers.
    /// </summary>
    private readonly DrawableFonts drawableFonts = new();

    /// <summary>
    /// The picks the log last spoke of (<see cref="FontPicksKey"/>), or <see langword="null"/> before it spoke of any: a pick
    /// that changes nothing on screen is still logged once. UI thread only.
    /// </summary>
    private string? loggedFontPicks;

    /// <summary>
    /// The reasons the log last gave for picked fonts the app cannot draw (<see cref="UndrawableFontLines"/>, joined), or
    /// <see langword="null"/> before it gave any: a reason that changes while nothing else does is logged too (a picked font
    /// removed, then installed again, is first "not installed", then "installed after BetterClipboard started", and the fonts
    /// drawn stay the same). UI thread only.
    /// </summary>
    private string? loggedFontReasons;

    /// <summary>
    /// Numbers the reads of the installed fonts (UI thread only): a read's answer is used only while it is the newest one, so
    /// a broadcast that comes while a read runs never lets the older answer win.
    /// </summary>
    private int fontReadGeneration;

    /// <summary>Whether the default font's file (Cascadia Mono) is there: what tells the default before the first read answered.</summary>
    private bool preferredDefaultFileFound;

    /// <summary>The installed fonts as last read, or <see langword="null"/> before the first read answered. UI thread only.</summary>
    private InstalledFontSnapshot? installedFontList;

    /// <summary>The fonts copied text is drawn in now (<see cref="CopiedTextFonts"/>). UI thread only.</summary>
    private TextFontSet copiedTextFonts = TextFontSet.AllDefault(TextFonts.FallbackDefault);

    /// <summary>
    /// Raised on the UI thread when the installed fonts were read again and the list changed (a font installed or removed):
    /// Settings rebuilds its font lists. Not raised for a read that found the same fonts.
    /// </summary>
    public event EventHandler? FontsChanged;

    /// <summary>
    /// Raised on the UI thread after the fonts copied text is drawn in changed (<see cref="CopiedTextFonts"/>: a pick in Settings,
    /// or an installed or removed font): Settings' sample cards take them (CLAUDE.md §2.87). The panel is told directly.
    /// </summary>
    public event EventHandler? CopiedTextFontsChanged;

    /// <summary>
    /// The fonts Windows had at the last read, or <see langword="null"/> before the first read answered (Settings then lists
    /// only the fonts it proposes at the top). UI thread only.
    /// </summary>
    public InstalledFontSnapshot? InstalledFontList => installedFontList;

    /// <summary>
    /// The font every place draws copied text in: the cards, the text viewer's views, the hover peek and the editor
    /// (<see cref="TextFonts.Resolve"/>). Always fonts the app can draw (<see cref="IsFontDrawable"/>), once the first read
    /// answered. UI thread only.
    /// </summary>
    public TextFontSet CopiedTextFonts => copiedTextFonts;

    /// <summary>
    /// Resolves the fonts from the settings at once, starts listening for Windows' font changes, and reads the installed
    /// fonts on the pool (UI thread; part of the start).
    /// </summary>
    private void StartFonts()
    {
        preferredDefaultFileFound = string.Equals(InstalledFonts.DefaultFamilyFromFontFiles(), TextFonts.PreferredDefault, StringComparison.Ordinal);
        copiedTextFonts = ResolveTextFonts();

        try
        {
            fontWatcher = new FontChangeWatcher();

            // Raised on a pool thread; the read and its answer belong to the UI thread (the fields are UI-thread only).
            fontWatcher.Changed += (_, _) => ui.TryEnqueueGuarded(() => _ = ReadInstalledFontsAsync("Windows' fonts changed"));
        }
        catch (Exception ex)
        {
            // Without the watcher a font installed later shows up when Settings opens; everything else works.
            AppLog.Warn($"Listening for Windows' font changes failed: {ex.Message}");
        }

        _ = ReadInstalledFontsAsync("the start");
    }

    /// <summary>
    /// Reads the installed fonts on the thread pool (UI thread to call). Its answer, once it is the newest, becomes
    /// <see cref="InstalledFontList"/>: Settings is told when the list changed, and the fonts in use are resolved again.
    /// </summary>
    /// <param name="reason">Why it reads, for the log (English).</param>
    /// <returns>A task that completes when the answer was applied (never faults: a failed read is logged and changes nothing).</returns>
    private async Task ReadInstalledFontsAsync(string reason)
    {
        if (exiting)
        {
            return;
        }

        int generation = ++fontReadGeneration;
        InstalledFontSnapshot snapshot;
        try
        {
            snapshot = await Task.Run(InstalledFonts.Read).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // The last list stays (or none: Settings then lists the proposed fonts only), and the fonts in use with it.
            AppLog.Warn($"Reading Windows' fonts failed ({reason}): {ex.Message}");
            return;
        }

        // A newer read is under way (a broadcast came meanwhile): its answer is the one that counts.
        if (generation != fontReadGeneration || exiting)
        {
            return;
        }

        bool first = installedFontList is null;
        bool changed = !snapshot.HasSameFamilies(installedFontList);
        installedFontList = snapshot;

        // The first answer stands for WinUI's own collection, made at the same start; later answers only take fonts out.
        drawableFonts.Observe(snapshot.Names);
        if (first || changed)
        {
            AppLog.Info($"Fonts: {snapshot.Families.Count} font families installed (read at {reason}).");
        }

        ApplyTextFonts(logAlways: first);
        if (changed)
        {
            FontsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Resolves the fonts in use from the settings and the installed fonts, and hands a change to the panel (UI thread):
    /// after every settings change and every read. Idempotent: the same fonts change nothing on screen.
    /// </summary>
    /// <param name="logAlways">Whether to log the fonts also when they did not change (the first read: the log then says what is in use).</param>
    private void ApplyTextFonts(bool logAlways = false)
    {
        if (exiting || settings is null)
        {
            return;
        }

        var next = ResolveTextFonts();
        bool changed = next != copiedTextFonts;
        copiedTextFonts = next;

        // A pick that changes nothing on screen (a font the app cannot draw yet) is still logged once, with the reason; so is a
        // reason that changed while the fonts drawn did not (a picked font removed, then installed again while the app runs).
        string picks = FontPicksKey(Settings.Current);
        bool picksChanged = !string.Equals(picks, loggedFontPicks, StringComparison.Ordinal);
        loggedFontPicks = picks;
        var reasons = UndrawableFontLines();
        string reasonsKey = string.Join("\n", reasons);
        bool reasonsChanged = !string.Equals(reasonsKey, loggedFontReasons, StringComparison.Ordinal);
        loggedFontReasons = reasonsKey;
        if (changed || picksChanged || reasonsChanged || logAlways)
        {
            AppLog.Info($"Copied text is drawn in {next.Describe()}.");
            foreach (string line in reasons)
            {
                AppLog.Info(line);
            }
        }

        if (changed)
        {
            flyout?.ApplyTextFonts();
            CopiedTextFontsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The fonts the settings pick, as one key: the text font and each place's own, in a fixed order.</summary>
    /// <param name="settings">The settings.</param>
    /// <returns>The key (font names only, for comparing; never logged as such).</returns>
    private static string FontPicksKey(Core.Settings.AppSettings settings) =>
        settings.TextFont + "|" + string.Join("|", TextFonts.Places.Select(place => TextFonts.FontFor(settings.TextFontsByPlace, place)));

    /// <summary>The fonts the settings ask for, each one the app can draw (or believed to be there before the first read).</summary>
    /// <returns>The resolved fonts.</returns>
    private TextFontSet ResolveTextFonts() =>
        TextFonts.Resolve(Settings.Current.TextFont, Settings.Current.TextFontsByPlace, IsFontDrawable);

    /// <summary>
    /// Whether Windows has a font family by that name: the last read's answer, or before the first read, every name but the
    /// default font's, which its file answers. UI thread only. Settings' lists ask it to mark a font "missing"; whether the
    /// app can draw it is <see cref="IsFontDrawable"/>.
    /// </summary>
    /// <param name="family">The family name, in any of its names (English or the user's language), any letter case.</param>
    /// <returns>Whether it is installed (or believed to be, before the first read).</returns>
    public bool IsFontInstalled(string family) =>
        installedFontList is { } list
            ? list.Contains(family)
            : !string.Equals(family, TextFonts.PreferredDefault, StringComparison.OrdinalIgnoreCase) || preferredDefaultFileFound;

    /// <summary>
    /// Whether the app can draw a font family by that name: Windows has it, and had it at the process's first read (the class
    /// remarks: WinUI reads Windows' fonts once per process). Before the first read answered, the same belief as
    /// <see cref="IsFontInstalled"/>. UI thread only. The fonts in use resolve by it, and Settings' lists mark an installed
    /// font it refuses "after restart".
    /// </summary>
    /// <param name="family">The family name, in any of its names (English or the user's language), any letter case.</param>
    /// <returns>Whether copied text can be drawn in it now.</returns>
    public bool IsFontDrawable(string family) => drawableFonts.CanDraw(family) ?? IsFontInstalled(family);

    /// <summary>
    /// The log's lines for every picked font the app cannot draw (once the fonts were read), with why: not installed, or
    /// installed after the app started. The place then draws in the text font or the default. Font names only.
    /// </summary>
    /// <returns>
    /// One English line per such font, the text font's first, then the places' in <see cref="TextFonts.Places"/> order; none
    /// before the first read answered (nothing is known to be missing then) or when every picked font can be drawn.
    /// </returns>
    private List<string> UndrawableFontLines()
    {
        var lines = new List<string>();
        if (installedFontList is not { } list)
        {
            return lines;
        }

        var current = Settings.Current;
        string defaultFamily = TextFonts.DefaultFamily(IsFontDrawable);
        if (TextFonts.NormalizeName(current.TextFont) is { } textFont && !IsFontDrawable(textFont))
        {
            lines.Add(list.Contains(textFont)
                ? $"The text font {textFont} was installed after BetterClipboard started: copied text is drawn in {defaultFamily} until BetterClipboard restarts."
                : $"The text font {textFont} is not installed: copied text is drawn in {defaultFamily} until it is.");
        }

        foreach (var place in TextFonts.Places)
        {
            if (TextFonts.FontFor(current.TextFontsByPlace, place) is { } own && !IsFontDrawable(own))
            {
                lines.Add(list.Contains(own)
                    ? $"The font picked for {TextFonts.PlaceName(place)}, {own}, was installed after BetterClipboard started: that place follows the text font until BetterClipboard restarts."
                    : $"The font picked for {TextFonts.PlaceName(place)}, {own}, is not installed: that place follows the text font until it is.");
            }
        }

        return lines;
    }

    /// <summary>Stops listening for Windows' font changes (part of the exit); a read under way finds the app exiting and changes nothing.</summary>
    private void DisposeFonts()
    {
        fontWatcher?.Dispose();
        fontWatcher = null;
    }
}
