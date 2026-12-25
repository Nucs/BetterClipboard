using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using BetterClipboard.Core.Content;
using BetterClipboard.Core.Editions;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Startup;
using BetterClipboard.Core.Updates;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Keeps the interface fully translatable as the code changes: every English text the code hands to UiText has a catalog
/// entry, every entry is still used, every template list (texts a component words in English and the interface
/// translates afterwards) is in the catalogs, and the pieces of the gap work read right in Chinese.
/// </summary>
/// <remarks>
/// Before these guards, a text worded in C# without its catalog entry showed in English in the Chinese interface, and
/// nothing failed: 213 such texts were found on 2026-11-08 (CLAUDE.md §2.37). The source scans read the repository's
/// <c>src</c> folder, so they run wherever the tests build.
/// </remarks>
public sealed class TranslationCoverageTests
{
    /// <summary>A fixed "now" (a Sunday) for the date checks.</summary>
    private static readonly DateTimeOffset Now = new(2026, 11, 8, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Every literal passed straight to <c>UiText.Translate</c> or <c>UiText.Format</c>, and every constant passed to them,
    /// is an English catalog entry; otherwise it would show in English in every other language.
    /// </summary>
    [Fact]
    public void EveryTextTheCodeTranslatesHasAnEntry()
    {
        var constants = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var sources = SourceFiles().Select(file => (File: file, Code: CSharpSourceScanner.StripComments(File.ReadAllText(file)))).ToList();
        foreach (var (_, code) in sources)
        {
            var literals = CSharpSourceScanner.Literals(code).ToDictionary(l => l.Start);
            foreach (Match constant in Regex.Matches(code, @"const string (\w+) = "))
            {
                if (literals.TryGetValue(constant.Index + constant.Length, out var literal))
                {
                    (constants.TryGetValue(constant.Groups[1].Value, out var values) ? values : constants[constant.Groups[1].Value] = []).Add(literal.Text);
                }
            }
        }

        var missing = new List<string>();
        foreach (var (file, code) in sources)
        {
            var literals = CSharpSourceScanner.Literals(code);
            var byStart = literals.ToDictionary(l => l.Start);
            foreach (Match call in Regex.Matches(code, @"UiText\.(Translate|Format)\("))
            {
                int open = call.Index + call.Length;
                int close = ClosingParenthesis(code, open, literals);

                // The text is the first argument, or the second one of Format(provider, $"…").
                var first = byStart.GetValueOrDefault(SkipSpace(code, open));
                var text = first ?? (call.Groups[1].Value == "Format" && TopLevelComma(code, open, close, literals) is int comma
                    ? byStart.GetValueOrDefault(SkipSpace(code, comma + 1))
                    : null);
                if (text is not null && !HasEntry(text.Text))
                {
                    missing.Add($"{Path.GetFileName(file)}: {text.Text}");
                }

                // Constants named anywhere in the arguments (outside string literals): a key hint chosen by a ternary.
                foreach (Match name in Regex.Matches(WithoutLiterals(code, open, close, literals), @"\b[A-Z]\w*\b"))
                {
                    if (constants.TryGetValue(name.Value, out var values) && !values.Any(HasEntry))
                    {
                        missing.Add($"{Path.GetFileName(file)}: {name.Value} = {values[0]}");
                    }
                }
            }
        }

        Assert.True(missing.Count == 0, "No catalog entry for:\n" + string.Join("\n", missing.Distinct()));
    }

    /// <summary>
    /// No sentence of the app's code goes to the screen past the catalogs: neither a property (a label, an empty state, a
    /// status line) nor a call that shows or speaks text takes a literal that did not go through <c>UiText</c>.
    /// </summary>
    /// <remarks>
    /// The guard above only sees texts that are handed to <c>UiText</c>. The Files tab's empty state never was: it read
    /// "Copy files in Explorer, or copy a path such as …" in every language from 2026-10-01 to 2026-12-23, through three
    /// sweeps for exactly such texts. Two words make a sentence here; single words are names and keys ("BetterClipboard",
    /// "Ctrl+P"). A text that goes through a variable first is not seen: the pseudo-translated build finds those
    /// (docs/localization.md).
    /// </remarks>
    [Fact]
    public void NoSentenceIsShownPastTheCatalogs()
    {
        var bare = new List<string>();
        foreach (string file in SourceFiles().Where(file => file.Contains("BetterClipboard.App", StringComparison.Ordinal)))
        {
            bare.AddRange(SentencesPastTheCatalogs(CSharpSourceScanner.StripComments(File.ReadAllText(file))).Select(found => $"{Path.GetFileName(file)}:{found}"));
        }

        Assert.True(bare.Count == 0, "Shown without a catalog (use UiText):\n" + string.Join("\n", bare));
    }

    /// <summary>
    /// The scan behind <see cref="NoSentenceIsShownPastTheCatalogs"/> finds what it is there for, and only that: a guard
    /// that reads nothing would pass for ever.
    /// </summary>
    /// <param name="code">A line of code.</param>
    /// <param name="found">How many sentences of it are shown past the catalogs.</param>
    [Theory]
    [InlineData("""EmptyMessage = @"Copy a path such as C:\folder.";""", 1)]
    [InlineData("""box.Text = paused ? "Capture is paused" : UiText.Translate("Capture is on");""", 1)]
    [InlineData("""var block = new TextBlock { Text = "Two words", Tag = name };""", 1)]
    [InlineData("""ToolTipService.SetToolTip(button, "Two words");""", 1)]
    [InlineData("""tray.ShowNotification(UiText.Translate("Two words"), $"{count} more words");""", 1)]
    [InlineData("""EmptyMessage = UiText.Translate("Two words");""", 0)]
    [InlineData("""EmptyMessage = UiText.Format($"Two words {UiText.Translate("and two more")}");""", 0)]
    [InlineData("""Title = "BetterClipboard";""", 0)]
    [InlineData("""worker.Name = "BetterClipboard.Commands";""", 0)]
    [InlineData("""private const string MultiSelectHint = "Two words";""", 0)]
    [InlineData("""if (Title == "Two words") { return; }""", 0)]
    [InlineData("""string reason = "two words for the log";""", 0)]
    [InlineData("""AppLog.Info("Two words");""", 0)]
    public void SentencesPastTheCatalogs_FindsOnlyWhatIsShown(string code, int found) =>
        Assert.Equal(found, SentencesPastTheCatalogs(CSharpSourceScanner.StripComments(code)).Count);

    /// <summary>
    /// The sentences of a source that go to the screen without <c>UiText</c>: literals of two words or more on the right of
    /// an assignment to a property, or among the arguments of a call that shows or speaks text.
    /// </summary>
    /// <param name="code">C# source, comments blanked.</param>
    /// <returns>The line number and the text of each.</returns>
    private static List<string> SentencesPastTheCatalogs(string code)
    {
        var literals = CSharpSourceScanner.Literals(code);
        var sentences = literals.Where(literal => Regex.IsMatch(Regex.Replace(literal.Text, @"\{\d[^}]*\}", " "), @"\p{L}{2,}[,.;:!?]*\s+\p{L}{2,}")).ToList();
        if (sentences.Count == 0)
        {
            return [];
        }

        // Everything between the parentheses of a UiText call, values included: a name inside a translated sentence is a value.
        var translated = Regex.Matches(code, @"\bUiText\.\w+\(")
            .Select(call => (Start: call.Index, End: ClosingParenthesis(code, call.Index + call.Length, literals))).ToList();
        var shown = new List<(int Start, int End)>();

        // "Text = …" at the start of a statement, after a dot or in an initializer: what stands before the name of a
        // declaration ("const string Hint = …") is its type.
        foreach (Match assignment in Regex.Matches(code, @"(?:(?<=[;{}(,.?:)\]]\s*)|(?<==>\s*)|^\s*)\b[A-Z]\w*\s*=(?![=>])", RegexOptions.Multiline))
        {
            shown.Add((assignment.Index, EndOfExpression(code, assignment.Index + assignment.Length, literals)));
        }

        foreach (Match call in Regex.Matches(code, @"\b(?:SetName|SetHelpText|SetFullDescription|SetItemStatus|SetToolTip|SetTooltip|ShowNotification|TrayMenuItem|MenuItem|ShowError)\("))
        {
            shown.Add((call.Index, ClosingParenthesis(code, call.Index + call.Length, literals)));
        }

        return sentences
            .Where(sentence => shown.Any(range => Within(sentence, range)) && !translated.Any(range => Within(sentence, range)))
            .Select(sentence => $"{code.AsSpan(0, sentence.Start).Count('\n') + 1}: {sentence.Text}")
            .ToList();

        static bool Within(CSharpSourceScanner.Literal literal, (int Start, int End) range) => literal.Start > range.Start && literal.Start < range.End;
    }

    /// <summary>
    /// No list the interface shows is joined with English's comma. Every catalog has its language's separator
    /// (<c>UiText.Translate(", ")</c>, Chinese <c>、</c>), and a plain comma stands out between its words.
    /// </summary>
    /// <remarks>
    /// <see cref="NoSentenceIsShownPastTheCatalogs"/> looks for words, and a separator has none: the group names of "Nothing in
    /// Work, Home or Ideas yet" were joined past the catalogs from the first merged view on, and Settings' "Also found as: …"
    /// was written the same way. Only the folders the interface is worded in are read: a list for the log keeps the comma.
    /// </remarks>
    [Fact]
    public void ListsAreJoinedWithTheLanguagesSeparator()
    {
        string[] folders = ["Views", "ViewModels", "Controls", "Presentation"];
        var plain = new List<string>();
        foreach (string file in SourceFiles().Where(file => folders.Contains(Path.GetFileName(Path.GetDirectoryName(file)))))
        {
            plain.AddRange(ListsJoinedPastTheCatalogs(CSharpSourceScanner.StripComments(File.ReadAllText(file))).Select(found => $"{Path.GetFileName(file)}:{found}"));
        }

        Assert.True(plain.Count == 0, "Joined with English's comma (use UiText.Translate(\", \")):\n" + string.Join("\n", plain));
    }

    /// <summary>
    /// The scan behind <see cref="ListsAreJoinedWithTheLanguagesSeparator"/> finds what it is there for, and only that: a guard
    /// that reads nothing would pass for ever.
    /// </summary>
    /// <param name="code">A line of code.</param>
    /// <param name="found">How many lists of it are joined past the catalogs.</param>
    [Theory]
    [InlineData("""string names = string.Join(", ", phrases);""", 1)]
    [InlineData("""return $"{string.Join(", ", names)} {conjunction} {last}";""", 1)]
    [InlineData("""text.AppendJoin(", ", names);""", 1)]
    [InlineData("""string names = string.Join(UiText.Translate(", "), phrases);""", 0)]
    [InlineData("""AppLog.Info($"The buttons: {string.Join(", ", order)}.");""", 0)]
    [InlineData("""string key = string.Join(",", ids);""", 0)]
    public void ListsJoinedPastTheCatalogs_FindsOnlyWhatIsShown(string code, int found) =>
        Assert.Equal(found, ListsJoinedPastTheCatalogs(CSharpSourceScanner.StripComments(code)).Count);

    /// <summary>The lists of a source that are joined with a comma and a space typed into the code, log lines left out.</summary>
    /// <param name="code">C# source, comments blanked.</param>
    /// <returns>The line number and the code of each.</returns>
    private static List<string> ListsJoinedPastTheCatalogs(string code) => code.Split('\n')
        .Select((line, index) => (Code: line.Trim(), Number: index + 1))
        .Where(line => line.Code.Contains("Join(\", \"", StringComparison.Ordinal) && !line.Code.Contains("AppLog.", StringComparison.Ordinal))
        .Select(line => $"{line.Number}: {line.Code}")
        .ToList();

    /// <summary>
    /// A line the interface puts together from pieces takes the language's direction, through <c>UiText.JoinLine</c>. Typed into
    /// the code as "{name} · {count}", its pieces stand from left to right in every language.
    /// </summary>
    /// <remarks>
    /// Two Hebrew pieces read right all the same, so nobody noticed; an English name beside a Hebrew count does not. The tip of a
    /// group's icon was such a line: "Work · 5 items", with the count where a Hebrew reader starts.
    /// </remarks>
    [Fact]
    public void LinesOfPiecesTakeTheLanguagesDirection()
    {
        string[] folders = ["Views", "ViewModels", "Controls"];
        var plain = new List<string>();
        foreach (string file in SourceFiles().Where(file => folders.Contains(Path.GetFileName(Path.GetDirectoryName(file)))))
        {
            plain.AddRange(LinesJoinedPastTheCatalogs(CSharpSourceScanner.StripComments(File.ReadAllText(file))).Select(found => $"{Path.GetFileName(file)}:{found}"));
        }

        Assert.True(plain.Count == 0, "Pieces joined in the code (use UiText.JoinLine(\" · \", …)):\n" + string.Join("\n", plain));
    }

    /// <summary>
    /// The scan behind <see cref="LinesOfPiecesTakeTheLanguagesDirection"/> finds what it is there for, and only that: a guard
    /// that reads nothing would pass for ever.
    /// </summary>
    /// <param name="code">A line of code.</param>
    /// <param name="found">How many lines of pieces are joined past the catalogs in it.</param>
    [Theory]
    [InlineData("""ToolTipService.SetToolTip(button, $"{group.Name} · {count}\n{hint}");""", 1)]
    [InlineData("""Meta = $"{size} · {Describe(kind, "a word")}";""", 1)]
    [InlineData("""Meta = UiText.JoinLine(" · ", [size, kind]);""", 0)]
    [InlineData("""Text = UiText.Format($"{maker} · separate app");""", 0)]
    [InlineData("""Text = UiText.Format($"{maker} · {license}");""", 0)]
    [InlineData("""string key = $"{kind}:{id}";""", 0)]
    public void LinesJoinedPastTheCatalogs_FindsOnlyWhatIsShown(string code, int found) =>
        Assert.Equal(found, LinesJoinedPastTheCatalogs(CSharpSourceScanner.StripComments(code)).Count);

    /// <summary>The literals of a source that hold two values with a middle dot between them and no word, outside UiText's calls.</summary>
    /// <param name="code">C# source, comments blanked.</param>
    /// <returns>The line number and the text of each.</returns>
    private static List<string> LinesJoinedPastTheCatalogs(string code)
    {
        var literals = CSharpSourceScanner.Literals(code);
        var translated = Regex.Matches(code, @"\bUiText\.\w+\(")
            .Select(call => (Start: call.Index, End: ClosingParenthesis(code, call.Index + call.Length, literals))).ToList();
        return literals
            .Where(literal => literal.Text.Contains("} · {", StringComparison.Ordinal)
                && !Regex.IsMatch(Regex.Replace(literal.Text, @"\{\d[^}]*\}", " "), @"\p{L}")
                && !translated.Any(range => literal.Start > range.Start && literal.Start < range.End))
            .Select(literal => $"{code.AsSpan(0, literal.Start).Count('\n') + 1}: {literal.Text}")
            .ToList();
    }

    /// <summary>
    /// Sentences that the code puts one after the other go through <c>UiText.JoinSentences</c>: the space typed between them is a
    /// hole in Chinese, whose full stop is as wide as a character.
    /// </summary>
    [Fact]
    public void SentencesAreJoinedAsTheirLanguageWritesThem()
    {
        var typed = SourceFiles()
            .SelectMany(file => Regex.Matches(CSharpSourceScanner.StripComments(File.ReadAllText(file)), @"UiText\.JoinLine\(\s*"" ""\s*,.*")
                .Select(call => $"{Path.GetFileName(file)}: {call.Value.Trim()}"))
            .ToList();
        Assert.True(typed.Count == 0, "Sentences joined with a typed space (use UiText.JoinSentences(…)):\n" + string.Join("\n", typed));
    }

    /// <summary>
    /// A picture's size is written by <c>UiText.PixelSize</c> alone: typed into a text ("{0} × {1}"), it turns around in Hebrew. The
    /// log, which is English, and the word the history stores may type it.
    /// </summary>
    [Fact]
    public void SizesAreWrittenInOnePlace()
    {
        Assert.DoesNotContain(UiText.English.Strings.Keys, key => key.Contains('×'));

        var typed = SourceFiles()
            .SelectMany(file => CSharpSourceScanner.StripComments(File.ReadAllText(file)).Split('\n')
                .Where(line => Regex.IsMatch(line, @"\}\s*×\s*\{") && !line.Contains("AppLog.", StringComparison.Ordinal))
                .Select(line => $"{Path.GetFileName(file)}: {line.Trim()}"))
            .ToList();
        Assert.Equal(2, typed.Count);
        Assert.Contains(typed, line => line.StartsWith("UiText.cs: ", StringComparison.Ordinal));
        Assert.Contains(typed, line => line.StartsWith("ContentClassifier.cs: ", StringComparison.Ordinal) && line.Contains("ImagePreview", StringComparison.Ordinal));
    }

    /// <summary>
    /// A text that introduces a value holds the value's place, so none ends in ": ". Without a place the code glues the value on
    /// behind it, and a right-to-left language embeds only the text: "Import failed: " stood to the left of Windows' own reason
    /// in Hebrew, with its colon at the far end and no space between the two.
    /// </summary>
    [Fact]
    public void NoTextStopsWhereItsValueBelongs()
    {
        var open = UiText.English.Strings.Keys.Where(key => key.Split('#')[0].EndsWith(": ", StringComparison.Ordinal)).ToList();
        Assert.True(open.Count == 0, "Give the value a place in the text ({0}):\n" + string.Join("\n", open));
    }

    /// <summary>
    /// A translation says of a value what the value is. A catalog shows only its place, so a wrong guess reads well there: the
    /// Chinese end of "46 prompts stored, the newest 5 min ago." counted the time, as "the newest 5 min ago items".
    /// </summary>
    [Fact]
    public void NewestPrompt_InChinese_IsATimeAndNoCount()
    {
        Assert.True(UiText.TryFind("zh-Hans", out var chinese));
        string end = UiText.Translate(", the newest {0}.", chinese);
        Assert.Equal("，最新一条：5 分钟前。", string.Format(CultureInfo.InvariantCulture, end, "5 分钟前"));
    }

    /// <summary>
    /// The offset at which an expression ends: the semicolon of its statement, the comma or brace of its initializer, or the
    /// parenthesis around it, whichever comes first outside nested brackets and literals.
    /// </summary>
    /// <param name="code">The source.</param>
    /// <param name="start">The offset of the expression's first character.</param>
    /// <param name="literals">The source's literals.</param>
    /// <returns>The offset (the end of the source when nothing ends it).</returns>
    private static int EndOfExpression(string code, int start, List<CSharpSourceScanner.Literal> literals)
    {
        var starts = literals.ToDictionary(l => l.Start, l => l.End);
        int depth = 0;
        for (int i = start; i < code.Length; i++)
        {
            if (starts.TryGetValue(i, out int end))
            {
                i = end - 1;
                continue;
            }

            if (code[i] is '(' or '[' or '{')
            {
                depth++;
            }
            else if (code[i] is ')' or ']' or '}')
            {
                if (depth-- == 0)
                {
                    return i;
                }
            }
            else if (depth == 0 && code[i] is ';' or ',')
            {
                return i;
            }
        }

        return code.Length;
    }

    /// <summary>
    /// Every English entry is still used: XAML names it (its English text, or a hash key), or the text is a string literal
    /// somewhere in the sources (passed to UiText, a constant, a template list). A text the code no longer has is dead
    /// weight every translator would translate for nothing.
    /// </summary>
    [Fact]
    public void EveryEntryIsStillUsed()
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (string file in SourceFiles())
        {
            foreach (var literal in CSharpSourceScanner.Literals(CSharpSourceScanner.StripComments(File.ReadAllText(file))))
            {
                used.Add(literal.Text);
            }
        }

        var xamlKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (string file in SourceFiles("*.xaml"))
        {
            string xaml = File.ReadAllText(file);
            foreach (Match key in Regex.Matches(xaml, @"\{loc:Tr Key=(T[0-9a-f]{12})\}"))
            {
                xamlKeys.Add(key.Groups[1].Value);
            }

            // Most XAML labels name their English text, which is also their key: Text='…', or Text=&quot;…&quot; for
            // a text with an apostrophe (WinUI's XAML compiler takes no backslash escapes).
            foreach (Match text in Regex.Matches(xaml, @"\{loc:Tr Text=(?:'(?<s>[^']*)'|&quot;(?<d>.*?)&quot;)\}"))
            {
                xamlKeys.Add(System.Net.WebUtility.HtmlDecode(text.Groups["s"].Success ? text.Groups["s"].Value : text.Groups["d"].Value));
            }
        }

        var unused = UiText.English.Strings.Where(entry => !xamlKeys.Contains(entry.Key) && !used.Contains(entry.Value))
            .Select(entry => $"{entry.Key}: {entry.Value}").ToList();
        Assert.True(unused.Count == 0, "Not used anywhere (remove with tools/localization/catalog.py remove):\n" + string.Join("\n", unused));
    }

