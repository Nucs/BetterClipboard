using System.Text;
using System.Text.RegularExpressions;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Storage;

namespace BetterClipboard.Core.Settings;

/// <summary>
/// A copy of the interface language alone, in a small file beside <c>settings.json</c>
/// (<see cref="AppPaths.InterfaceLanguagePath"/>): what a start speaks that cannot read its settings (CLAUDE.md §2.88).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> While another program holds <c>settings.json</c>, the tray icon and a notification say so, and after five
/// minutes BetterClipboard runs on the defaults. The chosen language is in that very file, so all of it came in Windows'
/// language, whatever the user had chosen, and BetterClipboard restarted once more when the file was free.
/// </para>
/// <para>
/// <b>Only a copy.</b> <c>settings.json</c> decides whenever it can be read; the copy follows it at every start and at every
/// change. A copy that is missing, held or no language tag costs one start in Windows' language, as before there was one.
/// </para>
/// </remarks>
public static partial class InterfaceLanguageCopy
{
    /// <summary>
    /// The most characters read: a line break and the longest language tag the settings can name. More is no copy of ours, and
    /// is not read into memory to find that out.
    /// </summary>
    private const int MaxLength = 40;

    /// <summary>
    /// The language as it was last kept: a catalog's tag or <c>system</c>
    /// (<see cref="Localization.UiText.SystemSelection"/>), as <see cref="AppSettings.InterfaceLanguage"/> holds it.
    /// </summary>
    /// <remarks>
    /// Never throws for the file, and never waits for it: whoever asks has just been kept from another one, and has Windows'
    /// language to fall back on. A tag this version has no catalog for is given back all the same;
    /// <see cref="Localization.UiText.Resolve"/> then takes Windows' language, as for the settings.
    /// </remarks>
    /// <param name="path"><see cref="AppPaths.InterfaceLanguagePath"/>.</param>
    /// <returns>The selection, or <see langword="null"/> when there is no copy that can be read now.</returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is null or blank.</exception>
    public static string? Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            Span<char> buffer = stackalloc char[MaxLength + 1];
            int length = reader.ReadBlock(buffer);
            string text = new string(buffer[..length]).Trim();
            return length <= MaxLength && Tag().IsMatch(text) ? text : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Brings the copy in line with the settings; writes nothing when it is already.</summary>
    /// <remarks>
    /// Waits for the drive when it writes (a few milliseconds), so not for the window thread. Never throws for the file: a
    /// copy that could not be written is an older one, and the next start or change tries again.
    /// </remarks>
    /// <param name="path"><see cref="AppPaths.InterfaceLanguagePath"/>; its folder exists while the app runs.</param>
    /// <param name="selection"><see cref="AppSettings.InterfaceLanguage"/> of settings that were read, never of the defaults
    /// that stand in for them (<see cref="SettingsStore.HasUnreadFile"/>).</param>
    /// <exception cref="ArgumentException">An argument is null or blank.</exception>
    public static void Keep(string path, string selection)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(selection);
        if (Read(path) == selection)
        {
            return;
        }

        try
        {
            AtomicFile.WriteAllText(path, selection);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not worth a warning: only a start that cannot read its settings would miss it.
            AppLog.Info($"The copy of the interface language could not be written ({ex.GetType().Name}); the next start tries again.");
        }
    }

    /// <summary>A language tag as catalogs are named (<c>he</c>, <c>zh-Hans</c>), or <c>system</c>.</summary>
    /// <returns>The compiled pattern.</returns>
    [GeneratedRegex(@"^[A-Za-z]{2,8}(-[A-Za-z0-9]{1,8})*\z", RegexOptions.CultureInvariant)]
    private static partial Regex Tag();
}
