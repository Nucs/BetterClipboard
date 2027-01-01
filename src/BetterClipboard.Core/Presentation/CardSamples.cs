using System.Globalization;
using BetterClipboard.Core.Integrations;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Prompts;
using BetterClipboard.Core.Settings;
using BetterClipboard.Core.Shells;

namespace BetterClipboard.Core.Presentation;

/// <summary>
/// One of the cards an area of Settings › Panel draws beside its choices: exactly one of <see cref="Entry"/>,
/// <see cref="Prompt"/> and <see cref="Command"/> is set, as for a card in the panel.
/// </summary>
public sealed record CardSample
{
    /// <summary>
    /// What the example is of, in a few words of the interface language ("A text you edited"), shown over it (the owner: "Above
    /// each example have a small text saying what this example is of", 2026-12-24).
    /// </summary>
    public required string Caption { get; init; }

    /// <summary>
    /// Whether the example is drawn as if the mouse were on it, with a pointer: what waits for the mouse shows then. The last
    /// example of its area (the owner: "the hover with mouse ontop of it example should be the last below").
    /// </summary>
    public bool UnderMouse { get; init; }

    /// <summary>The history entry the card stands for, or <see langword="null"/> for a prompt or a command.</summary>
    public ClipEntry? Entry { get; init; }

    /// <summary>The archived prompt the card stands for, or <see langword="null"/>.</summary>
    public PromptSummary? Prompt { get; init; }

    /// <summary>The shell command the card stands for, or <see langword="null"/>.</summary>
    public ShellCommand? Command { get; init; }

    /// <summary>The groups the entry is in, for its icons; the entry holds their ids.</summary>
    public IReadOnlyList<ClipGroup> Groups { get; init; } = [];

    /// <summary>Whether the card carries the unsaved-edit mark.</summary>
    public bool HasDraft { get; init; }

    /// <summary>
    /// How many lines of its text the card shows, whatever Settings › Panel › Lines per card says: few enough that the long
    /// sample is cut off, so its dotted line and its eye show.
    /// </summary>
    public int Lines { get; init; } = CardSamples.LinesPerSample;

    /// <summary>The pieces of the card's lines, as the panel would word them.</summary>
    /// <param name="now">The time the relative times are worded from.</param>
    /// <returns>The pieces (<see cref="CaptionPieces"/>).</returns>
    /// <exception cref="InvalidOperationException">The sample stands for nothing.</exception>
    public IReadOnlyList<CaptionPiece> Pieces(DateTimeOffset now) =>
        Entry is { } entry ? CaptionPieces.ForEntry(entry, newerTime: null, now)
        : Prompt is { } prompt ? CaptionPieces.ForPrompt(prompt, now)
        : Command is { } command ? CaptionPieces.ForCommand(command, now)
        : throw new InvalidOperationException("A sample card stands for an entry, a prompt or a command.");
}

/// <summary>
/// The examples beside the choices of Settings › Panel (CLAUDE.md §2.87): for each area a few cards that together show every part
/// it is about, so no circle is a word without a picture (the owner, 2026-12-22: "ensure all the kind of boxes previewed";
/// 2026-12-24: "We need a preview in each area"). All areas together show one of every kind the panel lists. The tests hold both.
/// </summary>
/// <remarks>
/// Made up, never read from the history: Settings must not show a user's own copies to whoever looks at the screen. The words
/// come from the catalogs or from Windows' names of the days, so the samples read in the interface language; names of programs
/// and files stay as they are.
/// </remarks>
public static class CardSamples
{
    /// <summary>The lines of text a sample shows at most: the week in the long one is cut after three days.</summary>
    public const int LinesPerSample = 3;

    /// <summary>The group icon on the sample with the marks: a briefcase.</summary>
    private const string GroupGlyph = "\uE821";

    /// <summary>The sample group's id, which its entry names.</summary>
    private const long GroupId = 1;