    /// <summary>
    /// Core's lists of texts that are worded in English and translated when shown: update failures, the source names
    /// BetterClipboard makes up, the group icons' names, search words and picker sections, the third-party rows' uses and
    /// license names, and the reasons the temporary pictures, the Microsoft Store edition's history move and a failed start
    /// word themselves.
    /// </summary>
    [Fact]
    public void CoreTemplateLists_HaveEntries()
    {
        var texts = UpdateMessages.Templates
            .Concat(TempImageFiles.MessageTemplates)
            .Concat(EditionDataMigrator.MessageTemplates)
            .Concat(HistorySafetyText.StartFailureTemplates)
            .Concat(SourceNames.Templates)
            .Concat(GroupIconCatalog.All.Select(icon => icon.Name))
            .Concat(GroupIconCatalog.All.Select(icon => icon.Keywords))
            .Concat(GroupIconCatalog.Sections.Select(GroupIconCatalog.TitleOf))
            .Concat(ThirdPartyCatalog.All.Select(project => project.Use))
            .Concat(ThirdPartyCatalog.All.Select(project => project.License).OfType<string>().Where(license => license.Contains(' ', StringComparison.Ordinal)));
        var missing = texts.Where(text => !HasEntry(text)).ToList();
        Assert.True(missing.Count == 0, "No catalog entry for:\n" + string.Join("\n", missing));
    }

