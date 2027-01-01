using BetterClipboard.Core.Localization;

namespace BetterClipboard.Core.WhatsNew;

/// <summary>
/// The button at the lower left of the What's new window that turns it into English and back (CLAUDE.md §2.96). The owner's words of
/// 2026-12-31: "if you are not showing english version, have a button at bottom left with ENG with english flag which toggles and
/// turns into the lang and flag of the UI language of our app".
/// </summary>
/// <remarks>
/// <b>The window's own, for as long as it is open.</b> Nothing is stored: the next window begins in the interface's language again, and
/// no other window follows. Whoever wants English everywhere has Settings › Language for it.
/// </remarks>
public static class WhatsNewLanguage
{
    /// <summary>What the button says for English: the name the language line of the release notes has for it (<c>**ENG** / 简体中文</c>).</summary>
    public const string EnglishLabel = "ENG";

    /// <summary>The language a press of the button leads to, which is also the one whose name and flag it shows.</summary>
    /// <param name="shown">The language the window shows now.</param>
    /// <param name="ownLanguage">The interface's language.</param>
    /// <returns>
    /// English, or from English back to the interface's; <see langword="null"/> where the interface is in English, which needs no button.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="shown"/> or <paramref name="ownLanguage"/> is <see langword="null"/>.</exception>
    public static UiLanguage? Other(UiLanguage shown, UiLanguage ownLanguage)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(ownLanguage);
        return ReferenceEquals(ownLanguage, UiText.English) ? null
            : ReferenceEquals(shown, UiText.English) ? ownLanguage
            : UiText.English;
    }

    /// <summary>What the button says for a language: its own name for itself, which its reader finds whatever the rest of the window says.</summary>
    /// <param name="language">The language it leads to.</param>
    /// <returns><see cref="EnglishLabel"/>, or the language's name (<c>עברית</c>).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="language"/> is <see langword="null"/>.</exception>
    public static string Label(UiLanguage language)
    {
        ArgumentNullException.ThrowIfNull(language);
        return ReferenceEquals(language, UiText.English) ? EnglishLabel : language.Name;
    }
}
