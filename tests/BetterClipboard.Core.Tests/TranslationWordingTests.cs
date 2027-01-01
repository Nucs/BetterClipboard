using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using BetterClipboard.Core.Editions;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// A translation reads right where it stands: with its language's own marks and spaces, inside the sentences that take it in,
/// saying what the English says, calling a thing by the name it has beside it, and fitting its room. No other check sees any of
/// this: such a text has its entry, its placeholders and no English in it. Every row and rule here was found by reading
/// (<c>docs/localization.md</c>, "Checking that nothing bypasses the catalogs"); a new finding becomes a new row.
/// </summary>
public sealed partial class TranslationWordingTests
{
    /// <summary>
    /// A language and the quotation marks its texts use, outer and inner. An apostrophe (') is one of them only where it quotes:
    /// Hebrew writes it behind a letter to change its sound.
    /// </summary>
    public static TheoryData<string, string> QuotationMarks => new()
    {
        { "zh-Hans", "“”" },

        // „“ only inside « »: a name that has quotation marks of its own, named in quotation marks.
        { "ru", "«»„“" },
        { "es", "“”" },
        { "he", "\"" },
    };

    /// <summary>
    /// A language, the words a translation must hold, and its English text. Each of these once said something else than the
    /// English, with every word in it right by itself.
    /// </summary>
    public static TheoryData<string, string, string> SaysWhatIsMeant => new()
    {
        // It said "the app in which you were the last one".
        { "ru", "приложение, с которым вы работали последним", "The panel now stays open after pasting: click item after item, and each goes into the app you were last in. Click the pin again to unpin." },

        // It said "they move at once, except cards", as if the cards were titles.
        { "ru", "на всех карточках, кроме тех, которым", "Where titles stand (a card's menu › Title…, or Ctrl+T). They move at once, except on cards you gave a place of their own in the title dialog." },

        // They said "a copy of the installer is in this folder".
        { "es", "copia instalada con el instalador", "A copy from the installer is in {0} (version {1}). Only one BetterClipboard can be installed, so the Microsoft Store edition takes its place and uninstalls the other copy." },
        { "es", "copia instalada con el instalador", "A copy from the installer is in {0} (version {1}). Only one BetterClipboard can be installed, so the Microsoft Store edition takes its place and uninstalls the other copy. This edition already has a history of its own, so the other copy's history is not brought over: it stays in {2}." },
        { "es", "copia instalada con el instalador", "A copy from the installer is in {0} (version {1}). Only one BetterClipboard can be installed, so the Microsoft Store edition takes its place and uninstalls the other copy. Your history, pins and settings stay as they are: both copies use the same folder." },
        { "es", "copia instalada con el instalador", "A copy from the installer is in {0} (version {1}). Only one BetterClipboard can be installed, so the Microsoft Store edition takes its place: it brings your history over, checks it, and then uninstalls the other copy." },
    };

    /// <summary>
    /// A language, the part of its word that no ending changes, and the English texts that name the thing. The first text of a
    /// row is the one the others follow: a column's heading, a setting's title.
    /// </summary>
    public static TheoryData<string, string, string[]> OneThing => new()
    {
        // What cards show: the column "On hover", the setting that opens a picture under the mouse, and the captions over the
        // examples. The captions once said "the same text, the mouse is on it".
        {
            "ru",
            "наведени",
            [
                "On hover",
                "Peek on hover",
                "The same text with the mouse on it",
                "The same picture with the mouse on it",
                "The same link with the mouse on it",
                "Where each part of a card shows: above the content, below it, only while the mouse is on the card, or not at all. A card never goes blank: with nothing else left to show, its content stays. The text viewer still shows where a copy came from and when.",
            ]
        },

        // Search box: the pictures' captions stand alone, so "the glass" of the last one needs its whole name. Alone, the word is
        // the frosted glass of Background transparency, a few cards further up.
        {
            "he",
            "המגדלת",
            ["After a click on the glass, Ctrl+F or the first letter"]
        },

        // Bottom bar: the word for a row or a line made the title "the bottom line", as in a conclusion.
        {
            "he",
            "סרגל",
            [
                "Bottom bar",
                "The end of the panel, with the bar",
                "The end of the panel: the cards take the bar's room",
            ]
        },
    };