    /// <summary>
    /// Makes one area's examples, in the order Settings shows them: the last is the one before it again, with the mouse on it.
    /// </summary>
    /// <param name="area">The area.</param>
    /// <param name="now">
    /// The time now; the samples were copied within the ten minutes before it, so every one says "min ago" with one digit. Their
    /// lines are short on purpose: a piece cut off at a card's edge would be a circle that shows nothing.
    /// </param>
    /// <param name="titlesHideSource">
    /// Whether the titles show instead of the app, as a new one would (<see cref="AppSettings.CardTitleHidesSource"/>): the box of
    /// Settings › Panel › Card titles has no other card to show what it does on.
    /// </param>
    /// <returns>The examples, made anew in the interface language of the moment; none for an area that shows the panel itself.</returns>
    public static IReadOnlyList<CardSample> For(PanelArea area, DateTimeOffset now, bool titlesHideSource = false)
    {
        // Named after a real tool each, as the panel would name them. The files' source is one that keeps its name in every
        // language of Windows (File Explorer does not).
        return area switch
        {
            PanelArea.Copy => WithMouse(UiText.Translate("The same text with the mouse on it"),
                new CardSample
                {
                    Caption = UiText.Format($"A prompt sent to {PromptAgents.ClaudeCodeName}"),
                    Prompt = new PromptSummary
                    {
                        Id = 1,
                        Agent = PromptAgent.ClaudeCode,
                        TextHash = "sample",
                        Preview = UiText.Format($"{PromptAgents.ClaudeCodeName} prompt"),
                        Project = "site",
                        FirstSentUtc = now.AddMinutes(-9),
                        LastSentUtc = now.AddMinutes(-7),
                        Sends = 3,
                    },
                },
                new CardSample
                {
                    Caption = UiText.Translate("A text you edited"),
                    Entry = Sample(-1, ClipKind.Text, UiText.Translate("Edited text"), now.AddMinutes(-5), "Notepad++", document: "new 3", edited: now.AddMinutes(-2)),
                }),
            PanelArea.Added => WithMouse(UiText.Translate("The same text with the mouse on it"),
                new CardSample
                {
                    Caption = UiText.Translate("A text with your title, a group, a pin and an unsaved edit"),
                    Entry = Sample(-2, ClipKind.Text, Days(2), now.AddMinutes(-5), "Notepad++", title: Titled(UiText.Translate("Your title")), carriesMarks: true),
                    Groups = [new ClipGroup(GroupId, UiText.Translate("Groups"), GroupGlyph, SortOrder: 0, ItemCount: 1)],
                    HasDraft = true,
                }),
            PanelArea.Content => WithMouse(UiText.Translate("The same picture with the mouse on it"),
                new CardSample
                {
                    Caption = UiText.Translate("A longer text"),
                    Entry = Sample(-3, ClipKind.Text, Days(7), now.AddMinutes(-5), "Notepad"),
                },
                new CardSample { Caption = UiText.Translate("A color"), Entry = Sample(-4, ClipKind.Color, "#E07A5F", now.AddMinutes(-7), "PowerToys") },
                new CardSample
                {
                    Caption = UiText.Translate("A picture"),
                    Entry = Sample(-5, ClipKind.Image, "Image · 1920 × 1080", now.AddMinutes(-8), WindowsScreenshots.SnippingToolName, size: (1920, 1080)),
                }),
            PanelArea.Lines => WithMouse(UiText.Translate("The same text with the mouse on it"),
                new CardSample { Caption = UiText.Translate("Copied files"), Entry = Sample(-6, ClipKind.Files, "Budget.xlsx\nPlan.docx", now.AddMinutes(-4), "Total Commander") },
                new CardSample
                {
                    Caption = UiText.Translate("Formatted text from Word"),
                    Entry = Sample(-7, ClipKind.RichText, UiText.Translate("Formatted text"), now.AddMinutes(-3), "Microsoft Word", formatted: true),
                }),
            PanelArea.Titles => WithMouse(UiText.Translate("The same link with the mouse on it"),
                new CardSample
                {
                    Caption = UiText.Translate("A command with a title"),

                    // Kept from the Cmd tab, as a command is once it gets a title.
                    Entry = Sample(-8, ClipKind.Text, "ipconfig /all", now.AddMinutes(-9), ShellSources.CmdName, title: Titled(UiText.Translate("Network check")), origin: ClipOrigin.Cmd),
                },
                new CardSample
                {
                    Caption = UiText.Translate("A link with a title"),
                    Entry = Sample(-9, ClipKind.Link, "https://github.com/Nucs/BetterClipboard", now.AddMinutes(-6), "Microsoft Edge", title: Titled(UiText.Translate("Project page"))),
                }),
            _ => [],
        };

        // No place of its own, so the titles stand where Settings says, as nearly every title does.
        CardTitle Titled(string text) => new(text, Place: null, titlesHideSource);
    }

