using BetterClipboard.Core.Content;
using BetterClipboard.Core.Everything;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Prompts;
using BetterClipboard.Core.Shells;

namespace BetterClipboard.Core.Presentation;

/// <summary>
/// Words the pieces of a card's first line — "Notepad++", "new 3", "5 min ago", "edited 2 min ago", "3 files" — in the interface
/// language, each with the part of a card it is, so any of them can be hidden (CLAUDE.md §2.87).
/// </summary>
/// <remarks>
/// Until 2026-12-22 the card's view model built them, out of the unit tests' reach; here every kind of card is tested with every
/// part hidden. <see cref="CardCaption"/> joins them into one line, which in a right-to-left language reads from the first piece,
/// at the right. Pure: the caller passes the clock.
/// </remarks>
public static class CaptionPieces
{
    /// <summary>
    /// A history entry's pieces: the app and the document inside it, the time, the edit, and the kind's details.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="newerTime">
    /// A newer time than the entry's last use that its merged tab placed it by (its content happened again in the other app), or
    /// <see langword="null"/>; the newer of the two shows, so the time matches the card's place in the list.
    /// </param>
    /// <param name="now">The time the relative times are worded from.</param>
    /// <returns>The pieces, in the line's order; always at least the time.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="entry"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<CaptionPiece> ForEntry(ClipEntry entry, DateTimeOffset? newerTime, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var pieces = new List<CaptionPiece>(5);
        if (!string.IsNullOrWhiteSpace(entry.SourceAppName))
        {
            // Stored in English (the tabs filter by it); a name BetterClipboard made up is shown in the interface language.
            pieces.Add(new CaptionPiece(CardPart.App, SourceNames.Display(entry.SourceAppName)));
        }
        else if (entry.Origin == ClipOrigin.Captured)
        {
            // A live copy whose producer could not be identified (protected process, exited too fast).
            pieces.Add(new CaptionPiece(CardPart.App, UiText.Translate("Unknown app")));
        }

        // The document inside the app, when an integration knows it: a Notepad++ tab's name ("Notepad++ · new 3 · …").
        // Its own statement, after the app's: chained to the app's if/else, a known app without a title read
        // "Notepad++ · Unknown app" (found in the live check, 2026-11-08).
        if (!string.IsNullOrWhiteSpace(entry.SourceTitle))
        {
            pieces.Add(new CaptionPiece(CardPart.Document, entry.SourceTitle));
        }

        // Imported items (Windows never records their producer) show no source at all rather than a
        // placeholder label repeated on every card. In a merged tab the time is the newer of the last use and the time the
        // content happened again in the other app: the time the card's place in the list follows.
        var time = newerTime is { } newer && newer > entry.LastUsedUtc ? newer : entry.LastUsedUtc;
        pieces.Add(new CaptionPiece(CardPart.Time, RelativeTimeFormatter.Format(time, now)));

        // A text replaced in place keeps the card's place (its time above); the edit is a time of its own. Shown only while it
        // is the newer of the two: a later copy of the same text moves the card, and then says it all.
        if (entry.EditedUtc is { } edited && edited > entry.LastUsedUtc)
        {
            pieces.Add(new CaptionPiece(CardPart.Edited, UiText.Format($"edited {RelativeTimeFormatter.Format(edited, now)}"), UiText.Translate("edited")));
        }
        else if (entry.Origin == ClipOrigin.Edited)
        {
            // A card the editor saved as a card of its own (CLAUDE.md §2.71): its time is the save's, and it says it is an edit.
            pieces.Add(new CaptionPiece(CardPart.Edited, UiText.Translate("edited")));
        }

        if (DetailsOf(entry) is { } details)
        {
            pieces.Add(new CaptionPiece(CardPart.Details, details));
        }

