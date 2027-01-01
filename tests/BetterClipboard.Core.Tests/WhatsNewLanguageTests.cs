using System.Globalization;
using System.Text.RegularExpressions;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Updates;
using BetterClipboard.Core.WhatsNew;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// The What's new window in English and back (CLAUDE.md §2.96): what its button offers, and that everything the window says is in the
/// language it shows. That one can be another one than the interface's, so a word that takes the interface's stands out: a Hebrew
/// "Pause" beside an English story.
/// </summary>
public sealed class WhatsNewLanguageTests
{
    /// <summary>The calls that make a text of the interface. Each of them has a form that is told the language.</summary>
    private const string TextMakers = "Translate|TranslateFormatted|Get|Format|Plural|JoinLine|JoinSentences|Piece|PixelSize|DateCulture";

    /// <summary>In every language but English the button leads to English, and from there back to the interface's language.</summary>
    [Fact]
    public void Button_GoesToEnglishAndBack()
    {
        Assert.True(UiText.Languages.Count >= 5, "The shipped languages were not found.");
        foreach (var own in UiText.Languages.Skip(1))
        {
            Assert.Same(UiText.English, WhatsNewLanguage.Other(own, own));
            Assert.Same(own, WhatsNewLanguage.Other(UiText.English, own));
        }
    }

    /// <summary>An English interface has no button: there is nothing to turn to.</summary>
    [Fact]
    public void Button_IsNotThereInEnglish() => Assert.Null(WhatsNewLanguage.Other(UiText.English, UiText.English));

    /// <summary>
    /// The button says "ENG" for English, as the release notes' own language line does, and every other language calls itself by its
    /// own name: whoever cannot read the window as it stands finds the way back.
    /// </summary>
    /// <param name="tag">The language it leads to.</param>
    /// <param name="label">What it says.</param>
    [Theory]
    [InlineData("en", "ENG")]
    [InlineData("zh-Hans", "简体中文")]
    [InlineData("ru", "Русский")]
    [InlineData("es", "Español")]
    [InlineData("he", "עברית")]
    public void Label_IsReadByWhoeverWantsIt(string tag, string label) => Assert.Equal(label, WhatsNewLanguage.Label(Language(tag)));

    /// <summary>Asked for a text in one language, everything the window puts together comes in that one, whatever the interface speaks.</summary>
    /// <param name="interfaceTag">The interface's language.</param>
    [Theory]
    [InlineData("en")]
    [InlineData("he")]
    [InlineData("zh-Hans")]
    [InlineData("ru")]
    public void Lines_AreInTheLanguageAskedFor(string interfaceTag)
    {
        var release = new WhatsNewRelease(
            new SemanticVersion(1, 2, 3),
            new DateOnly(2026, 12, 25),
            [new WhatsNewFeature("f", "Feature", "What it does.", "What it does, told longer.", WhatsNewAction.None, null, [])],
            [new WhatsNewNote("Note", "A sentence.")],
            [new WhatsNewFixGroup("Pasting", [.. Enumerable.Range(0, 23).Select(line => $"Line {line}.")])]);
        var today = new DateOnly(2026, 12, 31);
        string previous = UiText.Language;
        try
        {
            UiText.Language = interfaceTag;
            var english = UiText.English;
            Assert.Equal("25 Dec 2026 · 2 new, 23 fixed", WhatsNewText.Info(release, false, english, CultureInfo.InvariantCulture));
            Assert.Equal("Updated today · 2 new, 23 fixed", WhatsNewText.Info(release, true, english, CultureInfo.InvariantCulture));
            Assert.Equal("25 Dec", WhatsNewText.RowDate(release.Date, false, today, english, CultureInfo.InvariantCulture));
            Assert.Equal("today", WhatsNewText.RowDate(release.Date, true, today, english, CultureInfo.InvariantCulture));
            Assert.Equal("1 more, 23 fixes", WhatsNewText.LastRow(release, english));
            Assert.Equal("Fixed: Pasting", WhatsNewText.FixesHeading("Pasting", english));
            Assert.Equal("Fixed", WhatsNewText.FixesHeading(string.Empty, english));

            // A Hebrew line is one run from right to left, also where the interface around it is English; a Chinese one has its own signs.
            string hebrew = WhatsNewText.Info(release, true, Language("he"), CultureInfo.InvariantCulture);
            Assert.StartsWith("\u202B", hebrew, StringComparison.Ordinal);
            Assert.Contains("עודכן היום", hebrew, StringComparison.Ordinal);
            Assert.Equal("2026年12月25日 · 新增 2 项、修复 23 项", WhatsNewText.Info(release, false, Language("zh-Hans"), CultureInfo.InvariantCulture));
            Assert.Equal("25 дек.", WhatsNewText.RowDate(release.Date, false, today, Language("ru"), CultureInfo.InvariantCulture));
        }
        finally
        {
            UiText.Language = previous;
        }
    }