    /// <summary>Every area's examples, one area after the other (the tests' view of them).</summary>
    /// <param name="now">The time now.</param>
    /// <returns>The examples.</returns>
    public static IReadOnlyList<CardSample> All(DateTimeOffset now) => PanelAreas.All.SelectMany(area => For(area, now)).ToArray();

    /// <summary>Examples followed by the last of them once more, with the mouse on it.</summary>
    /// <param name="caption">What to say over that one: that it is the same card.</param>
    /// <param name="samples">The examples.</param>
    /// <returns>One example more than given.</returns>
    private static CardSample[] WithMouse(string caption, params CardSample[] samples) => [.. samples, samples[^1] with { Caption = caption, UnderMouse = true }];

    /// <summary>A stand-in entry: a negative id no stored entry has, and the facts its card shows.</summary>
    /// <param name="id">The id (negative).</param>
    /// <param name="kind">The kind.</param>
    /// <param name="preview">What the card shows.</param>
    /// <param name="copied">When it was copied.</param>
    /// <param name="app">The app it came from.</param>
    /// <param name="document">The document inside that app, or <see langword="null"/>.</param>
    /// <param name="title">The user's title, or <see langword="null"/>.</param>
    /// <param name="carriesMarks">Whether it is pinned and in a group.</param>
    /// <param name="edited">When its text was edited since, or <see langword="null"/>.</param>
    /// <param name="size">A picture's size in pixels, or <see langword="null"/>.</param>
    /// <param name="formatted">Whether it keeps its formatting.</param>
    /// <param name="origin">How it came into the history: a live copy unless said otherwise.</param>
    /// <returns>The entry.</returns>
    private static ClipEntry Sample(
        long id,
        ClipKind kind,
        string preview,
        DateTimeOffset copied,
        string app,
        string? document = null,
        CardTitle? title = null,
        bool carriesMarks = false,
        DateTimeOffset? edited = null,
        (int Width, int Height)? size = null,
        bool formatted = false,
        ClipOrigin origin = ClipOrigin.Captured) => new()
    {
        Id = id,
        Kind = kind,
        Preview = preview,
        CreatedUtc = copied,
        LastUsedUtc = copied,
        UseCount = 1,
        Origin = origin,
        SourceAppName = app,
        SourceTitle = document,
        Title = title,
        IsPinned = carriesMarks,
        GroupIds = carriesMarks ? [GroupId] : [],
        EditedUtc = edited,
        ImageWidth = size?.Width,
        ImageHeight = size?.Height,
        FormatNames = formatted ? [ClipFormatNames.UnicodeText, ClipFormatNames.Html] : [ClipFormatNames.UnicodeText],
    };

    /// <summary>
    /// The first days of the week, one a line, in the interface language: a text that needs no translation of its own, since
    /// Windows knows the names; all seven are longer than a sample card.
    /// </summary>
    /// <param name="count">How many days, 1 to 7.</param>
    /// <returns>That many lines, starting with the first day of the week there.</returns>
    private static string Days(int count)
    {
        var format = UiText.DateCulture(CultureInfo.CurrentUICulture).DateTimeFormat;
        return string.Join('\n', Enumerable.Range(0, count).Select(day => format.GetDayName((DayOfWeek)(((int)format.FirstDayOfWeek + day) % 7))));
    }
}