    /// <summary>
    /// The group icons' names stay unique in every language: a new group takes its icon's name, and two icons with one
    /// name would give two different groups the same default name.
    /// </summary>
    [Fact]
    public void GroupIconNames_AreUniqueInEveryLanguage()
    {
        foreach (var language in UiText.Languages)
        {
            var names = GroupIconCatalog.All.Select(icon => UiText.Translate(icon.Name, language)).ToList();
            Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
        }
    }

    /// <summary>Every catalog's date patterns are patterns .NET accepts, and give the expected dates in Chinese.</summary>
    [Fact]
    public void DatePatterns_AreValidInEveryCatalog()
    {
        var date = new DateTime(2025, 3, 12);
        foreach (var language in UiText.Languages)
        {
            Assert.False(string.IsNullOrWhiteSpace(date.ToString(UiText.Translate("d MMM", language), language.Culture)));
            Assert.False(string.IsNullOrWhiteSpace(date.ToString(UiText.Translate("d MMM yyyy", language), language.Culture)));
        }

        Assert.True(UiText.TryFind("zh-Hans", out var chinese));
        Assert.Equal("3月12日", date.ToString(UiText.Translate("d MMM", chinese), chinese.Culture));
        Assert.Equal("2025年3月12日", date.ToString(UiText.Translate("d MMM yyyy", chinese), chinese.Culture));
    }

