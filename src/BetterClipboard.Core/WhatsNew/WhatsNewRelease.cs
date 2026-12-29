using BetterClipboard.Core.Updates;

namespace BetterClipboard.Core.WhatsNew;

/// <summary>
/// One version as the What's new window shows it (CLAUDE.md §2.96), its words already in the reader's language: made by
/// <see cref="WhatsNewCatalog"/> from the files inside the program, so it needs no network and is the same in every edition.
/// </summary>
/// <param name="Version">The version, without a development build's suffix.</param>
/// <param name="Date">The day it was released; <see langword="null"/> until that is known, so a version in the making shows none.</param>
/// <param name="Features">What is new with a story and pictures of its own, the most important first: that one gets the big tile.</param>
/// <param name="Also">Smaller news, a line each under the stories.</param>
/// <param name="Fixes">What was fixed, by area.</param>
public sealed record WhatsNewRelease(
    SemanticVersion Version,
    DateOnly? Date,
    IReadOnlyList<WhatsNewFeature> Features,
    IReadOnlyList<WhatsNewNote> Also,
    IReadOnlyList<WhatsNewFixGroup> Fixes)
{
    /// <summary>How many new things there are, the small ones included.</summary>
    public int NewCount => Features.Count + Also.Count;

    /// <summary>How many fixes there are in all areas.</summary>
    public int FixCount => Fixes.Sum(group => group.Lines.Count);
}

/// <summary>A new thing with a tile, a story and pictures.</summary>
/// <param name="Id">Its name in the content file; never shown.</param>
/// <param name="Title">What it is called: on its tile, over its story and in the list of versions.</param>
/// <param name="Summary">One or two short sentences for the tile, plain text.</param>
/// <param name="Text">
/// The release notes' paragraph for the story, with their Markdown: keys in backticks, names of the interface in asterisks,
/// and a link to a card of Settings as <c>https://settings/{the card's English title}</c>
/// (<see cref="WhatsNewCatalog.SettingsCard"/>).
/// </param>
/// <param name="Action">What its button does.</param>
/// <param name="Card">For <see cref="WhatsNewAction.Settings"/>: the English title of the card to go to; <see langword="null"/> opens Settings alone.</param>
/// <param name="Scenes">Its pictures and clips, in order; at least one.</param>
public sealed record WhatsNewFeature(
    string Id,
    string Title,
    string Summary,
    string Text,
    WhatsNewAction Action,
    string? Card,
    IReadOnlyList<PictureScene> Scenes);

/// <summary>What the button beside a story does.</summary>
public enum WhatsNewAction
{
    /// <summary>There is no button: nothing to open for a change that works by itself.</summary>
    None,

    /// <summary>"Open the panel".</summary>
    Panel,

    /// <summary>"Show in Settings", at the feature's card.</summary>
    Settings,
}

/// <summary>A smaller new thing: a name and a sentence.</summary>
/// <param name="Title">The name, shown bold.</param>
/// <param name="Text">The sentence, with the notes' Markdown.</param>
public sealed record WhatsNewNote(string Title, string Text);

/// <summary>The fixes of one area.</summary>
/// <param name="Area">The area ("Win+V and typing"); empty where the version's notes named none.</param>
/// <param name="Lines">A line each, saying what works now, with the notes' Markdown.</param>
public sealed record WhatsNewFixGroup(string Area, IReadOnlyList<string> Lines);
