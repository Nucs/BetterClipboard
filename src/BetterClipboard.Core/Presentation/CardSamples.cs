using System.Globalization;
using BetterClipboard.Core.Integrations;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Prompts;
using BetterClipboard.Core.Shells;

namespace BetterClipboard.Core.Presentation;

/// <summary>
/// One of the cards Settings › Panel › What cards show draws above its boxes: exactly one of <see cref="Entry"/>,
/// <see cref="Prompt"/> and <see cref="Command"/> is set, as for a card in the panel.
/// </summary>
public sealed record CardSample
{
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

    /// <summary>The pieces of the card's first line, as the panel would word them.</summary>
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
/// The sample cards of Settings › Panel › What cards show (CLAUDE.md §2.87): one of every kind the panel lists, together showing
/// every part a box can hide, so no box is a word without a picture (the owner, 2026-12-22: "ensure all the kind of boxes
/// previewed"; the tests hold both).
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

    /// <summary>The group icon on the first sample: a briefcase.</summary>
    private const string GroupGlyph = "\uE821";

    /// <summary>The sample group's id, which its entry names.</summary>
    private const long GroupId = 1;

    /// <summary>
    /// Makes the samples: a long text with everything a card can carry, a picture, a formatted text, a link, files, a color, a
    /// prompt and a command, in the order Settings places them.
    /// </summary>
    /// <param name="now">
    /// The time now; the samples were copied within the ten minutes before it, so every one says "min ago" with one digit. Their
    /// first lines are short on purpose: a piece cut off at a card's edge would be a box that shows nothing.
    /// </param>
    /// <returns>The samples, made anew in the interface language of the moment.</returns>
    public static IReadOnlyList<CardSample> All(DateTimeOffset now)
    {
        // Named after a real tool each, as the panel would name them. The files' source is one that keeps its name in every
        // language of Windows (File Explorer does not).
        return
        [
            new CardSample
            {
                Entry = Sample(-1, ClipKind.Text, Week(), now.AddMinutes(-5), "Notepad++", carriesMarks: true, edited: now.AddMinutes(-2)),
                Groups = [new ClipGroup(GroupId, UiText.Translate("Groups"), GroupGlyph, SortOrder: 0, ItemCount: 1)],
                HasDraft = true,
            },
            new CardSample
            {
                Entry = Sample(-2, ClipKind.Image, "Image · 1920 × 1080", now.AddMinutes(-8), WindowsScreenshots.SnippingToolName, size: (1920, 1080)),
            },
            new CardSample
            {
                Entry = Sample(-3, ClipKind.RichText, UiText.Translate("Formatted text"), now.AddMinutes(-3), "Microsoft Word", formatted: true),
            },
            new CardSample { Entry = Sample(-4, ClipKind.Link, "https://github.com/Nucs/BetterClipboard", now.AddMinutes(-6), "Microsoft Edge") },
            new CardSample { Entry = Sample(-5, ClipKind.Files, "Budget.xlsx\nPlan.docx", now.AddMinutes(-4), "Total Commander") },
            new CardSample { Entry = Sample(-6, ClipKind.Color, "#E07A5F", now.AddMinutes(-7), "PowerToys") },
            new CardSample
            {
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
            new CardSample { Command = new ShellCommand(ShellKind.Cmd, "ipconfig /all", count: 2, now.AddMinutes(-9), ShellSources.CmdName) },
        ];
    }

    /// <summary>A stand-in entry: a negative id no stored entry has, and the facts its card shows.</summary>
    /// <param name="id">The id (negative).</param>
    /// <param name="kind">The kind.</param>
    /// <param name="preview">What the card shows.</param>
    /// <param name="copied">When it was copied.</param>
    /// <param name="app">The app it came from.</param>
    /// <param name="carriesMarks">Whether it has what a user or an integration adds: a title, a pin, a group, a document's name.</param>
    /// <param name="edited">When its text was edited since, or <see langword="null"/>.</param>
    /// <param name="size">A picture's size in pixels, or <see langword="null"/>.</param>
    /// <param name="formatted">Whether it keeps its formatting.</param>
    /// <returns>The entry.</returns>
    private static ClipEntry Sample(
        long id,
        ClipKind kind,
        string preview,
        DateTimeOffset copied,
        string app,
        bool carriesMarks = false,
        DateTimeOffset? edited = null,
        (int Width, int Height)? size = null,
        bool formatted = false) => new()
    {
        Id = id,
        Kind = kind,
        Preview = preview,
        CreatedUtc = copied,
        LastUsedUtc = copied,
        UseCount = 1,
        Origin = ClipOrigin.Captured,
        SourceAppName = app,
        SourceTitle = carriesMarks ? "new 3" : null,
        Title = carriesMarks ? new CardTitle(UiText.Translate("Your title"), TitlePlace.Start, HidesSource: false) : null,
        IsPinned = carriesMarks,
        GroupIds = carriesMarks ? [GroupId] : [],
        EditedUtc = edited,
        ImageWidth = size?.Width,
        ImageHeight = size?.Height,
        FormatNames = formatted ? [ClipFormatNames.UnicodeText, ClipFormatNames.Html] : [ClipFormatNames.UnicodeText],
    };

    /// <summary>
    /// The days of the week, one a line, in the interface language: a text longer than its card that needs no translation of
    /// its own, since Windows knows the names.
    /// </summary>
    /// <returns>Seven lines, starting with the first day of the week there.</returns>
    private static string Week()
    {
        var format = UiText.DateCulture(CultureInfo.CurrentUICulture).DateTimeFormat;
        return string.Join('\n', Enumerable.Range(0, 7).Select(day => format.GetDayName((DayOfWeek)(((int)format.FirstDayOfWeek + day) % 7))));
    }
}