    /// <summary>
    /// A text formatted in English from a template is translated with its parts carried over; a part is translated only
    /// when it is itself one of the templates (the release list), never a name that happens to be a catalog word.
    /// </summary>
    [Fact]
    public void TranslateFormatted_CarriesThePartsAndTranslatesOnlyListedFragments()
    {
        Assert.True(UiText.TryFind("zh-Hans", out var chinese));

        string refused = UpdateMessages.Format(UpdateMessages.ServerRefused, UpdateMessages.TheReleaseList, 404);
        Assert.Equal("The server refused the request for the release list (error 404).", refused);
        Assert.Equal("服务器拒绝了对发布列表的请求（错误 404）。", UiText.TranslateFormatted(refused, UpdateMessages.Templates, chinese));

        // "Settings" is a catalog word, but as a file name it is a part, not a fragment of the list: it stays.
        string tooLarge = UpdateMessages.Format(UpdateMessages.PackageTooLarge, "Settings");
        Assert.Equal("Settings 超出了更新允许的大小。", UiText.TranslateFormatted(tooLarge, UpdateMessages.Templates, chinese));

        // A format such as N0 was applied when the English was made; the parts come back as they were written.
        string ended = UpdateMessages.Format(UpdateMessages.DownloadEndedEarly, "BC-TEST.zip", 1234, 5678);
        Assert.Contains("BC-TEST.zip", UiText.TranslateFormatted(ended, UpdateMessages.Templates, chinese), StringComparison.Ordinal);
        Assert.Contains(1234.ToString("N0", CultureInfo.CurrentCulture), UiText.TranslateFormatted(ended, UpdateMessages.Templates, chinese), StringComparison.Ordinal);
    }