    /// <summary>
    /// A text, and the one it takes in at its first place. The second is a sentence's beginning by itself, so a translation of
    /// the first that begins the same way says its verb twice.
    /// </summary>
    public static TheoryData<string, string> TakenIn => new()
    {
        // Settings › Integrations, Claude Code prompts and Codex prompts: where the prompts are read, and when.
        { "{0} as {1} writes them (only the new bytes).\n{2}{3}{4}", "Reads {0}" },
        { "{0} as {1} writes them (only the new bytes).\n{2}{3}{4}", "Reads {0} (session files and the CLI history)" },

        // Settings › App, Start with Windows: what the switch does, then what this PC already does for everyone.
        { "{0} It is set up to start for every user of this PC; turning this off changes that only for you.", "Start quietly in the notification area when you sign in." },
        { "{0} Its entry for every user of this PC is turned off in Windows' startup apps, so turning this on adds one just for you.", "Start quietly in the notification area when you sign in." },
    };

    /// <summary>
    /// An English text, one of its places, and the English of words that stand there which Chinese has its own for: a time, an
    /// app's name, a whole sentence. The space before them is right beside "PowerShell", and a hole beside "命令提示符".
    /// </summary>
    public static TheoryData<string, int, string> TakesChineseIn => new()
    {
        { "kept out {0:N0} times, last {1}", 1, "just now" },
        { "from {0}", 0, "Command Prompt" },
        { "Delete what BetterClipboard stored from {0}?", 0, "Command Prompt" },
        { "Delete what BetterClipboard stored from {0}?", 0, "Snipping Tool and Win+PrtScn" },
        { "Nothing is stored from {0}.", 0, "Command Prompt" },
        { "No command you typed in {0} {1}.", 0, "Command Prompt" },
        { "ShareX found (via {0}).", 0, "running process" },
        { "ShareX found: {0} (via {1}).", 1, "personal folder" },

        // The panel's footer under several groups whose names do not fit: they are counted ("4 个分组").
        { "{0:N0} in {1}", 1, "{0:N0} groups#other" },

        // Windows' own words stand there too, and those are in Windows' language: neither may need the space.
        { "The history could not be copied: {0} Nothing was changed.", 0, EditionDataMigrator.TargetHoldsHistory },
    };

    /// <summary>
    /// A language quotes in one way. The marks are part of how a text looks, and Spanish quoted most names “like this”, a few
    /// «like this» and file names 'like this', at times two ways in one card.
    /// </summary>
    /// <param name="tag">The language.</param>
    /// <param name="own">The marks it uses.</param>
    [Theory]
    [MemberData(nameof(QuotationMarks))]
    public void QuotationMarks_AreTheLanguagesOwn(string tag, string own)
    {
        const string Marks = "\"“”„‟«»‹‘’‚״「」『』";
        var foreign =
            from row in Texts(tag)
            let marks = row.Text.Where(character => Marks.Contains(character) && !own.Contains(character)).Distinct().ToArray()
            where marks.Length > 0 || QuotingApostrophe().IsMatch(row.Text)
            select $"{new string(marks)} {row.Text}";
        Assert.Empty(foreign);
    }

    /// <summary>
    /// Chinese writes no space between its sentences, nor between two of its words: a full stop or a comma already takes the
    /// width of a character, half of it blank. A text that takes a whole sentence in, or is glued behind one, shows it: the
    /// English needs the space there, and a translation that keeps it leaves a hole in the line.
    /// </summary>
    [Fact]
    public void Chinese_LeavesNoSpaceAfterASentence()
    {
        // Its first value is .NET's own description of a regular expression's fault, in English: a space ends that sentence.
        const string AfterEnglish = "{0} Turn off .* (Alt+E) to search for these characters as they are.";

        var holes =
            from row in Texts("zh-Hans")

            // " · 3 kept" and " — none overwritten": a sign with a space on either side, in every language. And one text ends in
            // a space on purpose: "这 " stands before a figure ("这 4 个分组").
            where (row.Text.EndsWith(' ') && row.English != "these ")
                || (row.Text.StartsWith(' ') && !row.Text.StartsWith(" ·", StringComparison.Ordinal) && !row.Text.StartsWith(" —", StringComparison.Ordinal))
                || SpaceBetweenChinese().IsMatch(row.Text)
                || (row.English != AfterEnglish && SentencePlace().Matches(row.English).Any(place => Regex.IsMatch(row.Text, $@" \{{{place.Groups[1].Value}\}}|\{{{place.Groups[1].Value}\}} ")))
            select row.Text;
        Assert.Empty(holes);
    }

