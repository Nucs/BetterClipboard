using System.Runtime.InteropServices;

namespace BetterClipboard.Windows.Interop;

/// <summary>
/// Declarations for the fonts installed in Windows (CLAUDE.md §2.79): DirectWrite's factory, the vtable slots
/// <see cref="Shell.InstalledFonts"/> calls through function pointers, the user's locale for the names it shows, and the
/// broadcast <see cref="Shell.FontChangeWatcher"/> listens for.
/// </summary>
/// <remarks>
/// The slots are positions in the interfaces' vtables as dwrite.h and dwrite_1.h of the Windows SDK 10.0.26100 declare them
/// (IUnknown's three methods come first in each, so an interface's own methods start at 3). A slot off by one calls another
/// method with the wrong arguments: the prototype that checked them listed this PC's 233 families with the right names,
/// monospace and symbol fonts (session 7deffe32's scratchpad, <c>fontprobe/</c>), and <c>InstalledFontsTests</c> keeps them.
/// </remarks>
internal static partial class NativeMethods
{
    /// <summary>
    /// <c>WM_FONTCHANGE</c>: sent to every top-level window after fonts were added to or removed from Windows (an install
    /// from Settings or File Explorer, a program's <c>AddFontResource</c> followed by the broadcast). Message-only windows do
    /// not get it: broadcasts skip them.
    /// </summary>
    internal const uint WM_FONTCHANGE = 0x001D;

    /// <summary>
    /// <c>DWRITE_FACTORY_TYPE_ISOLATED</c>: a factory whose caches go with it when it is released (measured on this PC: a
    /// shared factory left 1.6 MB of private memory behind after its release, an isolated one 0.8–1.0 MB).
    /// </summary>
    internal const int DWRITE_FACTORY_TYPE_ISOLATED = 1;

    /// <summary><c>LOCALE_NAME_MAX_LENGTH</c>: the longest locale name, its terminator included.</summary>
    internal const int LOCALE_NAME_MAX_LENGTH = 85;

    /// <summary><c>DWRITE_FONT_WEIGHT_NORMAL</c>: the regular face's weight, asked for to judge a family by its regular face.</summary>
    internal const int DWRITE_FONT_WEIGHT_NORMAL = 400;

    /// <summary><c>DWRITE_FONT_STRETCH_NORMAL</c>.</summary>
    internal const int DWRITE_FONT_STRETCH_NORMAL = 5;

    /// <summary><c>DWRITE_FONT_STYLE_NORMAL</c>.</summary>
    internal const int DWRITE_FONT_STYLE_NORMAL = 0;

    /// <summary><c>IDWriteFactory::GetSystemFontCollection(IDWriteFontCollection**, BOOL checkForUpdates)</c>.</summary>
    internal const int DWriteFactoryGetSystemFontCollectionSlot = 3;

    /// <summary><c>IDWriteFontCollection::GetFontFamilyCount()</c>, returning a <c>UINT32</c>.</summary>
    internal const int DWriteFontCollectionGetFontFamilyCountSlot = 3;

    /// <summary><c>IDWriteFontCollection::GetFontFamily(UINT32, IDWriteFontFamily**)</c>.</summary>
    internal const int DWriteFontCollectionGetFontFamilySlot = 4;

    /// <summary><c>IDWriteFontFamily::GetFamilyNames(IDWriteLocalizedStrings**)</c> (after <c>IDWriteFontList</c>'s three).</summary>
    internal const int DWriteFontFamilyGetFamilyNamesSlot = 6;

    /// <summary><c>IDWriteFontFamily::GetFirstMatchingFont(weight, stretch, style, IDWriteFont**)</c>.</summary>
    internal const int DWriteFontFamilyGetFirstMatchingFontSlot = 7;

    /// <summary><c>IDWriteFont::IsSymbolFont()</c>, returning a <c>BOOL</c>.</summary>
    internal const int DWriteFontIsSymbolFontSlot = 7;

    /// <summary><c>IDWriteFont1::IsMonospacedFont()</c>, returning a <c>BOOL</c> (after <c>IDWriteFont</c>'s fourteen and three of its own).</summary>
    internal const int DWriteFont1IsMonospacedFontSlot = 17;

    /// <summary><c>IDWriteLocalizedStrings::GetCount()</c>, returning a <c>UINT32</c>.</summary>
    internal const int DWriteLocalizedStringsGetCountSlot = 3;

    /// <summary><c>IDWriteLocalizedStrings::FindLocaleName(WCHAR const*, UINT32* index, BOOL* exists)</c>.</summary>
    internal const int DWriteLocalizedStringsFindLocaleNameSlot = 4;

    /// <summary><c>IDWriteLocalizedStrings::GetStringLength(UINT32, UINT32*)</c>: a name's length without its terminator.</summary>
    internal const int DWriteLocalizedStringsGetStringLengthSlot = 7;

    /// <summary><c>IDWriteLocalizedStrings::GetString(UINT32, WCHAR*, UINT32 size)</c>: a name, terminated.</summary>
    internal const int DWriteLocalizedStringsGetStringSlot = 8;

    /// <summary><c>IID_IDWriteFactory</c>.</summary>
    internal static readonly Guid IID_IDWriteFactory = new("b859ee5a-d838-4b5b-a2e8-1adc7d93db48");

    /// <summary><c>IID_IDWriteFont1</c> (Windows 8 and later): the face that says whether it is monospaced.</summary>
    internal static readonly Guid IID_IDWriteFont1 = new("acd16696-8c14-4f5d-877e-fe3fc1d32738");

    /// <summary>Creates a DirectWrite factory (<c>DWriteCreateFactory</c>); needs no COM initialization.</summary>
    /// <param name="factoryType">Shared (0) or <see cref="DWRITE_FACTORY_TYPE_ISOLATED"/>.</param>
    /// <param name="iid">The interface asked for (<see cref="IID_IDWriteFactory"/>).</param>
    /// <param name="factory">Receives the factory, released by the caller.</param>
    /// <returns>An <c>HRESULT</c>: negative on failure.</returns>
    [LibraryImport("dwrite.dll")]
    internal static partial int DWriteCreateFactory(int factoryType, in Guid iid, out nint factory);

    /// <summary>The user's locale name ("en-US", "he-IL"), from Windows' region settings.</summary>
    /// <param name="lpLocaleName">Receives the name, terminated.</param>
    /// <param name="cchLocaleName">The buffer's length in characters (<see cref="LOCALE_NAME_MAX_LENGTH"/>).</param>
    /// <returns>The name's length with its terminator, or 0 on failure.</returns>
    [LibraryImport("kernel32.dll")]
    internal static unsafe partial int GetUserDefaultLocaleName(char* lpLocaleName, int cchLocaleName);
}