    /// <summary>
    /// The update failures the Windows installer words, the two reasons a portable update puts inside its sentences, and the
    /// reasons the temporary pictures and the Store edition's history move word themselves read in Chinese (2026-11-21: they
    /// were worded inline and showed in English in every language). A path and the system's own reason stay as they came.
    /// </summary>
    [Fact]
    public void OwnFailureReasons_ReadInTheInterfaceLanguage()
    {
        Assert.True(UiText.TryFind("zh-Hans", out var chinese));

        string missing = UpdateMessages.Format(UpdateMessages.PowerShellMissing, @"C:\BC-TEST\powershell.exe");
        Assert.Equal(@"找不到 Windows PowerShell（C:\BC-TEST\powershell.exe），而安装程序需要它。已安装的版本未改变。", UiText.TranslateFormatted(missing, UpdateMessages.Templates, chinese));
        string refused = UpdateMessages.Format(UpdateMessages.InstallerNotStarted, "Access is denied.");
        Assert.Equal("无法启动安装程序（Access is denied.）。已安装的版本未改变。", UiText.TranslateFormatted(refused, UpdateMessages.Templates, chinese));
        Assert.Equal("Windows 未启动安装程序。已安装的版本未改变。", UiText.TranslateFormatted(UpdateMessages.InstallerProcessMissing, UpdateMessages.Templates, chinese));

        // A reason inside another template is translated only because it is itself in the list, like the release list.
        string helper = UpdateMessages.Format(UpdateMessages.PortableHelperNotStarted, UpdateMessages.NoProcess);
        Assert.Contains("没有进程", UiText.TranslateFormatted(helper, UpdateMessages.Templates, chinese), StringComparison.Ordinal);
        string inTheWay = UpdateMessages.Format(UpdateMessages.PortableFileNotReplaced, "BC-TEST.dll", UpdateMessages.FolderInTheWay);
        string inTheWayChinese = UiText.TranslateFormatted(inTheWay, UpdateMessages.Templates, chinese);
        Assert.Contains("同名的文件夹占用了这个位置", inTheWayChinese, StringComparison.Ordinal);
        Assert.Contains("BC-TEST.dll", inTheWayChinese, StringComparison.Ordinal);

        string tooMany = string.Format(CultureInfo.CurrentCulture, TempImageFiles.TooManyCopies, 1000);
        Assert.Equal("该文件夹已存有 1000 个与这张图片同名的副本。", UiText.TranslateFormatted(tooMany, TempImageFiles.MessageTemplates, chinese));
        string differs = string.Format(CultureInfo.InvariantCulture, EditionDataMigrator.CopyDiffersFromSource, @"stores\BC-TEST\history.db");
        Assert.Equal(@"“stores\BC-TEST\history.db”的副本与原文件不一致。", UiText.TranslateFormatted(differs, EditionDataMigrator.MessageTemplates, chinese));
        Assert.Equal("目标文件夹中已有历史记录。", UiText.TranslateFormatted(EditionDataMigrator.TargetHoldsHistory, EditionDataMigrator.MessageTemplates, chinese));

        // Windows' own reason has no template: it is shown as it came.
        Assert.Equal("There is not enough space on the disk.", UiText.TranslateFormatted("There is not enough space on the disk.", TempImageFiles.MessageTemplates, chinese));
    }