        return pieces;
    }

    /// <summary>
    /// The pieces of "Everything · 5 min ago · opened 3 times": Everything keeps one row per file, not one per opening, so a pick
    /// says when it was last opened (when Everything knows it) and how often.
    /// </summary>
    /// <param name="pick">The file or folder opened in Everything.</param>
    /// <param name="now">The time the relative times are worded from.</param>
    /// <returns>The pieces, in the line's order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="pick"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<CaptionPiece> ForPick(EverythingPick pick, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(pick);
        var pieces = new List<CaptionPiece>(3) { new(CardPart.App, "Everything") };
        if (pick.LastOpened is { } opened)
        {
            pieces.Add(new CaptionPiece(CardPart.Time, RelativeTimeFormatter.Format(opened, now)));
        }

        pieces.Add(new CaptionPiece(CardPart.Details, UiText.Plural(pick.RunCount, $"opened once", $"opened {pick.RunCount:N0} times")));
        return pieces;
    }

    /// <summary>
    /// The pieces of "Claude Code · BetterClipboard · 5 min ago · sent 3 times · 1 image": the agent and the project folder of
    /// the last send (where it came from), when, how often, and the images it carried (archived as a count only).
    /// </summary>
    /// <param name="prompt">The archive row.</param>
    /// <param name="now">The time the relative times are worded from.</param>
    /// <returns>The pieces, in the line's order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="prompt"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<CaptionPiece> ForPrompt(PromptSummary prompt, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        var pieces = new List<CaptionPiece>(5) { new(CardPart.App, PromptAgents.NameOf(prompt.Agent)) };
        if (ProjectName(prompt.Project) is { } project)
        {
            pieces.Add(new CaptionPiece(CardPart.Document, project));
        }

        pieces.Add(new CaptionPiece(CardPart.Time, RelativeTimeFormatter.Format(prompt.LastSentUtc, now)));
        if (prompt.Sends > 1)
        {
            pieces.Add(new CaptionPiece(CardPart.Details, UiText.Plural(prompt.Sends, $"sent once", $"sent {prompt.Sends:N0} times")));
        }

        if (prompt.ImageCount > 0)
        {
            pieces.Add(new CaptionPiece(CardPart.Details, UiText.Plural(prompt.ImageCount, $"{prompt.ImageCount:N0} image", $"{prompt.ImageCount:N0} images")));
        }

        return pieces;
    }

    /// <summary>
    /// The pieces of "PowerShell · typed 3 times", "Command Prompt · 5 min ago · typed once": where it was typed, when (only
    /// cmd commands have a time — PowerShell's file keeps none, and a made-up one would mislead), and how often.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <param name="now">The time the relative times are worded from.</param>
    /// <returns>The pieces, in the line's order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="command"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<CaptionPiece> ForCommand(ShellCommand command, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(command);

        // The shell's name is BetterClipboard's own words ("Command Prompt", "PowerShell in VS Code"): shown translated.
        var pieces = new List<CaptionPiece>(3) { new(CardPart.App, SourceNames.Display(command.Source)) };
        if (command.LastSeen is { } seen)
        {
            pieces.Add(new CaptionPiece(CardPart.Time, RelativeTimeFormatter.Format(seen, now)));
        }

        pieces.Add(new CaptionPiece(CardPart.Details, UiText.Plural(command.Count, $"typed once", $"typed {command.Count:N0} times")));
        return pieces;
    }

    /// <summary>
    /// What is worth knowing about an entry's kind: a picture's size in pixels, the number of files, "path", "formatted".
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <returns>The words, or <see langword="null"/> for a plain text, a link or a color.</returns>
    private static string? DetailsOf(ClipEntry entry)
    {
        if (entry.Kind == ClipKind.Image && entry is { ImageWidth: > 0 and var width, ImageHeight: > 0 and var height })
        {
            return UiText.PixelSize(width, height);
        }

        if (entry.Kind == ClipKind.Files)
        {
            // The stored preview, which stays English whatever the interface language: its "+3 more" line says it was cut,
            // and only that line, not a file called "one more.txt".
            int count = entry.Preview.Split('\n').Length;
            return ContentClassifier.FilesLeftOut(entry.Preview) > 0
                ? UiText.Translate("many files")
                : UiText.Plural(count, $"{count:N0} file", $"{count:N0} files");
        }

        if (entry.IsPathText)
        {
            // Tells why a text card shows up in the Files tab (and wins over "formatted" for a path copied
            // from a web page).
            return UiText.Plural(entry.PathCount, $"path", $"{entry.PathCount:N0} paths");
        }

        return entry.HasRichFormats && entry.Kind == ClipKind.RichText ? UiText.Translate("formatted") : null;
    }

    /// <summary>The last folder of a project path ("BetterClipboard" for <c>K:\source\BetterClipboard</c>), or <see langword="null"/>.</summary>
    /// <param name="project">The project path, or <see langword="null"/>.</param>
    /// <returns>The folder name.</returns>
    private static string? ProjectName(string? project)
    {
        if (string.IsNullOrWhiteSpace(project))
        {
            return null;
        }

        // Codex on Windows may record a WSL or POSIX-style cwd: split on both separators.
        var trimmed = project.TrimEnd('\\', '/');
        int cut = trimmed.LastIndexOfAny(['\\', '/']);
        var name = cut >= 0 ? trimmed[(cut + 1)..] : trimmed;
        return name.Length > 0 ? name : trimmed;
    }
}
