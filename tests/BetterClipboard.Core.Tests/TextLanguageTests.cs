using System.Text.RegularExpressions;
using BetterClipboard.Core.Localization;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// The language the windows name for their text (XAML's <c>Language</c>, <see cref="UiLanguage.TextLanguage"/>). WinUI picks the
/// font of Chinese characters by it, and screen readers their voice. Nothing named it before 2026-12-25: a Chinese interface on
/// an English Windows was drawn in a Japanese font, with a Traditional Chinese one for the characters that font lacks.
/// </summary>
public sealed class TextLanguageTests
{
    /// <summary>
    /// The interface's language, named with its region, is what the text says it is in: the fonts and the voice follow the
    /// words, whatever language Windows is in. A Japanese Windows is no exception for Chinese: Japanese fonts lack characters
    /// that the interface itself uses.
    /// </summary>
    /// <param name="tag">The interface language.</param>
    /// <param name="windows">Windows' first language.</param>
    /// <param name="expected">The language the text names.</param>
    [Theory]
    [InlineData("zh-Hans", "en-US", "zh-CN")]
    [InlineData("zh-Hans", "he-IL", "zh-CN")]
    [InlineData("zh-Hans", "ja-JP", "zh-CN")]
    [InlineData("zh-Hans", "ko-KR", "zh-CN")]
    [InlineData("ru", "en-US", "ru-RU")]
    [InlineData("es", "en-GB", "es-ES")]
    [InlineData("he", "en-US", "he-IL")]
    [InlineData("en", "de-DE", "en-US")]
    public void InterfaceLanguage_IsNamed(string tag, string windows, string expected) => Assert.Equal(expected, Language(tag).TextLanguage(windows));

    /// <summary>
    /// Windows in the interface's own language keeps its own name for it: its region is the user's (the voice of Mexico, the
    /// fonts of Taiwan), and what looked right without a name stays as it was.
    /// </summary>
    /// <param name="tag">The interface language.</param>
    /// <param name="windows">Windows' first language, which is to stay.</param>
    [Theory]
    [InlineData("zh-Hans", "zh-Hans-CN")]
    [InlineData("zh-Hans", "zh-CN")]
    [InlineData("zh-Hans", "zh-TW")]
    [InlineData("zh-Hans", "zh-Hant-HK")]
    [InlineData("es", "es-MX")]
    [InlineData("en", "en-GB")]
    [InlineData("he", "HE-il")]
    public void SameLanguageAsWindows_KeepsWindowsRegion(string tag, string windows) => Assert.Equal(windows, Language(tag).TextLanguage(windows));

    /// <summary>
    /// The name holds for copied text too. On a Chinese, Japanese or Korean Windows with an interface in another language only
    /// Windows' own name gives a copied text in that language its proper font, so it stays.
    /// </summary>
    /// <param name="tag">The interface language.</param>
    /// <param name="windows">Windows' first language, which is to stay.</param>
    [Theory]
    [InlineData("en", "zh-Hans-CN")]
    [InlineData("en", "zh-TW")]
    [InlineData("en", "ja-JP")]
    [InlineData("ru", "zh-CN")]
    [InlineData("es", "ko-KR")]
    [InlineData("he", "ja")]
    public void CopiedText_KeepsTheFontOfAChineseJapaneseOrKoreanWindows(string tag, string windows) => Assert.Equal(windows, Language(tag).TextLanguage(windows));

    /// <summary>Without a word from Windows, the interface's language: never nothing, which would be Windows' guess again.</summary>
    /// <param name="windows">What Windows said.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void NothingKnownOfWindows_NamesTheInterface(string? windows)
    {
        Assert.Equal("zh-CN", Language("zh-Hans").TextLanguage(windows));
        Assert.Equal("en-US", UiText.English.TextLanguage(windows));
    }

    /// <summary>
    /// A language that only begins alike is another one: <c>est-EE</c> (Estonian) is no Spanish, <c>jav-ID</c> (Javanese) no
    /// Japanese.
    /// </summary>
    [Fact]
    public void AnotherLanguageThatBeginsAlike_IsNotTheSame()
    {
        Assert.Equal("es-ES", Language("es").TextLanguage("est-EE"));
        Assert.Equal("en-US", UiText.English.TextLanguage("jav-ID"));
    }

    /// <summary>Every window of the App names the language of its text: a new one is caught here.</summary>
    [Fact]
    public void App_EveryWindow_NamesTheLanguageOfItsText()
    {
        var windows = WindowBuildSourceTests.AppSources().Where(source => Regex.IsMatch(source.Code, @"\bclass\s+\w+\s*:\s*Window\b")).ToList();
        Assert.True(windows.Count >= 5, $"Only {windows.Count} windows were found: the search no longer matches the sources.");
        Assert.Empty(windows.Where(source => !source.Code.Contains("AppController.ApplyTextLanguage(", StringComparison.Ordinal)).Select(source => Path.GetFileName(source.File)));
    }