    /// <summary>
    /// Every update failure the code throws is worded from <see cref="UpdateMessages"/>. A message typed into the throw shows
    /// in English in every language, as eight of the Windows installer's did until 2026-11-21, and no other test sees it: the
    /// update dialog translates a failure only through <see cref="UpdateMessages.Templates"/>.
    /// </summary>
    [Fact]
    public void UpdateFailures_AreWordedFromTheTemplates()
    {
        var inline = new List<string>();
        foreach (string file in SourceFiles())
        {
            // Comments become spaces with their line breaks kept, so a line number below is the file's own.
            string code = CSharpSourceScanner.StripComments(File.ReadAllText(file));
            foreach (Match match in Regex.Matches(code, @"new\s+UpdateException\(\s*UpdateFailure\.\w+\s*,\s*[$@]*""", RegexOptions.None, TimeSpan.FromSeconds(5)))
            {
                int line = code.AsSpan(0, match.Index).Count('\n') + 1;
                inline.Add($"{Path.GetFileName(file)}:{line}");
            }
        }

        Assert.True(inline.Count == 0, "Update failures worded inline (use an UpdateMessages template):\n" + string.Join("\n", inline));
    }

    /// <summary>English, no match, an empty text and a template without placeholders all behave plainly.</summary>
    [Fact]
    public void TranslateFormatted_EdgeCases()
    {
        Assert.True(UiText.TryFind("zh-Hans", out var chinese));
        string refused = UpdateMessages.Format(UpdateMessages.ServerRefused, "x", 500);

        Assert.Equal(refused, UiText.TranslateFormatted(refused, UpdateMessages.Templates, UiText.English));
        Assert.Equal("BC-TEST no template has this shape", UiText.TranslateFormatted("BC-TEST no template has this shape", UpdateMessages.Templates, chinese));
        Assert.Equal(string.Empty, UiText.TranslateFormatted(null, UpdateMessages.Templates, chinese));
        Assert.Equal("截图工具", UiText.TranslateFormatted("Snipping Tool", SourceNames.Templates, chinese));

        // Regex characters and braces in a template are literal text, not pattern syntax.
        Assert.Equal("PowerShell（a.b*c）", UiText.TranslateFormatted("PowerShell (a.b*c)", SourceNames.Templates, chinese));
        Assert.Throws<ArgumentNullException>(() => UiText.TranslateFormatted("x", null!, chinese));
    }

    /// <summary>
    /// Dates take the interface language's day names: an English Windows with the Chinese interface shows "周四", a
    /// Chinese Windows with the English interface "Thu"; a regional culture of the interface language keeps its own
    /// formats; the invariant culture stays English for English.
    /// </summary>
    [Fact]
    public void DateCulture_FollowsTheInterfaceLanguage()
    {
        string previous = UiText.Language;
        try
        {
            UiText.Language = "zh-Hans";
            Assert.Equal("zh-Hans", UiText.DateCulture(CultureInfo.GetCultureInfo("en-US")).Name);
            Assert.Equal("zh-CN", UiText.DateCulture(CultureInfo.GetCultureInfo("zh-CN")).Name);
            Assert.Equal("zh-Hans", UiText.DateCulture(CultureInfo.GetCultureInfo("zh-TW")).Name);
            Assert.Equal("zh-Hans", UiText.DateCulture(CultureInfo.InvariantCulture).Name);

            UiText.Language = "en";
            Assert.Equal("en-GB", UiText.DateCulture(CultureInfo.GetCultureInfo("en-GB")).Name);
            Assert.Equal("en", UiText.DateCulture(CultureInfo.GetCultureInfo("zh-CN")).Name);
            Assert.Same(CultureInfo.InvariantCulture, UiText.DateCulture(CultureInfo.InvariantCulture));
        }
        finally { UiText.Language = previous; }
    }