    /// <summary>
    /// A date in English on somebody else's Windows is an English one: the month's name comes from the language, and from Windows only
    /// where Windows speaks the same one.
    /// </summary>
    [Fact]
    public void DateCulture_FollowsTheLanguageAskedFor()
    {
        string previous = UiText.Language;
        try
        {
            UiText.Language = "he";
            Assert.Equal("en", UiText.DateCulture(CultureInfo.GetCultureInfo("he-IL"), UiText.English).Name);
            Assert.Equal("en-GB", UiText.DateCulture(CultureInfo.GetCultureInfo("en-GB"), UiText.English).Name);
            Assert.Equal("he-IL", UiText.DateCulture(CultureInfo.GetCultureInfo("he-IL"), Language("he")).Name);
            Assert.Equal("he-IL", UiText.DateCulture(CultureInfo.GetCultureInfo("he-IL")).Name);
        }
        finally
        {
            UiText.Language = previous;
        }
    }

    /// <summary>A sentence with a value comes in the language asked for, a Hebrew one embedded as every Hebrew text is.</summary>
    [Fact]
    public void Format_FollowsTheLanguageAskedFor()
    {
        string previous = UiText.Language;
        try
        {
            UiText.Language = "ru";
            Assert.Equal("Add to Работа", UiText.Format($"Add to {"Работа"}", UiText.English));
            Assert.Equal("添加到 工作", UiText.Format($"Add to {"工作"}", Language("zh-Hans")));
            Assert.StartsWith("\u202B", UiText.Format($"Add to {"Work"}", Language("he")), StringComparison.Ordinal);
            Assert.Throws<ArgumentNullException>(() => UiText.Format($"Add to {1}", (UiLanguage)null!));
        }
        finally
        {
            UiText.Language = previous;
        }
    }

    /// <summary>
    /// In the code of the window, its page and its pictures no text is left to the interface's language: each call says which one it wants.
    /// Forgotten in one place, that one stays in the interface's language when the window turns to English, and nothing else would tell.
    /// </summary>
    /// <exception cref="InvalidOperationException">The tests do not run from inside the repository.</exception>
    [Fact]
    public void EveryTextOfTheWindow_NamesItsLanguage()
    {
        var silent = new List<string>();
        int calls = 0;
        foreach (var (file, code) in WindowSources("*.cs"))
        {
            string name = Path.GetFileName(file);
            string bare = WithoutLiterals(CSharpSourceScanner.StripComments(code));
            silent.AddRange(Regex.Matches(bare, @"\bUiText\.Current\b").Select(match => $"{name}:{Line(bare, match.Index)} asks for the interface's language"));
            foreach (Match call in Regex.Matches(bare, $@"\b(?:UiText\.(?:{TextMakers})|WhatsNewText\.\w+)\("))
            {
                calls++;
                string last = LastArgument(bare, call.Index + call.Length);
                if (!Regex.IsMatch(last, @"^(?:\w+\.)?\w*[lL]anguage$"))
                {
                    silent.Add($"{name}:{Line(bare, call.Index)} {call.Value}… ends with \"{last}\"");
                }
            }
        }

        Assert.True(calls >= 25, $"Only {calls} texts were found: the search no longer matches the sources.");
        Assert.Empty(silent);
    }

    /// <summary>
    /// The markup of the window says nothing by itself: a label it reads from the catalogs is the interface's, once and for all
    /// (<c>TrExtension</c>).
    /// </summary>
    /// <exception cref="InvalidOperationException">The tests do not run from inside the repository.</exception>
    [Fact]
    public void Markup_HoldsNoText()
    {
        var files = WindowSources("*.xaml").ToList();
        Assert.True(files.Count >= 4, $"Only {files.Count} files were found: the search no longer matches the sources.");

        // Without the comments, which say why there is none.
        Assert.Empty(files
            .Select(file => (Name: Path.GetFileName(file.File), Markup: Regex.Replace(file.Code, "<!--.*?-->", comment => Regex.Replace(comment.Value, "[^\n]", " "), RegexOptions.Singleline)))
            .SelectMany(file => Regex.Matches(file.Markup, @"\{loc:Tr\b").Select(match => $"{file.Name}:{Line(file.Markup, match.Index)}")));
    }

    /// <summary>
    /// A screen reader hears of the language button once, by its name. Both flags lie on it, one of them unseen, and a picture without a name
    /// is read as "image": the button would say so twice, once for a flag that is not there.
    /// </summary>
    /// <param name="part">What lies on the button.</param>
    /// <exception cref="InvalidOperationException">The tests do not run from inside the repository.</exception>
    [Theory]
    [InlineData("EnglishFlag")]
    [InlineData("OwnFlag")]
    [InlineData("LanguageText")]
    public void Button_IsReadOnce(string part)
    {
        var view = Assert.Single(WindowSources("WhatsNewView.xaml"));
        var element = Regex.Match(view.Code, $"<\\w+[^<>]*\\bx:Name=\"{part}\"[^<>]*/>");
        Assert.True(element.Success, $"{part} was not found: was it renamed?");
        Assert.Contains("AutomationProperties.AccessibilityView=\"Raw\"", element.Value, StringComparison.Ordinal);
    }