    /// <summary>A text and the Chinese words it takes in read as one line, without a space between the two (see <see cref="TakesChineseIn"/>).</summary>
    /// <param name="english">The English text.</param>
    /// <param name="place">The number of the place the words go to.</param>
    /// <param name="words">The words, in English.</param>
    [Theory]
    [MemberData(nameof(TakesChineseIn))]
    public void Chinese_LeavesNoHoleBesideItsOwnWords(string english, int place, string words)
    {
        Assert.True(UiText.TryFind("zh-Hans", out var chinese));

        // A counted text is kept by its form; the others stand under their English.
        string key = chinese.Strings.ContainsKey(english) ? english : english + "#other";
        Assert.All([key, words], text => Assert.True(chinese.Strings.ContainsKey(text), $"zh-Hans has no entry for \"{text}\""));

        object[] values = ["7", "8", "9"];
        values[place] = chinese.Strings[words];
        string text = string.Format(CultureInfo.InvariantCulture, chinese.Strings[key], values);
        Assert.False(HoleInChinese().IsMatch(text), text);
    }

    /// <summary>
    /// "中" (in) and "共" (altogether) are plain words, and side by side they are another one: 中共, the Chinese Communist Party. It
    /// stood under every group ("工作 中共 5 项"). A count of what something holds has other words: "工作：5 项", "历史中有 5 条命令".
    /// </summary>
    [Fact]
    public void Chinese_CountsWithoutNamingAParty() =>
        Assert.DoesNotContain(Texts("zh-Hans").Select(row => row.Text), text => text.Replace(" ", string.Empty, StringComparison.Ordinal).Contains("中共", StringComparison.Ordinal));

    /// <summary>
    /// A time stands in words ("刚刚") or begins with a figure ("5 分钟前"). Behind a Chinese word the first wants no space and the
    /// second one, so Chinese sets a time off with a sign ("修改时间：刚刚"). The texts are read from the code: a new one with a time
    /// in it is held to the same.
    /// </summary>
    [Fact]
    public void Chinese_LeavesNoHoleBeforeATime()
    {
        Assert.True(UiText.TryFind("zh-Hans", out var chinese));
        string[] times = [chinese.Strings["just now"], string.Format(CultureInfo.InvariantCulture, chinese.Strings["Yesterday {0}"], "14:02")];
        Assert.DoesNotContain(
            TextsWithATime().SelectMany(english => times.Select(time => string.Format(CultureInfo.InvariantCulture, chinese.Strings[english], time))),
            text => HoleInChinese().IsMatch(text));
    }

    /// <summary>
    /// A month's short name can end in a full stop ("5 дек."), and at the end of a sentence that is the sentence's own: Russian
    /// showed "Выпущена 5 дек.." for every release older than a week. Checked with each language's own months, and with a stop
    /// behind every one of them, as some regions write them (English in Canada, Spanish on Windows 10).
    /// </summary>
    /// <param name="tag">The language.</param>
    [Theory]
    [InlineData("en")]
    [InlineData("zh-Hans")]
    [InlineData("ru")]
    [InlineData("es")]
    [InlineData("he")]
    public void ATimeAtTheEndOfASentence_BringsNoSecondFullStop(string tag)
    {
        var now = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
        string previous = UiText.Language;
        try
        {
            UiText.Language = tag;
            var own = UiText.Current.Culture;
            var stops = (CultureInfo)own.Clone();

            // Behind a letter only: "נוב׳" has its sign already. The thirteenth name, for calendars with a leap month, is empty.
            string[] months = [.. own.DateTimeFormat.AbbreviatedMonthNames.Select(month => month.Length > 0 && char.IsLetter(month[^1]) ? month + "." : month)];
            stops.DateTimeFormat.AbbreviatedMonthNames = months;
            stops.DateTimeFormat.AbbreviatedMonthGenitiveNames = months;

            var sentences = TextsWithATime();
            var texts = new List<string>();
            foreach (var culture in new[] { own, stops })
            {
                // Eleven months back from today, one date in each: all of them in the short form without a year.
                foreach (int month in Enumerable.Range(1, 11))
                {
                    string time = RelativeTimeFormatter.Format(now.AddMonths(-month), now, TimeZoneInfo.Utc, culture);
                    texts.AddRange(sentences.Select(english => UiText.Format(FormattableStringFactory.Create(english, time))));
                }
            }

            Assert.Empty(texts.Where(text => TwoFullStops().IsMatch(text)).Distinct());

            // The months did get their stops, or this looked at nothing.
            Assert.True(tag == "zh-Hans" || texts.Any(text => Regex.IsMatch(text, @"\p{L}\.\p{Cf}*$")), "No text ends in a month with a full stop.");
        }
        finally { UiText.Language = previous; }
    }

