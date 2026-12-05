using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Tests for <see cref="GroupIconSearch"/>, the group icon picker's search box (CLAUDE.md §2.81): names before search
/// words, the shorter name first, typos forgiven, short searches only at a word's start (but not in Chinese), the interface
/// language and English together, the wrong keyboard layout, and every icon found first by its own name in every language.
/// </summary>
public sealed class GroupIconSearchTests
{
    /// <summary>A blank search, or one of invisible characters only, lists every icon in picker order.</summary>
    /// <param name="search">The search.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\u200B")]
    public void Blank_ListsEveryIcon(string? search) =>
        Assert.Equal(GroupIconCatalog.All, GroupIconSearch.Find(search));

    /// <summary>
    /// An icon's own name lists it first, also when another name holds the same word ("video": Video before Video calls) or
    /// starts with it ("book": Books before Address book), and above the icons whose search words hold it ("office": Office
    /// before Work, which comes first in the picker and lists "office" among its words).
    /// </summary>
    /// <param name="search">The search.</param>
    /// <param name="first">The icon expected first.</param>
    [Theory]
    [InlineData("coffee", "Coffee")]
    [InlineData("Terminal", "Terminal")]
    [InlineData("video", "Video")]
    [InlineData("video calls", "Video calls")]
    [InlineData("book", "Books")]
    [InlineData("pin", "Pin")]
    [InlineData("star", "Star")]
    [InlineData("pdf", "PDFs")]
    [InlineData("tv", "TV")]
    [InlineData("office", "Office")]
    public void Name_ComesFirst(string search, string first) =>
        Assert.Equal(first, GroupIconSearch.Find(search)[0].Name);

    /// <summary>"star" also lists the icons whose search words hold it, after the one named so.</summary>
    [Fact]
    public void SearchWords_FollowTheName()
    {
        var found = GroupIconSearch.Find("star").Select(icon => icon.Name).ToList();
        Assert.Equal("Star", found[0]);
        Assert.Contains("Favorites", found);
    }

    /// <summary>
    /// A word only the search words hold finds the icon: what people would type besides its name. "business" finds Work,
    /// whose search words hold it as a whole phrase, before Contacts, whose "business card" holds it in a longer one.
    /// </summary>
    /// <param name="search">The search.</param>
    /// <param name="first">The icon expected first.</param>
    [Theory]
    [InlineData("cafe", "Coffee")]
    [InlineData("mug", "Coffee")]
    [InlineData("bin", "Trash")]
    [InlineData("powershell", "Terminal")]
    [InlineData("wifi", "Wi-Fi")]
    [InlineData("gold star", "Favorites")]
    [InlineData("paste", "Clips")]
    [InlineData("business", "Work")]
    public void SearchWords_FindIcons(string search, string first) =>
        Assert.Equal(first, GroupIconSearch.Find(search)[0].Name);

    /// <summary>A word several icons hold lists them all, in picker order among equals.</summary>
    [Fact]
    public void SharedWords_ListEveryIcon()
    {
        var found = GroupIconSearch.Find("money").Select(icon => icon.Name).ToList();
        Assert.Equal(["Payments", "Bank", "Vault"], found.Where(name => name is "Payments" or "Bank" or "Vault"));
    }

    /// <summary>Typos are forgiven (one from five letters, two from eight), the first letter fixed.</summary>
    /// <param name="search">The misspelled search.</param>
    /// <param name="first">The icon expected first.</param>
    [Theory]
    [InlineData("termnal", "Terminal")]
    [InlineData("calender", "Calendar")]
    [InlineData("cofee", "Coffee")]
    [InlineData("screem", "Screen")]
    public void Typos_AreForgiven(string search, string first) =>
        Assert.Equal(first, GroupIconSearch.Find(search)[0].Name);

    /// <summary>
    /// A search of one or two letters matches only at a word's start: "c" finds Coffee (and every name or word starting
    /// with c) but not Music, whose c is inside the word.
    /// </summary>
    [Fact]
    public void ShortSearch_MatchesWordStartsOnly()
    {
        var found = GroupIconSearch.Find("c").Select(icon => icon.Name).ToList();
        Assert.Contains("Coffee", found);
        Assert.Contains("Code", found);
        Assert.DoesNotContain("Music", found);
        Assert.True(GroupIconSearch.IsShort(["c"]));
        Assert.True(GroupIconSearch.IsShort(["tv"]));
        Assert.False(GroupIconSearch.IsShort(["pdf"]));
        Assert.False(GroupIconSearch.IsShort(["a", "bc"]));
    }