    /// <summary>
    /// What the code opens outside a window's tree names the window's language itself: a popup or a dialog made in code has no
    /// parent to inherit it from, and showed the wrong font beside a window that shows the right one.
    /// </summary>
    [Fact]
    public void App_PopupsAndDialogs_TakeTheirWindowsLanguage()
    {
        var without = new List<string>();
        int found = 0;
        foreach (var (file, code) in WindowBuildSourceTests.AppSources())
        {
            foreach (Match made in Regex.Matches(code, @"\bnew\s+(?:Popup|ContentDialog)\b"))
            {
                found++;
                if (!Regex.IsMatch(Initializer(code, made.Index), @"\bLanguage\s*=\s*Root\.Language\b"))
                {
                    without.Add($"{Path.GetFileName(file)}:{code.AsSpan(0, made.Index).Count('\n') + 1}");
                }
            }
        }

        Assert.True(found >= 6, $"Only {found} popups and dialogs were found: the search no longer matches the sources.");
        Assert.Empty(without);
    }

    /// <summary>
    /// A teaching tip builds its popup by itself, a frame after it was asked to open, and hands its language on to it as little
    /// as its theme: the panel opens every tip through <c>OpenTip</c>, which gives the popup the language.
    /// </summary>
    [Fact]
    public void App_TeachingTips_OpenWithTheLanguage()
    {
        var sources = WindowBuildSourceTests.AppSources().ToList();
        string views = Path.GetDirectoryName(sources.First(source => Path.GetFileName(source.File) == "ClipboardFlyout.xaml.cs").File)!;
        var tips = Directory.EnumerateFiles(views, "*.xaml")
            .SelectMany(file => Regex.Matches(File.ReadAllText(file), @"<TeachingTip\s+x:Name=""(\w+)""").Select(match => match.Groups[1].Value))
            .ToList();
        Assert.True(tips.Count >= 2, $"Only {tips.Count} teaching tips were found: the search no longer matches the XAML.");
        foreach (string tip in tips)
        {
            Assert.Empty(WindowBuildSourceTests.Find(sources, $@"\b{tip}\.IsOpen\s*=\s*true\b"));
            Assert.NotEmpty(WindowBuildSourceTests.Find(sources, $@"\bOpenTip\(\s*{tip}\s*\)"));
        }

        // The language is given in the frame in which WinUI opens the popup, before anything of the tip was drawn.
        string open = WindowBuildSourceTests.Method(sources, "private void OpenTip(TeachingTip tip)");
        Assert.Contains("CompositionTarget.Rendering += ", open, StringComparison.Ordinal);
        Assert.Contains("CompositionTarget.Rendering -= ", open, StringComparison.Ordinal);
        Assert.Contains("ApplyLanguageToOpenPopups()", open, StringComparison.Ordinal);
    }

    /// <summary>
    /// The language picker words itself in the language of the selected row, not in the interface's: everything it words says so,
    /// the check included, whose tooltip takes its language from it.
    /// </summary>
    [Fact]
    public void LanguagePicker_NamesTheSelectedRowsLanguage_ForAllItWords()
    {
        string apply = WindowBuildSourceTests.Method(WindowBuildSourceTests.AppSources().ToList(), "private void ApplyLanguage(UiLanguage language)");
        Assert.Contains("HeadingPanel.Language = language.Tag;", apply, StringComparison.Ordinal);
        Assert.Contains("DoneButton.Language = language.Tag;", apply, StringComparison.Ordinal);
    }

    /// <summary>A shipped language by its tag.</summary>
    /// <param name="tag">The catalog's tag.</param>
    /// <returns>The language.</returns>
    private static UiLanguage Language(string tag)
    {
        Assert.True(UiText.TryFind(tag, out var language), $"No catalog {tag} is shipped.");
        return language;
    }

    /// <summary>The object initializer of a <c>new</c> expression: from its brace to the one that closes it.</summary>
    /// <param name="code">The source (comments blanked).</param>
    /// <param name="index">Where the <c>new</c> stands.</param>
    /// <returns>The initializer; empty when the expression ends without one.</returns>
    internal static string Initializer(string code, int index)
    {
        int open = code.IndexOfAny(['{', ';'], index);
        if (open < 0 || code[open] == ';')
        {
            return string.Empty;
        }

        int depth = 0;
        for (int i = open; i < code.Length; i++)
        {
            depth += code[i] switch { '{' => 1, '}' => -1, _ => 0 };
            if (depth == 0)
            {
                return code[open..i];
            }
        }

        return code[open..];
    }
}
