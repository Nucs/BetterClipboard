using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using BetterClipboard.Core.Content;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Updates;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Right-to-left languages in left-to-right windows (the owner's choice, 2026-11-09): Hebrew's translations come embedded
/// right to left, lines the code joins from pieces are embedded as a whole, and nothing else changes — English and the
/// other languages, values without right-to-left text, English fallbacks.
/// </summary>
public sealed class RightToLeftTextTests
{
    /// <summary>U+202B RIGHT-TO-LEFT EMBEDDING, written by its code point so no invisible character sits in this file.</summary>
    private const char Rle = (char)0x202B;

    /// <summary>U+202C POP DIRECTIONAL FORMATTING, which closes <see cref="Rle"/>.</summary>
    private const char Pdf = (char)0x202C;

    /// <summary>U+200F RIGHT-TO-LEFT MARK.</summary>
    private const char Rlm = (char)0x200F;

    /// <summary>
    /// Texts and whether they hold strongly right-to-left text: Hebrew and Arabic letters, a letter of Adlam (beyond the
    /// BMP), the right-to-left mark and the Arabic letter mark count; Latin, placeholders, Arabic-Indic digits (weak:
    /// they take the direction around them) and an empty text do not.
    /// </summary>
    public static TheoryData<string, bool> Texts => new()
    {
        { "שלום", true },
        { "مرحبا", true },
        { char.ConvertFromUtf32(0x1E900), true },
        { Rlm.ToString(), true },
        { ((char)0x061C).ToString(), true },
        { "Paste to {0} · 5 min ago", false },
        { "١٢٣", false },
        { string.Empty, false },
    };

    /// <summary>
    /// Catalog headers and their direction: none and <c>"ltr"</c> are left to right, <c>"rtl"</c> right to left, and
    /// anything else is refused (<see langword="null"/>), a misspelling or another case included.
    /// </summary>
    public static TheoryData<string, bool?> Directions => new()
    {
        { "{}", false },
        { """{ "direction": "ltr" }""", false },
        { """{ "direction": "rtl" }""", true },
        { """{ "direction": "RTL" }""", null },
        { """{ "direction": "rlt" }""", null },
        { """{ "direction": 1 }""", null },
        { """{ "direction": null }""", null },
    };

    /// <summary>
    /// Titles and the sentences the update texts make of them: a period is added unless one ends the title already, and
    /// for a right-to-left title it goes in before the embedding's closing mark, inside the sentence.
    /// </summary>
    public static TheoryData<string, string> Sentences => new()
    {
        { "Up to date", "Up to date." },
        { "Done.", "Done." },
        { "Downloading…", "Downloading…" },
        { "已是最新版本。", "已是最新版本。" },
        { $"{Rle}מעודכן{Pdf}", $"{Rle}מעודכן.{Pdf}" },
        { $"{Rle}מעודכן?{Pdf}", $"{Rle}מעודכן?{Pdf}" },
        { string.Empty, string.Empty },
        { $"{Rle}{Pdf}", $"{Rle}{Pdf}" },
        { "BetterClipboard 0.2.9 是最新发布版", "BetterClipboard 0.2.9 是最新发布版。" },
        { "最新です", "最新です。" },
        { "版本 0.2.9", "版本 0.2.9." },
        { "최신 버전", "최신 버전." },
    };

    /// <summary>U+200E LEFT-TO-RIGHT MARK, the mark that keeps a Latin word's trailing signs with it.</summary>
    private const char Lrm = (char)0x200E;

    /// <summary>
    /// Texts and what <see cref="UiText.KeepTrailingSignsWithTheirWord"/> makes of them: a mark after "++" or "#" that ends a
    /// Latin word, also at the end of a text and next to Hebrew; nothing for signs inside a word ("Win+V", "C++17"),
    /// after a digit ("60+") or at the start, for the "+" between a key and a Hebrew word, and no second mark.
    /// </summary>
    public static TheoryData<string, string> TrailingSigns => new()
    {
        // A shortcut whose second part is a word: the "+" joins the two, so it must not stay with the key.
        { "Ctrl+לחיצה", "Ctrl+לחיצה" },
        { "קיצורי Win+אות שלך (Win+V…)", "קיצורי Win+אות שלך (Win+V…)" },

        // Two signs, or a "#", are the name's own, whatever stands right behind them.
        { "Notepad++ש", $"Notepad++{Lrm}ש" },
        { "C#ש", $"C#{Lrm}ש" },
        { "Notepad++", $"Notepad++{Lrm}" },
        { "קבצים שנפתחו ב-Notepad++", $"קבצים שנפתחו ב-Notepad++{Lrm}" },
        { "Notepad++ · new 1", $"Notepad++{Lrm} · new 1" },
        { "C# and F#", $"C#{Lrm} and F#{Lrm}" },
        { "Win+V", "Win+V" },
        { "Ctrl+Shift+P", "Ctrl+Shift+P" },
        { "C++17", "C++17" },
        { "60+ matching", "60+ matching" },
        { "+1", "+1" },
        { $"Notepad++{Lrm}", $"Notepad++{Lrm}" },
        { string.Empty, string.Empty },
    };

    /// <summary>
    /// Pieces as they are cut out of a shown text, and what <see cref="UiText.Piece(string, UiLanguage)"/> makes of them for a
    /// Hebrew sentence: no embedding mark, whichever of the two (or both, or none) the cut took along; a left-to-right mark at both
    /// ends of a piece without Hebrew, so its dots and full stop stay with it; and "Notepad++" kept together already.
    /// </summary>
    public static TheoryData<string, string> Pieces => new()
    {
        { $"טקסט{Pdf}", "טקסט" },
        { $"{Rle}תצוגה", "תצוגה" },
        { $"{Rle}במרכז המסך{Pdf}", "במרכז המסך" },
        { "תמונה מוקטנת", "תמונה מוקטנת" },
        { $"{Rle}כרטיסיות של Notepad++{Lrm} שלא נשמרו{Pdf}", $"כרטיסיות של Notepad++{Lrm} שלא נשמרו" },
        { "Never record copies from these apps.", $"{Lrm}Never record copies from these apps.{Lrm}" },
        { "Puts back every known password manager…", $"{Lrm}Puts back every known password manager…{Lrm}" },
        { "Notepad++ unsaved tabs", $"{Lrm}Notepad++{Lrm} unsaved tabs{Lrm}" },
        { string.Empty, string.Empty },
        { $"{Rle}{Pdf}", string.Empty },
    };

    /// <summary>
    /// Hebrew texts with names in Latin letters, and whether only a sign parts two halves of a sentence between two of them
    /// (<see cref="OnlyASignBetweenNames"/>). The first ones stood in the interface and in the What's new window until 2026-12-30;
    /// lists, labels and explained names read right as they are and have to stay allowed.
    /// </summary>
    public static TheoryData<string, bool> NamesAndSigns => new()
    {
        { "מגיע עם WinUI 3; BetterClipboard עצמו לא מציג דפי אינטרנט.", true },
        { "אי אפשר להשתמש ב-0xE8: BetterClipboard עצמו שולח את הקוד הזה.", true },
        { "ממתין ל-{0} — Windows יוצר אותה.", true },
        { "BetterClipboard — {0} לפתיחה", true },
        { "גרסה {0}. BetterClipboard עדיין לא בדק.", true },
        { "פותח את BetterClipboard. {0} מתוך {1} לא פועלים.", true },
        { "\"FUZZ\" (Alt+F), בסוף תיבת החיפוש", true },
        { "הקובץ הפגום בשם \"{0}\" ({1}).", true },
        { "חוץ מבמהדורת Microsoft Store, BetterClipboard מציע עכשיו גרסה חדשה", true },
        { $"{Rle}קבצים ב-Notepad++{Lrm}; Everything מציג אותם{Pdf}", true },

        // With a Hebrew word between the two, each half keeps its own words.
        { "מגיע עם WinUI 3, אבל BetterClipboard עצמו לא מציג דפי אינטרנט.", false },
        { "BetterClipboard — לפתיחה: {0}", false },

        // A list of names reads from left to right on purpose, and so does a name with what explains it.
        { "רק Ctrl, Alt, Shift ו-Win יכולים להיות מוחזקים", false },
        { "יש להחזיק איתו Ctrl, Alt או Win.", false },
        { "בכרטיסיות Pwsh, Cmd ו-Everything", false },
        { "מקלדת לא נכונה (invoce, clpbrd, ghbdtn במקום", false },
        { "טרמינל, cmd, powershell, bash", false },
        { "אחרי פתיחת Everything (voidtools), הקבצים", false },

        // What a colon announces stands behind its name, and a number behind a Hebrew word keeps to the Hebrew side of a sign.
        { "לא ניתן היה לעדכן את BetterClipboard: {0}", false },
        { "התווים הראשונים מתוך {1:N0}. F3 פותח את כולו.", false },
        { "Comes with WinUI 3; BetterClipboard itself shows no web pages.", false },
        { string.Empty, false },
    };

    /// <summary>
    /// A name in Latin letters with the number behind it ("WinUI 3"), or the place of a value, which may be one. The place of a
    /// formatted number ("{1:N0}") is none (see the last examples of <see cref="NamesAndSigns"/>).
    /// </summary>
    private const string Name = @"(?:[A-Za-z][A-Za-z0-9+#]*(?:\s\d[\d.]*)?|\{\d+\})";

    /// <summary>The signs that part two halves of a sentence, each with a name on both sides of it: one pattern for every kind.</summary>
    private static readonly string[] SignsBetweenNames =
    [
        // A dash or a semicolon.
        Name + @"[""”)\]]*(?:;|\s[–—-])\s+[""“(\[]*(?:[A-Za-z]|\{\d)",

        // A colon, or the end of a sentence, before a name. A value behind a colon is what the colon announces.
        Name + @"[""”)\]]*[:.!?…]\s+[""“(\[]*[A-Za-z]",

        // The end of a sentence before a value: a number right behind a name joins its run, too.
        @"[A-Za-z][A-Za-z0-9+#]*[""”)\]]*[.!?…]\s+\{\d",

        // A quoted name before a bracket: only the opening quotation mark stays where it belongs, at the far end from the closing one.
        Name + @"[""”]\s*\((?:[A-Za-z]|\{\d)",

        // A comma between two names that are no list: of a list's names a Hebrew "or" or "and" joins the last two, or there are more.
        @"(?:^|[\u05D0-\u05EA""]\s|[\u05D0-\u05EA]-)[A-Za-z][A-Za-z0-9+#]*(?:\s[A-Za-z][A-Za-z0-9+#]*)*,\s[A-Za-z][A-Za-z0-9+#]*(?:\s[A-Za-z][A-Za-z0-9+#]*)*\s(?!או\s|ו-)[\u05D0-\u05EA]",
    ];

    /// <summary>The shipped Hebrew catalog.</summary>
    private static UiLanguage Hebrew => UiText.AllShipped.Single(language => language.Tag == "he");

    /// <summary>
    /// What a piece becomes for a Hebrew sentence (see <see cref="Pieces"/>), and that the finished sentence holds it unchanged,
    /// which is how Settings' search finds the place to mark; a left-to-right language gets the piece as it is.
    /// </summary>
    /// <param name="piece">The piece as it was cut out.</param>
    /// <param name="expected">The piece for a Hebrew sentence.</param>
    [Theory]
    [MemberData(nameof(Pieces))]
    public void Piece_IsFitForAnotherSentence(string piece, string expected)
    {
        Assert.Equal(expected, UiText.Piece(piece, Hebrew));
        Assert.Equal(piece, UiText.Piece(piece, UiText.English));

        string previous = UiText.Language;
        try
        {
            UiText.Language = "he";
            string value = UiText.Piece(piece);
            Assert.Equal(expected, value);
            string sentence = UiText.Format($"Also found as: {value}");
            Assert.Contains(value, sentence, StringComparison.Ordinal);
            Assert.Equal((Rle, Pdf), (sentence[0], sentence[^1]));
            Assert.DoesNotContain(sentence[1..^1], c => c is Rle or Pdf);
        }
        finally { UiText.Language = previous; }
    }

    /// <summary>A piece and its language are needed: a missing one would only show as an empty name in a sentence.</summary>
    [Fact]
    public void Piece_RefusesNull()
    {
        Assert.Throws<ArgumentNullException>(() => UiText.Piece(null!));
        Assert.Throws<ArgumentNullException>(() => UiText.Piece(null!, Hebrew));
        Assert.Throws<ArgumentNullException>(() => UiText.Piece("BC-TEST", null!));
    }

    /// <summary>
    /// A Hebrew prefix joins a name with a hyphen ("ב-Notepad++"), never with a maqaf (U+05BE), as docs/localization.md asks:
    /// some 190 strings do, and the one that did not (a notification of 0.2.16) read as if somebody else had written it.
    /// </summary>
    [Fact]
    public void Hebrew_JoinsPrefixesWithAHyphen() =>
        Assert.Empty(Hebrew.Strings.Values.Where(value => value.Contains('\u05BE', StringComparison.Ordinal)));

    /// <summary>
    /// "Your" is שלך in Hebrew everywhere, never the plural שלכם: some fifty strings say the first, and the one that said the
    /// second (an example's caption of 0.2.17) spoke to somebody else than its neighbors in the same Settings card. The verbs
    /// stay in the plural ("ערכתם", "בחרו"), the usual way to address a reader without guessing a gender, so only the
    /// possessive is checked.
    /// </summary>
    [Fact]
    public void Hebrew_SaysYourInOneWay()
    {
        Assert.DoesNotContain(Hebrew.Strings.Values, value => value.Contains("שלכם", StringComparison.Ordinal) || value.Contains("שלכן", StringComparison.Ordinal));

        // The check means something only while the catalog says it the other way at all.
        Assert.Contains(Hebrew.Strings.Values, value => value.Contains("שלך", StringComparison.Ordinal));
    }

    /// <summary>Hebrew is written right to left; every other shipped language, English first, is not.</summary>
    [Fact]
    public void Hebrew_IsTheOnlyRightToLeftLanguage()
    {
        Assert.True(Hebrew.IsRightToLeft);
        Assert.All(UiText.AllShipped.Where(language => language.Tag != "he"), language => Assert.False(language.IsRightToLeft, language.Tag));
    }

    /// <summary>
    /// Every Hebrew string with right-to-left text in it is embedded exactly once, its two marks at its ends and nowhere
    /// else (the catalog holds none of its own); the others are the few values without a letter of Hebrew, which must
    /// stay as they are: the list separator (embedding it would reorder English items in a list), the date patterns,
    /// PowerShell's name with its host, a template of placeholders only, and the size units KB, MB and GB, which Hebrew
    /// Windows writes in Latin letters too (bytes are "בתים", so that one is embedded; since 2026-11-16).
    /// </summary>
    [Fact]
    public void HebrewStrings_AreEmbeddedOnce()
    {
        var plain = new List<string>();
        foreach ((string key, string text) in Hebrew.Strings)
        {
            if (text.Length > 0 && text[0] == Rle)
            {
                Assert.Equal(Pdf, text[^1]);
                string inner = text[1..^1];
                Assert.DoesNotContain(Rle, inner);
                Assert.DoesNotContain(Pdf, inner);
                Assert.True(UiText.HoldsRightToLeftText(inner), key);
                continue;
            }

            Assert.False(UiText.HoldsRightToLeftText(text), key);
            Assert.DoesNotContain(Pdf, text);
            plain.Add(key);
        }

        Assert.Equal(
            [", ", "PowerShell ({0})", "d MMM", "d MMM yyyy", "{0:0.##} GB", "{0:0.#} KB", "{0:0.#} MB", "{0:0.0} MB", "{0}: {1}"],
            plain.Order(StringComparer.Ordinal));

        // A template with no letter of its own asks for the embedding with a leading mark: the phrase and its
        // parenthesis are then ordered right to left as one line.
        Assert.Equal($"{Rle}{Rlm}{{0}} ({{1}}){Pdf}", UiText.Translate("{0} ({1})", Hebrew));
    }

    /// <summary>
    /// Formatted text keeps its values inside the embedding (a group's name, a count), plural forms come embedded, a
    /// text no catalog has falls back to English without an embedding (English inside one would end with its period at
    /// the left), and the left-to-right languages hand out their text as it is.
    /// </summary>
    [Fact]
    public void Hebrew_FormattedText_KeepsItsValuesInside()
    {
        string previous = UiText.Language;
        try
        {
            UiText.Language = "he";

            // A variable, not a constant: an interpolation of constants only is a constant string, never a template.
            string group = "BC-TEST Work";
            string added = UiText.Format($"Add to {group}");
            Assert.Equal((Rle, Pdf), (added[0], added[^1]));
            Assert.Contains(group, added, StringComparison.Ordinal);

            int count = 5;
            string items = UiText.Plural(CultureInfo.InvariantCulture, count, $"{count:N0} item", $"{count:N0} items");
            Assert.Equal((Rle, Pdf), (items[0], items[^1]));
            Assert.Contains("5", items, StringComparison.Ordinal);

            Assert.Equal("BC-TEST no catalog holds this", UiText.Translate("BC-TEST no catalog holds this"));

            UiText.Language = "ru";
            Assert.DoesNotContain(Rle, UiText.Format($"Add to {group}"));
        }
        finally
        {
            UiText.Language = previous;
        }
    }

    /// <summary>
    /// A message worded in English for the log comes out in Hebrew embedded, with its matched parts inside, and a part
    /// that is itself one of the templates ("the release list") embedded inside it: every embedding is closed.
    /// </summary>
    [Fact]
    public void TranslateFormatted_InHebrew_IsEmbeddedAndBalanced()
    {
        string refused = UpdateMessages.Format(UpdateMessages.ServerRefused, UpdateMessages.TheReleaseList, 404);
        string hebrew = UiText.TranslateFormatted(refused, UpdateMessages.Templates, Hebrew);
        Assert.Equal((Rle, Pdf), (hebrew[0], hebrew[^1]));
        Assert.Contains("404", hebrew, StringComparison.Ordinal);
        Assert.True(hebrew.Count(c => c == Rle) >= 2, "the nested template is translated too");
        Assert.Equal(hebrew.Count(c => c == Rle), hebrew.Count(c => c == Pdf));
    }

    /// <summary>
    /// A line joined from pieces is embedded as a whole in Hebrew, so it reads from its first piece at the right, and is
    /// a plain join in every left-to-right language; an empty line gets no marks.
    /// </summary>
    [Fact]
    public void JoinLine_EmbedsOnlyRightToLeftLines()
    {
        Assert.Equal("Notepad · 5 min ago", UiText.JoinLine(" · ", ["Notepad", "5 min ago"], UiText.English));
        Assert.True(UiText.TryFind("zh-Hans", out var chinese));
        Assert.Equal("记事本 · 5 分钟前", UiText.JoinLine(" · ", ["记事本", "5 分钟前"], chinese));
        Assert.Equal($"{Rle}Notepad · לפני 5 דקות{Pdf}", UiText.JoinLine(" · ", ["Notepad", "לפני 5 דקות"], Hebrew));
        Assert.Equal(string.Empty, UiText.JoinLine(" · ", [], Hebrew));
        Assert.Throws<ArgumentNullException>(() => UiText.JoinLine(" · ", null!, Hebrew));
    }

    /// <summary>
    /// The forgotten list's title is one line of pieces too (the kind and the count): in Hebrew it is embedded as a whole,
    /// with each translated piece's own embedding inside, so it reads from the kind at the right. Until 2026-11-16 it was a
    /// plain interpolation, laid out from the left; English and Chinese stay plain joins.
    /// </summary>
    [Fact]
    public void ForgottenTitle_IsOneLineInHebrew()
    {
        var item = new ForgottenItem(1, ClipKind.Text, 23, null, null, null, null, DateTimeOffset.UnixEpoch, 0, null);
        string previous = UiText.Language;
        try
        {
            UiText.Language = "he";
            string title = ForgottenText.Title(item, CultureInfo.InvariantCulture);
            Assert.Equal((Rle, Pdf), (title[0], title[^1]));
            string inner = title[1..^1];
            Assert.Equal($"{UiText.Translate("Text")} · {UiText.Plural(CultureInfo.InvariantCulture, 23, $"{23:N0} character", $"{23:N0} characters")}", inner);

            UiText.Language = "en";
            Assert.Equal("Text · 23 characters", ForgottenText.Title(item, CultureInfo.InvariantCulture));
        }
        finally { UiText.Language = previous; }
    }

    /// <summary>
    /// A picture's size keeps its width at the left in Hebrew, wherever it is shown: on a card, in its description, among the
    /// facts of its file, in the list of what is forgotten. Without marks the two numbers follow the line's direction, and a
    /// picture 320 wide and 200 high read "200 × 320", while Explorer said "320 x 200" beside it.
    /// </summary>
    [Fact]
    public void PixelSize_KeepsItsWidthAtTheLeftInHebrew()
    {
        const int Width = 320;
        const int Height = 200;
        string size = $"{Lrm}320 × 200{Rlm}";
        Assert.Equal(size, UiText.PixelSize(Width, Height, Hebrew));
        Assert.Equal("320 × 200", UiText.PixelSize(Width, Height, UiText.English));

        // No digit grouping, whatever Windows' region: "1,920 × 1,080" is not how anyone writes a size.
        Assert.Equal("7680 × 2160", UiText.PixelSize(7680, 2160, UiText.English));
        Assert.Throws<ArgumentNullException>(() => UiText.PixelSize(Width, Height, null!));

        var entry = new ClipEntry
        {
            Id = 1,
            Kind = ClipKind.Image,
            Preview = ContentClassifier.DescribeImage(Width, Height),
            ContentHash = "BC-TEST",
            CreatedUtc = TestData.Now,
            LastUsedUtc = TestData.Now,
            SourceAppName = "Notepad",
            ImageWidth = Width,
            ImageHeight = Height,
        };
        var forgotten = new ForgottenItem(1, ClipKind.Image, null, null, Width, Height, null, TestData.Now, 0, null);
        var file = new SourceFile(@"C:\BC-TEST\1.png", 1000, null, null, "PNG");
        string previous = UiText.Language;
        try
        {
            UiText.Language = "he";
            Assert.Contains(CaptionPieces.ForEntry(entry, null, TestData.Now), piece => piece.Text == size);
            Assert.Contains(size, SourceFileText.Facts(file, Width, Height));
            Assert.Contains($" · {size}{Pdf}", PreviewText.Display(entry.Kind, entry.Preview, [ClipFormatNames.Png]), StringComparison.Ordinal);
            Assert.Contains($" · {size}{Pdf}", ForgottenText.Title(forgotten, CultureInfo.InvariantCulture), StringComparison.Ordinal);
        }
        finally { UiText.Language = previous; }
    }

    /// <summary>
    /// A line that two elements share keeps its separator between them. WinUI runs a text in the direction of its first letter, so
    /// a separator typed in front of a Hebrew word turns with it: the viewer showed "C:\Pictures" and " · modified 14:02" with the
    /// dot at the far end and the two run together, and the panel's header the arrow of "Clipboard › Work" behind the group's
    /// name, in an English interface as well. Such a text names the window's reading order, or the separator is an element of its
    /// own.
    /// </summary>
    [Fact]
    public void App_SeparatorBetweenTwoElements_StaysBetweenThem()
    {
        var sources = WindowBuildSourceTests.AppSources().ToList();
        var loose = new List<string>();
        int found = 0;
        foreach (var (file, code) in sources)
        {
            foreach (Match typed in Regex.Matches(code, @"[=:]\s*""\s?[·›]\s""\s*\+"))
            {
                found++;
                int made = code.LastIndexOf("new TextBlock", typed.Index, StringComparison.Ordinal);
                string element = made < 0 ? string.Empty : TextLanguageTests.Initializer(code, made);
                if (!element.Contains(typed.Value, StringComparison.Ordinal) || !element.Contains("TextReadingOrder = TextReadingOrder.UseFlowDirection", StringComparison.Ordinal))
                {
                    loose.Add($"{Path.GetFileName(file)}:{code.AsSpan(0, typed.Index).Count('\n') + 1}: {typed.Value}");
                }
            }
        }

        Assert.True(found >= 1, "No separator in front of a text was found: the search no longer matches the sources.");
        Assert.True(loose.Count == 0, "Separators that turn around with a Hebrew text behind them:\n" + string.Join("\n", loose));

        // The header's arrow, right before the names, and the language list's dot, whose text is set in its code.
        string views = Path.GetDirectoryName(sources.First(source => Path.GetFileName(source.File) == "ClipboardFlyout.xaml.cs").File)!;
        string header = Regex.Replace(File.ReadAllText(Path.Combine(views, "ClipboardFlyout.xaml")), "<!--.*?-->", string.Empty, RegexOptions.Singleline);
        Assert.Matches(@"<TextBlock[^>]*\sText=""›""[^>]*/>\s*<TextBlock[^>]*\sText=""\{x:Bind ViewModel\.GroupTitle,", header);
        Assert.Matches(@"<TextBlock[^>]*x:Name=""DetailText""[^>]*\sTextReadingOrder=""UseFlowDirection""", File.ReadAllText(Path.Combine(views, "LanguageOptionView.xaml")));
    }

    /// <summary>What a Latin word's trailing signs get (see <see cref="TrailingSigns"/>).</summary>
    /// <param name="text">The text.</param>
    /// <param name="expected">The text with its marks.</param>
    [Theory]
    [MemberData(nameof(TrailingSigns))]
    public void KeepTrailingSignsWithTheirWord_MarksOnlyAWordsTrailingSigns(string text, string expected) =>
        Assert.Equal(expected, UiText.KeepTrailingSignsWithTheirWord(text));

    /// <summary>
    /// "Notepad++" keeps its "++" in Hebrew, which showed it as "++Notepad" in the release QA of 2026-11-09: in a caption
    /// joined from pieces (an app's name is not translated, so it reaches the line as it is), and in the shipped Hebrew
    /// catalog's own strings; a left-to-right language's line gets no mark.
    /// </summary>
    [Fact]
    public void NotepadPlusPlus_KeepsItsSignsInHebrew()
    {
        Assert.Equal($"{Rle}Notepad++{Lrm} · לפני 3 דק׳ · נתיב{Pdf}", UiText.JoinLine(" · ", ["Notepad++", "לפני 3 דק׳", "נתיב"], Hebrew));
        Assert.Equal("Notepad++ · 3 min ago", UiText.JoinLine(" · ", ["Notepad++", "3 min ago"], UiText.English));

        string files = UiText.Translate("Files opened in Notepad++", Hebrew);
        Assert.Contains($"Notepad++{Lrm}", files, StringComparison.Ordinal);
        Assert.Equal((Rle, Pdf), (files[0], files[^1]));

        // Every shipped Hebrew string that names Notepad++ next to Hebrew, its own end or a sign, keeps the "++" with it.
        int unkept = Hebrew.Strings.Values.Count(value => System.Text.RegularExpressions.Regex.IsMatch(value, @"[A-Za-z]\+\+(?![A-Za-z0-9\u200E])"));
        Assert.Equal(0, unkept);
    }

    /// <summary>
    /// "Ctrl+click" and "Win+letter" keep their "+" between the two parts in Hebrew. The rule that keeps the signs of
    /// "Notepad++" with their word took this one for such a sign as well: the interface showed the "+" on the far side of the key,
    /// and the key and the word glued to each other.
    /// </summary>
    [Fact]
    public void ShortcutWithAWord_KeepsItsPlusBetweenTheTwo()
    {
        Assert.Equal($"{Rle}Ctrl+לחיצה{Pdf}", UiText.Translate("Ctrl+Click", Hebrew));

        var joined = Hebrew.Strings.Values.Where(value => System.Text.RegularExpressions.Regex.IsMatch(value, @"[A-Za-z]\+\u200E?[\u05D0-\u05EA]")).ToList();
        Assert.True(joined.Count >= 5, $"only {joined.Count} texts name a key and a word: are they still written with a \"+\"?");
        Assert.DoesNotContain(joined, value => value.Contains($"+{Lrm}", StringComparison.Ordinal));
    }

    /// <summary>
    /// In no Hebrew string does a sign alone part two halves of a sentence that have a name on both sides of it. Unicode's rules run
    /// Latin letters and the signs between them from left to right, as if they were one name, so the words of the two halves change
    /// places: the tip of the tray icon ("BetterClipboard — Win+V to open") had the shortcut at its beginning and "to open" beside
    /// BetterClipboard. A Hebrew word between the two keeps them apart (docs/localization.md, "Two names with only a sign").
    /// </summary>
    [Fact]
    public void HebrewStrings_HaveAWordBetweenTwoNames() =>
        Assert.Empty(Hebrew.Strings.Where(pair => OnlyASignBetweenNames(pair.Value)).Select(pair => pair.Key));

    /// <summary>What counts as two names with only a sign between them (see <see cref="NamesAndSigns"/>).</summary>
    /// <param name="text">The text.</param>
    /// <param name="expected">Whether a sign alone parts a sentence there.</param>
    [Theory]
    [MemberData(nameof(NamesAndSigns))]
    public void OnlyASignBetweenNames_TellsSentencesFromLists(string text, bool expected) =>
        Assert.Equal(expected, OnlyASignBetweenNames(text));

    /// <summary>Which texts count as right-to-left (see <see cref="Texts"/>).</summary>
    /// <param name="text">The text.</param>
    /// <param name="expected">Whether it holds strongly right-to-left text.</param>
    [Theory]
    [MemberData(nameof(Texts))]
    public void HoldsRightToLeftText_CountsStrongCharactersOnly(string text, bool expected) =>
        Assert.Equal(expected, UiText.HoldsRightToLeftText(text));

    /// <summary>What a catalog header's direction means (see <see cref="Directions"/>).</summary>
    /// <param name="header">The header's JSON.</param>
    /// <param name="expected">Whether it is right to left, or <see langword="null"/> for a refused header.</param>
    [Theory]
    [MemberData(nameof(Directions))]
    public void ReadDirection_AcceptsOnlyLtrAndRtl(string header, bool? expected)
    {
        using var document = JsonDocument.Parse(header);
        if (expected is { } rightToLeft)
        {
            Assert.Equal(rightToLeft, UiText.ReadDirection(document.RootElement, "xx"));
        }
        else
        {
            Assert.Throws<InvalidDataException>(() => UiText.ReadDirection(document.RootElement, "xx"));
        }
    }

    /// <summary>A title made a sentence (see <see cref="Sentences"/>).</summary>
    /// <param name="title">The title.</param>
    /// <param name="expected">The sentence.</param>
    [Theory]
    [MemberData(nameof(Sentences))]
    public void AsSentence_PutsThePeriodInsideTheEmbedding(string title, string expected) =>
        Assert.Equal(expected, UpdateText.AsSentence(title));

    /// <summary>
    /// Whether a Hebrew text has two names in Latin letters with only a sign between two halves of a sentence: Unicode's rules run
    /// both, and the sign with them, from left to right as one name. <see cref="WhatsNewContentTests"/> ask the same of the What's
    /// new window's texts.
    /// </summary>
    /// <param name="text">
    /// The text as it is shown, without Markdown. The marks nobody sees may be in it; one that turns a sign to the Hebrew side (U+200F
    /// behind it) counts as a word between the two.
    /// </param>
    /// <returns><see langword="true"/> for such a sign; never for a text without Hebrew.</returns>
    internal static bool OnlyASignBetweenNames(string text)
    {
        // The embedding, the marks behind "Notepad++" and the glue of a shortcut stand between a name and its sign for the eye of a pattern
        // only.
        string bare = string.Concat(text.Where(c => c is not (Rle or Pdf or Lrm or (char)0x2060)));
        return UiText.HoldsRightToLeftText(bare) && SignsBetweenNames.Any(pattern => Regex.IsMatch(bare, pattern, RegexOptions.CultureInvariant));
    }
}