    /// <summary>
    /// A page names the language of its own text. It is made and measured before it shows, while the window is still in the other
    /// language, and the one it takes the place of fades away beside it: in the window's language a Chinese page would change its font
    /// on the way.
    /// </summary>
    /// <exception cref="InvalidOperationException">The tests do not run from inside the repository.</exception>
    [Fact]
    public void APage_NamesTheLanguageOfItsText()
    {
        var page = Assert.Single(WindowSources("WhatsNewPageView.xaml.cs"));
        Assert.Matches(@"\bAppController\.ApplyTextLanguage\(this, \w*[lL]anguage\);", CSharpSourceScanner.StripComments(page.Code));
    }

    /// <summary>The scan of the texts in the code reads a template also where the language stands behind it, or nobody would miss its entry.</summary>
    [Fact]
    public void SourceScan_FindsATemplateWithItsLanguage()
    {
        using var folder = new TempDirectory();
        File.WriteAllText(
            Path.Combine(folder.Path, "Sample.cs"),
            """
            var one = UiText.Format($"Fixed: {area}", language);
            var two = UiText.Format(CultureInfo.InvariantCulture, $"Watching: {path}");
            var three = UiText.Format($"Add to {name}");
            var four = UiText.Plural(CultureInfo.CurrentCulture, count, $"{count:N0} item", $"{count:N0} items", language);
            """);
        var scan = new UiTextSourceScan(folder.Path);
        Assert.Equal(["Fixed: {0}", "Watching: {0}", "Add to {0}"], scan.Lookups.Select(lookup => lookup.Text));
        Assert.Equal([("{0:N0} item", "{0:N0} items")], scan.Plurals.Select(plural => (plural.One, plural.Other)));
    }

    /// <summary>A shipped language by its tag.</summary>
    /// <param name="tag">The catalog's tag.</param>
    /// <returns>The language.</returns>
    private static UiLanguage Language(string tag)
    {
        Assert.True(UiText.TryFind(tag, out var language), $"No catalog {tag} is shipped.");
        return language;
    }

    /// <summary>
    /// The files that draw the window: its views and players in the App, and what words its lines in Core. The controller is not among
    /// them: it makes the window, in the interface's language.
    /// </summary>
    /// <param name="pattern">Which files, as a search pattern.</param>
    /// <returns>Each file's path and text, with line feeds alone.</returns>
    /// <exception cref="InvalidOperationException">The tests do not run from inside the repository.</exception>
    private static IEnumerable<(string File, string Code)> WindowSources(string pattern)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "BetterClipboard.sln")))
        {
            root = root.Parent;
        }

        if (root is null)
        {
            throw new InvalidOperationException($"BetterClipboard.sln was not found above {AppContext.BaseDirectory}.");
        }

        string source = Path.Combine(root.FullName, "src");
        return Directory.EnumerateFiles(Path.Combine(source, "BetterClipboard.App", "Views"), pattern)
            .Concat(Directory.EnumerateFiles(Path.Combine(source, "BetterClipboard.App", "Controls"), pattern))
            .Where(file => Regex.IsMatch(Path.GetFileName(file), "^(?:WhatsNew|Scene)"))
            .Concat(Directory.EnumerateFiles(Path.Combine(source, "BetterClipboard.Core", "WhatsNew"), pattern))
            .Select(file => (file, File.ReadAllText(file).ReplaceLineEndings("\n")));
    }

    /// <summary>A source with a letter in the place of every character of its string literals: their commas and brackets are no code.</summary>
    /// <param name="code">The code, without comments.</param>
    /// <returns>The code, every other character where it was.</returns>
    private static string WithoutLiterals(string code)
    {
        char[] bare = code.ToCharArray();
        foreach (var literal in CSharpSourceScanner.Literals(code))
        {
            Array.Fill(bare, 's', literal.Start, literal.End - literal.Start);
        }

        return new string(bare);
    }

    /// <summary>The last argument of a call.</summary>
    /// <param name="bare">The code without comments and literals.</param>
    /// <param name="start">The place behind the call's opening bracket.</param>
    /// <returns>The argument without the space around it; empty for a call without any.</returns>
    private static string LastArgument(string bare, int start)
    {
        int depth = 0;
        int last = start;
        for (int i = start; i < bare.Length; i++)
        {
            switch (bare[i])
            {
                case '(' or '[' or '{':
                    depth++;
                    break;
                case ')' or ']' or '}' when depth == 0:
                    return bare[last..i].Trim();
                case ')' or ']' or '}':
                    depth--;
                    break;
                case ',' when depth == 0:
                    last = i + 1;
                    break;
            }
        }

        return string.Empty;
    }

    /// <summary>The line a place is on, counted from 1.</summary>
    /// <param name="text">The text.</param>
    /// <param name="index">The place.</param>
    /// <returns>The line.</returns>
    private static int Line(string text, int index) => text.AsSpan(0, index).Count('\n') + 1;
}