    /// <summary>
    /// Chinese has no spaces between words, so one character is no short search there: "车" (vehicle) finds 汽车 (Car),
    /// 火车 (Trains) and 停车 (Parking), inside their names.
    /// </summary>
    [Fact]
    public void Chinese_SingleCharacter_MatchesInsideNames()
    {
        Assert.False(GroupIconSearch.IsShort(["车"]));
        Assert.True(GroupIconSearch.IsCjk('车'));
        Assert.True(GroupIconSearch.IsCjk('가'));
        Assert.False(GroupIconSearch.IsCjk('a'));
        Assert.False(GroupIconSearch.IsCjk('א'));

        var found = GroupIconSearch.Find("车", In("zh-Hans")).Select(icon => icon.Name).ToList();
        Assert.Contains("Car", found);
        Assert.Contains("Trains", found);
        Assert.Contains("Parking", found);
    }

    /// <summary>
    /// In another interface language the icon is found by its translated name and words, and by the English ones too: an
    /// English name ranks as a name ("video": Video before Video calls), an English word only the English list holds
    /// ("mug") still finds the icon.
    /// </summary>
    /// <param name="language">The interface language.</param>
    /// <param name="search">The search.</param>
    /// <param name="first">The icon expected first.</param>
    [Theory]
    [InlineData("ru", "кофе", "Coffee")]
    [InlineData("zh-Hans", "咖啡", "Coffee")]
    [InlineData("he", "קפה", "Coffee")]
    [InlineData("es", "basura", "Trash")]
    [InlineData("es", "cafe", "Coffee")]
    [InlineData("ru", "coffee", "Coffee")]
    [InlineData("he", "trash", "Trash")]
    [InlineData("ru", "video", "Video")]
    [InlineData("ru", "mug", "Coffee")]
    public void OtherLanguages_FindByTranslationAndEnglish(string language, string search, string first) =>
        Assert.Equal(first, GroupIconSearch.Find(search, In(language))[0].Name);

    /// <summary>
    /// The search as typed in another keyboard layout counts: "rjat" typed on a Russian keyboard's keys is "кофе".
    /// </summary>
    [Fact]
    public void WrongLayout_FindsTheIcon()
    {
        Assert.Empty(GroupIconSearch.Find("rjat", In("ru")));
        Assert.Equal("Coffee", GroupIconSearch.Find("rjat", In("ru"), ["кофе"])[0].Name);
    }

    /// <summary>A search nothing holds lists nothing.</summary>
    [Fact]
    public void NoMatch_ListsNothing() => Assert.Empty(GroupIconSearch.Find("zzqxw"));

    /// <summary>
    /// Every icon's own name, in every offered language, lists that icon first: names are unique, and a longer name that
    /// holds a shorter one never ranks above it.
    /// </summary>
    [Fact]
    public void EveryIcon_IsFoundFirstByItsName_InEveryLanguage()
    {
        foreach (var language in UiText.Languages)
        {
            string Translate(string text) => UiText.Translate(text, language);
            foreach (var icon in GroupIconCatalog.All)
            {
                string name = Translate(icon.Name);
                var first = GroupIconSearch.Find(name, Translate)[0];
                Assert.True(first == icon, $"{language.Tag}: searching '{name}' lists {first.Name} before {icon.Name}");
            }
        }
    }

    /// <summary>
    /// Every language but English has its own search words for every icon (never the English list as a fallback), a list
    /// of words separated by commas, none empty.
    /// </summary>
    [Fact]
    public void EveryLanguage_HasItsOwnSearchWords()
    {
        foreach (var language in UiText.Languages.Where(language => language.Tag != "en"))
        {
            foreach (var icon in GroupIconCatalog.All)
            {
                string words = UiText.Translate(icon.Keywords, language);
                Assert.True(words != icon.Keywords, $"{language.Tag}: {icon.Name} has no search words of its own");
                Assert.All(words.Split(','), word => Assert.False(string.IsNullOrWhiteSpace(word), $"{language.Tag}: {icon.Name}"));
            }
        }
    }

    /// <summary>A language's translation function.</summary>
    /// <param name="tag">A shipped language's tag.</param>
    /// <returns>What <see cref="GroupIconSearch.Find"/> takes as <c>translate</c>.</returns>
    private static Func<string, string> In(string tag)
    {
        Assert.True(UiText.TryFind(tag, out var language), tag);
        return text => UiText.Translate(text, language);
    }
}
