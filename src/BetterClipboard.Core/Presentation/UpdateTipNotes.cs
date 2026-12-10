using BetterClipboard.Core.Updates;

namespace BetterClipboard.Core.Presentation;

/// <summary>
/// Which part of a release's notes the panel's update tip shows under "What is new": the language line, then the notes
/// from their first lead-in up to the downloads table.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why only a part.</b> The owner chose the tip's notes on 2026-12-10 ("Scrolling notes": the whole notes, drawn as
/// in the update dialog, in a box that scrolls), and the same pick said where they start and end: at the first lead-in,
/// with no install command and no downloads table. Every release's notes open with its title line and the install
/// command, and end with the downloads table and the code-signing note (CLAUDE.md §3.1's format). In a 400-DIP tip
/// they would take the first screenful and the last; the dialog keeps the notes whole.
/// </para>
/// <para>
/// <b>The rules</b> (<see cref="Select"/>):
/// <list type="bullet">
/// <item>The language line (<c>**ENG** / [简体中文](…)</c>, or a translation's <c>[ENG](…) / **简体中文**</c>) stays first, so the
/// tip switches languages as the dialog does. It is the first block before the first lead-in that holds a link
/// <see cref="ReleaseNotesLanguages.LanguageOfLink"/> maps; its bold <c>ENG</c> never counts as a lead-in.</item>
/// <item>Everything else before the first lead-in goes: the title line, a contributor's thank-you line, the install
/// command. A lead-in is a paragraph or a list item whose first run that is not white space is bold
/// (<see cref="IsLeadIn"/>): <c>**Titles come first.**</c>, <c>**Fixed**</c>.</item>
/// <item>The downloads table goes, with everything after it (the code-signing note, and the footer older pages still
/// carry): the last table whose cells link a release asset (<c>/releases/download/</c>, <see cref="LinksReleaseAsset"/>).
/// A table that links no asset is content and stays.</item>
/// <item>Notes without a lead-in keep their beginning, and notes without a downloads table keep their end: nothing is
/// taken that the rules cannot place.</item>
/// </list>
/// </para>
/// <para>Pure: the panel parses, this selects, the renderer draws. Unit-tested in <c>UpdateTipTests.cs</c>.</para>
/// </remarks>
public static class UpdateTipNotes
{
    /// <summary>
    /// The part of one release's parsed notes the tip shows (class remarks).
    /// </summary>
    /// <param name="blocks">The release's notes in the language shown, parsed (<see cref="MarkdownParser.Parse(string?)"/>).</param>
    /// <param name="variants">The release's notes, split into their languages (<see cref="ReleaseNotesLanguages.Split"/>): they tell a language line from an ordinary link.</param>
    /// <param name="releasePage">The release's web page (<see cref="ReleaseInfo.PageUrl"/>), or <see langword="null"/> when unknown; a translation's <c>ENG</c> links there.</param>
    /// <returns>
    /// The blocks to draw, in reading order: the language line when there is one, then the notes from the first lead-in
    /// up to the downloads table. The same list when nothing is taken; empty for empty notes.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="blocks"/> or <paramref name="variants"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<MarkdownBlock> Select(IReadOnlyList<MarkdownBlock> blocks, ReleaseNotesVariants variants, Uri? releasePage)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentNullException.ThrowIfNull(variants);

        int languageLine = -1;
        int leadIn = -1;
        for (int i = 0; i < blocks.Count; i++)
        {
            // The language line is looked for only until the first lead-in: it opens the notes, and its bold "ENG" would
            // otherwise be taken for the first lead-in. A link to a translation further down is an ordinary link.
            if (languageLine < 0 && HoldsLanguageLink(blocks[i], variants, releasePage))
            {
                languageLine = i;
                continue;
            }

            if (IsLeadIn(blocks[i]))
            {
                leadIn = i;
                break;
            }
        }

        // No lead-in: the notes keep their beginning, the language line among it in its own place.
        int start = leadIn >= 0 ? leadIn : 0;
        int end = blocks.Count;
        for (int i = blocks.Count - 1; i >= start; i--)
        {
            if (blocks[i] is MarkdownTable table && LinksReleaseAsset(table))
            {
                end = i;
                break;
            }
        }

        if (start == 0 && end == blocks.Count)
        {
            return blocks;
        }

        var selected = new List<MarkdownBlock>(end - start + 1);
        if (leadIn >= 0 && languageLine >= 0)
        {
            selected.Add(blocks[languageLine]);
        }

        for (int i = start; i < end; i++)
        {
            selected.Add(blocks[i]);
        }

        return selected;
    }

    /// <summary>
    /// Whether a block opens a part of the notes: a paragraph or a list item whose first run that is not white space is
    /// bold (<c>**Back after a crash.** If …</c>, <c>**Fixed**</c>).
    /// </summary>
    /// <param name="block">The block.</param>
    /// <returns><see langword="true"/> for a lead-in; <see langword="false"/> for any other block, a heading included.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="block"/> is <see langword="null"/>.</exception>
    public static bool IsLeadIn(MarkdownBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);
        var inlines = block switch
        {
            MarkdownParagraph paragraph => paragraph.Inlines,
            MarkdownListItem item => item.Inlines,
            _ => null,
        };
        if (inlines is null)
        {
            return false;
        }

        foreach (var inline in inlines)
        {
            // A run of blanks before the bold text (a line that starts with a space the parser kept) does not decide.
            if (string.IsNullOrWhiteSpace(inline.Text))
            {
                continue;
            }

            return inline.Style.HasFlag(MarkdownStyle.Bold);
        }

        return false;
    }

    /// <summary>
    /// Whether a table links a release's asset (a cell's run links an address whose path holds <c>/releases/download/</c>):
    /// what tells the downloads table from a table that is part of the notes.
    /// </summary>
    /// <param name="table">The table.</param>
    /// <returns><see langword="true"/> when one of its cells links a release asset.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="table"/> is <see langword="null"/>.</exception>
    public static bool LinksReleaseAsset(MarkdownTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        foreach (var row in table.Rows)
        {
            foreach (var cell in row.Cells)
            {
                foreach (var inline in cell)
                {
                    // The parser keeps absolute http(s) links only; the check stays safe for any other (AbsolutePath throws
                    // for a relative address).
                    if (inline.Link is { IsAbsoluteUri: true } link &&
                        link.AbsolutePath.Contains("/releases/download/", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>Whether a block holds a link that switches the notes' language (a language line's).</summary>
    /// <param name="block">The block.</param>
    /// <param name="variants">The release's notes, split.</param>
    /// <param name="releasePage">The release's web page, or <see langword="null"/> when unknown.</param>
    /// <returns><see langword="true"/> when one of the block's runs links a language of the release.</returns>
    private static bool HoldsLanguageLink(MarkdownBlock block, ReleaseNotesVariants variants, Uri? releasePage)
    {
        // A release without translations has no language line: LanguageOfLink answers null for every link then.
        if (!variants.HasTranslations || block is not MarkdownParagraph paragraph)
        {
            return false;
        }

        foreach (var inline in paragraph.Inlines)
        {
            if (inline.Link is { } link && ReleaseNotesLanguages.LanguageOfLink(link, variants, releasePage) is not null)
            {
                return true;
            }
        }

        return false;
    }
}