    /// <summary>
    /// What the rule of <see cref="ATimeAtTheEndOfASentence_BringsNoSecondFullStop"/> covers: any value that ends in a letter and a
    /// full stop, right before the sentence's own, on every way a text is filled in. The value itself stays to the letter.
    /// </summary>
    [Fact]
    public void AnAbbreviationsFullStop_EndsTheSentenceToo()
    {
        string previous = UiText.Language;
        try
        {
            UiText.Language = "en";
            Assert.Equal("Checked 4:00 p. m.", UiText.Format($"Checked {"4:00 p. m."}."));
            Assert.Equal("Checked 5 Dec.", UiText.Format(CultureInfo.InvariantCulture, $"Checked {"5 Dec."}."));
            Assert.Equal("Version 1 b. Asking GitHub for the list of releases.", UiText.Format($"Version {"1 b."}. Asking GitHub for the list of releases."));
            Assert.Equal("You have 1 b. Checked now.", UiText.Format($"You have {"1 b."}.{" Checked now."}"));

            // The same value in the middle of a sentence and at its end: only the end has a stop to spare.
            Assert.Equal("5 Dec. or 5 Dec.", UiText.Format(FormattableStringFactory.Create("{0} or {0}.", "5 Dec.")));

            // The key "." is no abbreviation: the shortcut keeps its sign, and the sentence its stop.
            Assert.Equal("Enter adds Win+.. Press other keys to change it.", UiText.Format($"Enter adds {"Win+."}. Press other keys to change it."));

            // A stop that begins something else is not the sentence's.
            Assert.Equal("file no..zip", UiText.Format($"file {"no."}.zip"));
            Assert.Equal("Reading no....", UiText.Format($"Reading {"no."}..."));

            // Counted texts, and texts taken over from a component.
            Assert.Equal("2 items, last 5 Dec.", UiText.Plural(CultureInfo.InvariantCulture, 2, $"{2} item, last {"5 Dec."}.", $"{2} items, last {"5 Dec."}."));
            Assert.True(UiText.TryFind("he", out var hebrew));
            Assert.True(UiText.TryFind("ru", out var russian));
            const string Refused = "Notepad++ cannot be asked which files it opens: {0}.";
            Assert.EndsWith("Access is denied.", UiText.TranslateFormatted(Refused.Replace("{0}", "Access is denied.", StringComparison.Ordinal), [Refused], russian), StringComparison.Ordinal);
            Assert.EndsWith("Access is denied.\u202C", UiText.TranslateFormatted(Refused.Replace("{0}", "Access is denied.", StringComparison.Ordinal), [Refused], hebrew), StringComparison.Ordinal);

            // A right-to-left value closes its marks behind its stop.
            UiText.Language = "he";
            Assert.DoesNotMatch(TwoFullStops(), UiText.Format($"Checked {"\u202Bיום א.\u202C"}."));
        }
        finally { UiText.Language = previous; }
    }