    /// <summary>The panel's dates in Chinese: Chinese day names and Chinese date order, whatever Windows' format is.</summary>
    [Fact]
    public void RelativeTime_InChinese_UsesChineseNamesAndPatterns()
    {
        string previous = UiText.Language;
        try
        {
            UiText.Language = "zh-Hans";
            var zone = TimeZoneInfo.Utc;
            var english = CultureInfo.GetCultureInfo("en-US");
            Assert.StartsWith("昨天 ", RelativeTimeFormatter.Format(Now.AddDays(-1), Now, zone, english), StringComparison.Ordinal);
            Assert.StartsWith("周四 ", RelativeTimeFormatter.Format(Now.AddDays(-3), Now, zone, english), StringComparison.Ordinal);
            Assert.Equal("9月29日", RelativeTimeFormatter.Format(Now.AddDays(-40), Now, zone, english));
            Assert.Equal("2025年10月4日", RelativeTimeFormatter.Format(Now.AddDays(-400), Now, zone, english));

            // bclip's English stays English to the letter.
            Assert.Equal("29 Sep", RelativeTimeFormatter.Format(Now.AddDays(-40), Now, zone, CultureInfo.InvariantCulture, localized: false));

            UiText.Language = "en";
            Assert.StartsWith("Thu ", RelativeTimeFormatter.Format(Now.AddDays(-3), Now, zone, CultureInfo.GetCultureInfo("zh-CN")), StringComparison.Ordinal);
        }
        finally { UiText.Language = previous; }
    }

    /// <summary>
    /// The forgotten list counts in whole phrases: no English noun inside a Chinese line ("23 characters" was), and the
    /// English stays as it was.
    /// </summary>
    [Fact]
    public void ForgottenText_CountsAreWholePhrases()
    {
        var item = new ForgottenItem(1, ClipKind.Text, 23, null, null, null, "Command Prompt", Now.AddMinutes(-5), 3, Now);
        var files = item with { Kind = ClipKind.Files, TextLength = null, FileCount = 1 };
        string previous = UiText.Language;
        try
        {
            UiText.Language = "zh-Hans";
            var invariant = CultureInfo.InvariantCulture;
            Assert.Equal("文本 · 23 个字符", ForgottenText.Title(item, invariant));
            Assert.Equal("1 个文件", ForgottenText.Title(files, invariant));
            string details = ForgottenText.Details(item, Now, TimeZoneInfo.Utc, invariant);
            Assert.Contains("来源：命令提示符", details, StringComparison.Ordinal);
            Assert.Contains("已拦截 3 次", details, StringComparison.Ordinal);
            Assert.DoesNotContain("time", details, StringComparison.Ordinal);

            UiText.Language = "en";
            Assert.Equal("Text · 23 characters", ForgottenText.Title(item, invariant));
            Assert.Equal("1 file", ForgottenText.Title(files, invariant));
            Assert.Contains("kept out 1 time, last just now", ForgottenText.Details(item with { BlockedCount = 1 }, Now, TimeZoneInfo.Utc, invariant), StringComparison.Ordinal);
        }
        finally { UiText.Language = previous; }
    }

    /// <summary>
    /// Only the names BetterClipboard makes up are translated where they are shown; an app's own name passes unchanged,
    /// and the stored name is untouched (the tabs filter by it).
    /// </summary>
    [Fact]
    public void SourceNames_TranslatesOnlyBetterClipboardsOwnNames()
    {
        string previous = UiText.Language;
        try
        {
            UiText.Language = "zh-Hans";
            Assert.Equal("命令提示符", SourceNames.Display("Command Prompt"));
            Assert.Equal("截图文件夹", SourceNames.Display("Screenshots folder"));
            Assert.Equal("VS Code 中的 PowerShell", SourceNames.Display("PowerShell in VS Code"));
            Assert.Equal("PowerShell（MyHost）", SourceNames.Display("PowerShell (MyHost)"));
            Assert.Equal("Notepad", SourceNames.Display("Notepad"));
            Assert.Equal("PowerShell", SourceNames.Display("PowerShell"));
            Assert.Equal("Win+PrtScn", SourceNames.Display("Win+PrtScn"));
            Assert.Equal(string.Empty, SourceNames.Display(null));
        }
        finally { UiText.Language = previous; }
    }

    /// <summary>The update dialog shows a failure in the interface language, while the problem keeps its English for the log.</summary>
    [Fact]
    public void UpdateProblems_AreShownTranslated()
    {
        var problem = new UpdateProblem(UpdateFailure.Verification, UpdateMessages.DownloadMismatch);
        string previous = UiText.Language;
        try
        {
            UiText.Language = "zh-Hans";
            Assert.StartsWith("下载内容与发布版本的校验和不符", UpdateText.ProblemText(problem), StringComparison.Ordinal);
            Assert.Equal(UpdateMessages.DownloadMismatch, problem.Message);

            UiText.Language = "en";
            Assert.Equal(UpdateMessages.DownloadMismatch, UpdateText.ProblemText(problem));
        }
        finally { UiText.Language = previous; }
    }

    /// <summary>"Start with Windows"'s description follows the interface language, its second sentence included.</summary>
    [Fact]
    public void SignInDescription_FollowsTheInterfaceLanguage()
    {
        const string Exe = @"C:\BC-TEST\BetterClipboard.exe";
        var forEveryone = SignInEntries.None with { AllUsersCommand = $"\"{Exe}\" --background --all-users-startup" };
        string previous = UiText.Language;
        try
        {
            UiText.Language = "zh-Hans";
            Assert.Equal("登录后在通知区域静默启动。", SignInStartup.Describe(SignInEntries.None, Exe));
            Assert.Equal("登录后在通知区域静默启动。已设置为此电脑的所有用户启动；关闭此项只会对你生效。", SignInStartup.Describe(forEveryone, Exe));

            UiText.Language = "en";
            Assert.Equal("Start quietly in the notification area when you sign in. It is set up to start for every user of this PC; turning this off changes that only for you.",
                SignInStartup.Describe(forEveryone, Exe));
        }
        finally { UiText.Language = previous; }
    }