    /// <summary>
    /// Whole sentences that the code puts one after the other stand as each language writes them: with a space between them, which a
    /// full-width stop has inside already. The sign says so, not the language: a sentence that stays in English in a Chinese line
    /// (Windows' own words) still needs its space.
    /// </summary>
    [Fact]
    public void Sentences_StandTogetherAsTheirLanguageWritesThem()
    {
        Assert.True(UiText.TryFind("zh-Hans", out var chinese));
        Assert.True(UiText.TryFind("he", out var hebrew));
        Assert.Equal("It is out. You have 1.", UiText.JoinSentences(["It is out.", "You have 1."], UiText.English));
        Assert.Equal("已发布。当前版本：1。", UiText.JoinSentences(["已发布。", "当前版本：1。"], chinese));
        Assert.Equal("失败！（代码 5）请重试。", UiText.JoinSentences(["失败！（代码 5）", "请重试。"], chinese));
        Assert.Equal("Access is denied. 未做任何更改。", UiText.JoinSentences(["Access is denied.", "未做任何更改。"], chinese));

        // "…" and "”" are the same characters in every language: the word before them says whose they are.
        Assert.Equal("正在检查更新…版本 1。", UiText.JoinSentences(["正在检查更新…", "版本 1。"], chinese));
        Assert.Equal("他说：“好。”版本 1。", UiText.JoinSentences(["他说：“好。”", "版本 1。"], chinese));
        Assert.Equal("Checking… 版本 1。", UiText.JoinSentences(["Checking…", "版本 1。"], chinese));
        Assert.Equal("He said “yes.” Version 1.", UiText.JoinSentences(["He said “yes.”", "Version 1."], UiText.English));

        // Without any sign at the end the space is all that parts the two.
        Assert.Equal("已发布 版本 1。", UiText.JoinSentences(["已发布", "版本 1。"], chinese));

        // Embedded as one line, and the invisible marks of its sentences are looked past.
        Assert.Equal("\u202B\u202Bיש עדכון.\u202C \u202Bהגרסה: 1.\u202C\u202C", UiText.JoinSentences(["\u202Bיש עדכון.\u202C", "\u202Bהגרסה: 1.\u202C"], hebrew));

        // A sentence that is not there leaves no space behind.
        Assert.Equal("One.", UiText.JoinSentences(["One.", string.Empty], UiText.English));
        Assert.Equal("One. Two.", UiText.JoinSentences(["One.", string.Empty, "Two."], UiText.English));
        Assert.Equal("One.", UiText.JoinSentences([string.Empty, "One."], UiText.English));
        Assert.Equal(string.Empty, UiText.JoinSentences([], hebrew));
        Assert.Throws<ArgumentNullException>(() => UiText.JoinSentences(null!, chinese));
        Assert.Throws<ArgumentNullException>(() => UiText.JoinSentences(["One."], null!));
    }

    /// <summary>
    /// A Hebrew sentence asks in the plural ("לחצו"), which addresses anyone; the singular ("הדבק") is what Windows writes on a
    /// button, where it names the command. One hint under the search of Settings asked a man.
    /// </summary>
    [Fact]
    public void Hebrew_AsksInThePlural() =>
        Assert.DoesNotContain(Texts("he").Select(row => row.Text), text => text.TrimEnd('\u202C').EndsWith('.') && AsksOneMan().IsMatch(text));

    /// <summary>The translation holds the words that make it say what the English says (see <see cref="SaysWhatIsMeant"/>).</summary>
    /// <param name="tag">The language.</param>
    /// <param name="words">The words the translation must hold.</param>
    /// <param name="english">The English text.</param>
    [Theory]
    [MemberData(nameof(SaysWhatIsMeant))]
    public void Translation_SaysWhatIsMeant(string tag, string words, string english)
    {
        Assert.True(UiText.TryFind(tag, out var language));

        // A text whose English changed falls back to English here: say so instead of blaming its translation.
        Assert.True(language.Strings.ContainsKey(english), $"{tag} has no entry for \"{english}\"");
        Assert.Contains(words, UiText.Translate(english, language), StringComparison.Ordinal);
    }

    /// <summary>Every text of a row names the thing by the row's word (see <see cref="OneThing"/>).</summary>
    /// <param name="tag">The language.</param>
    /// <param name="word">The part of the word every text must hold.</param>
    /// <param name="english">The English texts whose translations are looked at.</param>
    [Theory]
    [MemberData(nameof(OneThing))]
    public void OneThing_HasOneName(string tag, string word, string[] english)
    {
        Assert.True(UiText.TryFind(tag, out var language));
        Assert.All(
            english,
            text =>
            {
                // A text whose English changed falls back to English here: say so instead of blaming its translation.
                Assert.True(language.Strings.ContainsKey(text), $"{tag} has no entry for \"{text}\"");
                Assert.Contains(word, UiText.Translate(text, language), StringComparison.OrdinalIgnoreCase);
            });
    }

    /// <summary>
    /// The panel's key hints stay short enough for the bar they share with the number of items. The bar cuts the end of a hint
    /// that has no room, in the middle of a word, so a long translation loses the last key it names: the Russian and the Spanish
    /// "type to search" pushed "Ctrl+P pin" out of the panel's default width, beside no more than "213 items".
    /// </summary>
    /// <remarks>
    /// Characters stand in for a width that no test can measure without the fonts: 60 of them take about 290 DIPs of the bar's
    /// type, and "213 items" leaves 280 to 310 there, by the language.
    /// </remarks>
    [Fact]
    public void KeyHints_LeaveTheNumberOfItemsItsRoom()
    {
        const int Room = 60;

        // The sign of the Enter key is in every hint and in no other text.
        var hints = UiText.AllShipped.SelectMany(language => language.Strings.Keys).Where(english => english.Contains('↵')).Distinct().ToList();
        Assert.True(hints.Count >= 7, $"only {hints.Count} hints were found: are they still told by the sign of the Enter key?");

        var tooLong =
            from language in UiText.AllShipped
            from english in hints
            let hint = UiText.Translate(english, language)
            let length = hint.Sum(LettersWide)
            where length > Room
            select $"{language.Tag}, {length} of {Room}: {hint}";
        Assert.Empty(tooLong);
    }

    /// <summary>
    /// A text that takes another one in reads as one sentence: no word stands twice in a row where the two meet. In Chinese the
    /// file a prompt is read from comes after the verb, and both halves had one: "reads reads C:\…\history.jsonl".
    /// </summary>
    /// <param name="outer">The text with the places.</param>
    /// <param name="inner">The text that fills its first place.</param>
    [Theory]
    [MemberData(nameof(TakenIn))]
    public void TextTakenIn_RepeatsNoWord(string outer, string inner)
    {
        foreach (var language in UiText.AllShipped)
        {
            Assert.All([outer, inner], text => Assert.True(language.Strings.ContainsKey(text), $"{language.Tag} has no entry for \"{text}\""));

            // Without the marks of Hebrew's direction, which would stand between the two and hide the repetition.
            string first = string.Format(CultureInfo.InvariantCulture, UiText.Piece(UiText.Translate(inner, language), language), @"C:\1.txt");
            string whole = string.Format(CultureInfo.InvariantCulture, UiText.Piece(UiText.Translate(outer, language), language), first, "2", string.Empty, string.Empty, string.Empty);
            Assert.False(WordTwice().IsMatch(whole), $"{language.Tag}: {whole}");
        }
    }

    /// <summary>How many Latin letters a character is as wide as, roughly.</summary>
    /// <param name="character">A character of a translation.</param>
    /// <returns>0 for a direction mark, which is not drawn; 2 for a Chinese character or its punctuation; else 1.</returns>
    private static int LettersWide(char character) =>
        char.GetUnicodeCategory(character) == UnicodeCategory.Format ? 0 : character >= '\u2E80' ? 2 : 1;

    /// <summary>A language's texts with the English each one translates.</summary>
    /// <param name="tag">The language.</param>
    /// <returns>
    /// Every row of its catalog; of a counted text each form, under the English text without the form's name. The search words of
    /// the group icons are among them: words in a list, which none of the rules here touches.
    /// </returns>
    private static IEnumerable<(string English, string Text)> Texts(string tag)
    {
        Assert.True(UiText.TryFind(tag, out var language));
        Assert.True(language.Strings.Count > 1000, $"{tag} has only {language.Strings.Count} texts: is the catalog still read?");
        return language.Strings.Select(row => (PluralForm().Replace(row.Key, string.Empty), row.Value));
    }