    /// <summary>
    /// The names Windows' resource loader gets for a language put the region WinUI ships its text under first
    /// (<c>zh-CN</c>), then the tag; the culture is the tag's own.
    /// </summary>
    [Fact]
    public void WindowsLanguageNames_SpecificFirst()
    {
        Assert.True(UiText.TryFind("zh-Hans", out var chinese));
        Assert.Equal(new[] { "zh-CN", "zh-Hans" }, chinese.WindowsLanguageNames);
        Assert.Equal("zh-Hans", chinese.Culture.Name);
        Assert.Equal(new[] { "en-US", "en" }, UiText.English.WindowsLanguageNames);
    }

    /// <summary>
    /// Whether the English catalog has exactly this text: under the text itself (the usual key), or under its hash key
    /// (allowed for a text XAML cannot quote).
    /// </summary>
    /// <param name="english">An English text.</param>
    /// <returns><see langword="true"/> when the catalog holds it.</returns>
    private static bool HasEntry(string english) =>
        (UiText.English.TryGet(english, out string? text) && text == english)
        || (UiText.English.TryGet(UiText.HashKey(english), out text) && text == english);

    /// <summary>The offset of the first character after <paramref name="index"/> that is not white space.</summary>
    /// <param name="code">The source.</param>
    /// <param name="index">Where to start.</param>
    /// <returns>The offset.</returns>
    private static int SkipSpace(string code, int index)
    {
        while (index < code.Length && char.IsWhiteSpace(code[index]))
        {
            index++;
        }

        return index;
    }

    /// <summary>The offset of the parenthesis that closes a call, stepping over string literals.</summary>
    /// <param name="code">The source.</param>
    /// <param name="open">The offset just after the call's opening parenthesis.</param>
    /// <param name="literals">The source's literals.</param>
    /// <returns>The closing parenthesis's offset (the end of the source when unbalanced).</returns>
    private static int ClosingParenthesis(string code, int open, List<CSharpSourceScanner.Literal> literals)
    {
        var starts = literals.ToDictionary(l => l.Start, l => l.End);
        int depth = 1;
        for (int i = open; i < code.Length; i++)
        {
            if (starts.TryGetValue(i, out int end))
            {
                i = end - 1;
                continue;
            }

            if (code[i] is '(' or '[' or '{')
            {
                depth++;
            }
            else if (code[i] is ')' or ']' or '}' && --depth == 0)
            {
                return i;
            }
        }

        return code.Length;
    }

    /// <summary>The first comma between a call's parentheses that is not nested in brackets or a literal.</summary>
    /// <param name="code">The source.</param>
    /// <param name="open">The offset just after the opening parenthesis.</param>
    /// <param name="close">The closing parenthesis's offset.</param>
    /// <param name="literals">The source's literals.</param>
    /// <returns>The comma's offset, or <see langword="null"/>.</returns>
    private static int? TopLevelComma(string code, int open, int close, List<CSharpSourceScanner.Literal> literals)
    {
        var starts = literals.ToDictionary(l => l.Start, l => l.End);
        int depth = 0;
        for (int i = open; i < close; i++)
        {
            if (starts.TryGetValue(i, out int end))
            {
                i = end - 1;
                continue;
            }

            if (code[i] is '(' or '[' or '{')
            {
                depth++;
            }
            else if (code[i] is ')' or ']' or '}')
            {
                depth--;
            }
            else if (code[i] == ',' && depth == 0)
            {
                return i;
            }
        }

        return null;
    }

    /// <summary>A call's argument text with every string literal blanked, for finding the constants it names.</summary>
    /// <param name="code">The source.</param>
    /// <param name="open">The offset just after the opening parenthesis.</param>
    /// <param name="close">The closing parenthesis's offset.</param>
    /// <param name="literals">The source's literals.</param>
    /// <returns>The arguments without literals.</returns>
    private static string WithoutLiterals(string code, int open, int close, List<CSharpSourceScanner.Literal> literals)
    {
        var text = code.ToCharArray(open, close - open);
        foreach (var literal in literals.Where(l => l.Start >= open && l.Start < close))
        {
            Array.Fill(text, ' ', literal.Start - open, Math.Min(literal.End, close) - literal.Start);
        }

        return new string(text);
    }

    /// <summary>The repository's source files of one kind, without build output.</summary>
    /// <param name="pattern">A file pattern (<c>*.cs</c> by default).</param>
    /// <returns>Their full paths.</returns>
    internal static IEnumerable<string> SourceFiles(string pattern = "*.cs")
    {
        string src = Path.Combine(RepoRoot(), "src");
        return Directory.EnumerateFiles(src, pattern, SearchOption.AllDirectories)
            .Where(file => !Path.GetRelativePath(src, file).Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"));
    }

    /// <summary>The repository's root: the folder above the test binaries that holds the solution.</summary>
    /// <returns>Its path.</returns>
    /// <exception cref="InvalidOperationException">No folder above the test binaries holds BetterClipboard.sln.</exception>
    private static string RepoRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "BetterClipboard.sln")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException($"BetterClipboard.sln was not found above {AppContext.BaseDirectory}.");
    }
}