    /// <summary>An apostrophe that opens a quotation: one that does not stand behind a letter, as a Hebrew letter's or an English genitive's does.</summary>
    /// <returns>The expression.</returns>
    [GeneratedRegex(@"(?<!\p{L})'")]
    private static partial Regex QuotingApostrophe();

    /// <summary>Two Chinese characters with a space between them.</summary>
    /// <returns>The expression.</returns>
    [GeneratedRegex(@"[\u3400-\u9FFF] [\u3400-\u9FFF]")]
    private static partial Regex SpaceBetweenChinese();

    /// <summary>
    /// A space in a Chinese line where none belongs: behind a Chinese character or a full-width sign, before a Chinese character or
    /// an opening bracket. A space beside a Latin word or a figure is how the catalog writes, and no hole.
    /// </summary>
    /// <returns>The expression.</returns>
    [GeneratedRegex(@"[\u3400-\u9FFF。！？：；，）”…] [\u3400-\u9FFF（“]")]
    private static partial Regex HoleInChinese();

    /// <summary>
    /// The English of every text whose first value is a time in words ("just now", "5 Dec"), read from the code: a new one is
    /// looked at without anyone adding it to a list.
    /// </summary>
    /// <returns>The keys of the English catalog; at least the six there are.</returns>
    private static List<string> TextsWithATime()
    {
        var beginnings = TranslationCoverageTests.SourceFiles()
            .SelectMany(file => TextBeforeATime().Matches(CSharpSourceScanner.StripComments(File.ReadAllText(file))))
            .Select(match => match.Groups[1].Value)
            .Distinct()
            .ToList();
        Assert.True(beginnings.Count >= 6, $"Only {beginnings.Count} texts with a time were found: the search no longer matches the code.");
        return [.. beginnings.Select(beginning => Assert.Single(UiText.English.Strings.Keys, key => key.StartsWith(beginning + "{0}", StringComparison.Ordinal)))];
    }

    /// <summary>Two full stops in a row, also with an invisible direction mark between them; an ellipsis typed as dots is none.</summary>
    /// <returns>The expression.</returns>
    [GeneratedRegex(@"(?<!\.)\.\p{Cf}*\.(?!\.)")]
    private static partial Regex TwoFullStops();

    /// <summary>A text of the code whose first value is a time in words: what stands before the time, in group 1.</summary>
    /// <returns>The expression.</returns>
    [GeneratedRegex(@"UiText\.Format\(\$""([^""{]*)\{RelativeTimeFormatter\.Format\(")]
    private static partial Regex TextBeforeATime();

    /// <summary>
    /// The place of a whole sentence in an English text, its number in group 1: it begins the text or follows a sentence, and
    /// ends the text or a new sentence follows it.
    /// </summary>
    /// <returns>The expression.</returns>
    [GeneratedRegex(@"(?:^|(?<=[.!?] ))\{(\d)\}(?= [A-Z][a-z]|$)")]
    private static partial Regex SentencePlace();

    /// <summary>A Hebrew request to one man, at the start of a sentence or behind a comma or a colon.</summary>
    /// <returns>The expression.</returns>
    [GeneratedRegex(@"(?:^\u202B?|[.,:] )(?:נסה|לחץ|בחר|הקלד|גרור|פתח|סגור|הפעל|הוסף|העתק|התקן|הדבק|מחק|הורד|החזק|השאר|גלול|הגדל|כתוב|בדוק|הזן)(?=[ ,.:])")]
    private static partial Regex AsksOneMan();

    /// <summary>
    /// A word of two letters or more, and the same word again behind a space or a comma. Chinese shows no ends of its words: there
    /// it is any two characters that come again at once, with a space between them or none.
    /// </summary>
    /// <returns>The expression.</returns>
    [GeneratedRegex(@"(?<!\p{L})(\p{L}{2,})[\s,]+\1(?!\p{L})|([\u3400-\u9FFF]{2,})[\s，]*\2", RegexOptions.IgnoreCase)]
    private static partial Regex WordTwice();

    /// <summary>The name of a counted text's form at the end of its key ("#one").</summary>
    /// <returns>The expression.</returns>
    [GeneratedRegex("#(?:zero|one|two|few|many|other)$")]
    private static partial Regex PluralForm();
}
