using System.Globalization;
using BetterClipboard.Core.Presentation;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Shell;

/// <summary>
/// The font families Windows had at one moment (<see cref="InstalledFonts.Read"/>): the list Settings offers for copied text,
/// and which names it knows. Immutable, so any thread may ask it; holds no DirectWrite object.
/// </summary>
public sealed class InstalledFontSnapshot
{
    /// <summary>Every name of every family, in every language the font names itself in (DirectWrite finds a family by any of them).</summary>
    private readonly HashSet<string> names;

    /// <summary>Creates a snapshot.</summary>
    /// <param name="families">The families, in the order Settings lists them.</param>
    /// <param name="names">Every name of every family (compared ignoring case, as DirectWrite does).</param>
    internal InstalledFontSnapshot(IReadOnlyList<InstalledFont> families, IEnumerable<string> names)
    {
        Families = families;
        this.names = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The families, sorted by their shown names in the interface's culture, each once.</summary>
    public IReadOnlyList<InstalledFont> Families { get; }

    /// <summary>
    /// Whether Windows has a family by this name, in any of its languages and any letter case (as DirectWrite's own lookup,
    /// which XAML and RichEdit use, would find it).
    /// </summary>
    /// <param name="family">The name (<see langword="null"/> answers <see langword="false"/>).</param>
    /// <returns>Whether the family is installed.</returns>
    public bool Contains(string? family) => family is not null && names.Contains(family.Trim());

    /// <summary>
    /// Every name of every family, as a copy: what the app keeps of its first read, to tell the fonts it can draw from those
    /// Windows installed since (WinUI reads Windows' fonts once per process, CLAUDE.md §2.79). A few hundred strings.
    /// </summary>
    public IReadOnlyCollection<string> Names => [.. names];

    /// <summary>
    /// Whether another snapshot lists the same families, alike in every name and flag: a read that found nothing new changes
    /// nothing on screen (Settings keeps its lists, and an open list stays open).
    /// </summary>
    /// <param name="other">The other snapshot (<see langword="null"/> answers <see langword="false"/>).</param>
    /// <returns>Whether the lists are the same.</returns>
    public bool HasSameFamilies(InstalledFontSnapshot? other) => other is not null && Families.SequenceEqual(other.Families);
}

/// <summary>
/// Reads the font families installed in Windows through DirectWrite (CLAUDE.md §2.79): for Settings › Panel › Text font's
/// list, and to tell whether a picked font is still there (<see cref="TextFonts.Resolve"/>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why DirectWrite.</b> XAML and RichEdit find fonts through DirectWrite's system collection, so its families are exactly
/// the names that draw: "Segoe UI Semibold" is a weight of "Segoe UI" there, not a family of its own as GDI lists it, and a
/// font with a Chinese name is found by its Chinese and its English name alike. WinRT has no font list; Win2D and WPF would
/// be new dependencies for one list. The calls go through the interfaces' vtables (the slots in
/// <see cref="Interop.NativeMethods"/>), as <see cref="Input.AccessibleCaret"/> calls <c>IAccessible</c>.
/// </para>
/// <para>
/// <b>Cost.</b> About 170 ms for this PC's 233 families, most of it DirectWrite building its collection, so it runs on the
/// thread pool, never on the UI thread. Each read makes an isolated factory and releases everything before it returns: the
/// snapshot is plain managed data (a few kilobytes), and the process keeps no font collection of its own.
/// </para>
/// </remarks>
public static class InstalledFonts
{
    /// <summary>The English (United States) locale, whose name the settings keep.</summary>
    private const string EnglishLocale = "en-us";

    /// <summary>
    /// Reads the installed font families. Thread-safe; call it off the UI thread. Asks DirectWrite to check for fonts added or
    /// removed since it last looked, so a read after Windows' font-change broadcast sees the change.
    /// </summary>
    /// <returns>The snapshot.</returns>
    /// <exception cref="InvalidOperationException">DirectWrite could not create its factory or the system's font collection (its HRESULT in the message).</exception>
    public static unsafe InstalledFontSnapshot Read()
    {
        int hr = DWriteCreateFactory(DWRITE_FACTORY_TYPE_ISOLATED, in IID_IDWriteFactory, out nint factory);
        if (hr < 0 || factory == 0)
        {
            throw new InvalidOperationException($"DirectWrite's factory could not be created (0x{hr:X8}).");
        }

        nint collection = 0;
        try
        {
            // TRUE: checks for fonts added or removed since the last look, so a read after WM_FONTCHANGE is current.
            hr = ((delegate* unmanaged[Stdcall]<nint, nint*, int, int>)Slot(factory, DWriteFactoryGetSystemFontCollectionSlot))(factory, &collection, 1);
            if (hr < 0 || collection == 0)
            {
                throw new InvalidOperationException($"DirectWrite's system font collection could not be read (0x{hr:X8}).");
            }

            uint count = ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(collection, DWriteFontCollectionGetFontFamilyCountSlot))(collection);
            string userLocale = UserLocale();
            var families = new List<InstalledFont>((int)Math.Min(count, 4096));
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (uint i = 0; i < count; i++)
            {
                // A family that cannot be read is left out: the list shows what draws, never a guess.
                if (ReadFamily(collection, i, userLocale, names) is { } family && seen.Add(family.Name))
                {
                    families.Add(family);
                }
            }

            families.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, CultureInfo.CurrentCulture, CompareOptions.IgnoreCase));
            return new InstalledFontSnapshot(families, names);
        }
        finally
        {
            Release(collection);
            Release(factory);
        }
    }

    /// <summary>
    /// The default font without asking DirectWrite (<see cref="TextFonts.DefaultFamily"/> by the font files): Cascadia Mono
    /// when its file is in Windows' fonts folder or the user's, else Consolas. What the panel draws in from its start until
    /// the first <see cref="Read"/> answered (the check the text viewer used from 2026-11-13 to 2026-12-05).
    /// </summary>
    /// <returns>The family name.</returns>
    public static string DefaultFamilyFromFontFiles()
    {
        var fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        var userFonts = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts");
        return File.Exists(Path.Combine(fonts, "CascadiaMono.ttf")) || File.Exists(Path.Combine(userFonts, "CascadiaMono.ttf"))
            ? TextFonts.PreferredDefault
            : TextFonts.FallbackDefault;
    }

    /// <summary>
    /// One family: its names (every one added to <paramref name="allNames"/>), and whether its regular face is monospaced and
    /// a symbol font.
    /// </summary>
    /// <param name="collection">The system's font collection.</param>
    /// <param name="index">The family's index in it.</param>
    /// <param name="userLocale">The user's locale, for the shown name.</param>
    /// <param name="allNames">Receives every name of the family.</param>
    /// <returns>The family, or <see langword="null"/> when DirectWrite could not give it or its names.</returns>
    private static unsafe InstalledFont? ReadFamily(nint collection, uint index, string userLocale, List<string> allNames)
    {
        nint family;
        if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(collection, DWriteFontCollectionGetFontFamilySlot))(collection, index, &family) < 0 || family == 0)
        {
            return null;
        }

        try
        {
            nint strings;
            if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(family, DWriteFontFamilyGetFamilyNamesSlot))(family, &strings) < 0 || strings == 0)
            {
                return null;
            }

            string name, display;
            try
            {
                uint count = ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(strings, DWriteLocalizedStringsGetCountSlot))(strings);
                for (uint i = 0; i < count; i++)
                {
                    if (StringAt(strings, i) is { Length: > 0 } each)
                    {
                        allNames.Add(each);
                    }
                }

                name = StringAt(strings, FindLocale(strings, EnglishLocale) ?? 0) ?? string.Empty;
                display = StringAt(strings, FindLocale(strings, userLocale) ?? FindLocale(strings, EnglishLocale) ?? 0) ?? name;
            }
            finally
            {
                Release(strings);
            }

            // A name the settings could not keep (a comma, a control character) could never be drawn by name either.
            if (TextFonts.NormalizeName(name) is not { } kept)
            {
                return null;
            }

            var (monospaced, symbol) = RegularFace(family);
            return new InstalledFont(kept, TextFonts.NormalizeName(display) ?? kept, monospaced, symbol);
        }
        finally
        {
            Release(family);
        }
    }

    /// <summary>Whether a family's regular face is monospaced and a symbol font; both <see langword="false"/> when it cannot be asked.</summary>
    /// <param name="family">The family.</param>
    /// <returns>The two answers.</returns>
    private static unsafe (bool Monospaced, bool Symbol) RegularFace(nint family)
    {
        nint font;
        if (((delegate* unmanaged[Stdcall]<nint, int, int, int, nint*, int>)Slot(family, DWriteFontFamilyGetFirstMatchingFontSlot))(
                family, DWRITE_FONT_WEIGHT_NORMAL, DWRITE_FONT_STRETCH_NORMAL, DWRITE_FONT_STYLE_NORMAL, &font) < 0 || font == 0)
        {
            return (false, false);
        }

        try
        {
            bool symbol = ((delegate* unmanaged[Stdcall]<nint, int>)Slot(font, DWriteFontIsSymbolFontSlot))(font) != 0;
            bool monospaced = false;
            nint font1;
            Guid iid = IID_IDWriteFont1;
            if (((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(font, IUnknownQueryInterfaceSlot))(font, &iid, &font1) >= 0 && font1 != 0)
            {
                try
                {
                    monospaced = ((delegate* unmanaged[Stdcall]<nint, int>)Slot(font1, DWriteFont1IsMonospacedFontSlot))(font1) != 0;
                }
                finally
                {
                    Release(font1);
                }
            }

            return (monospaced, symbol);
        }
        finally
        {
            Release(font);
        }
    }

    /// <summary>The index of a locale's name in a font's names, or <see langword="null"/> when it has none in that locale.</summary>
    /// <param name="strings">The names (<c>IDWriteLocalizedStrings</c>).</param>
    /// <param name="locale">The locale ("en-us"; DirectWrite compares ignoring case).</param>
    /// <returns>The index, or <see langword="null"/>.</returns>
    private static unsafe uint? FindLocale(nint strings, string locale)
    {
        uint index = 0;
        int exists = 0;
        fixed (char* name = locale)
        {
            if (((delegate* unmanaged[Stdcall]<nint, char*, uint*, int*, int>)Slot(strings, DWriteLocalizedStringsFindLocaleNameSlot))(strings, name, &index, &exists) < 0)
            {
                return null;
            }
        }

        return exists != 0 ? index : null;
    }

    /// <summary>One of a font's names.</summary>
    /// <param name="strings">The names (<c>IDWriteLocalizedStrings</c>).</param>
    /// <param name="index">Which name.</param>
    /// <returns>The name, or <see langword="null"/> when DirectWrite could not give it.</returns>
    private static unsafe string? StringAt(nint strings, uint index)
    {
        uint length;
        if (((delegate* unmanaged[Stdcall]<nint, uint, uint*, int>)Slot(strings, DWriteLocalizedStringsGetStringLengthSlot))(strings, index, &length) < 0 ||
            length > TextFonts.MaxNameLength * 10)
        {
            return null;
        }

        // The terminator needs its place: GetString fails with a buffer of only the name's length.
        var buffer = new char[length + 1];
        fixed (char* chars = buffer)
        {
            if (((delegate* unmanaged[Stdcall]<nint, uint, char*, uint, int>)Slot(strings, DWriteLocalizedStringsGetStringSlot))(strings, index, chars, length + 1) < 0)
            {
                return null;
            }
        }

        return new string(buffer, 0, (int)length);
    }

    /// <summary>The user's locale name ("en-US"), for the names shown; English when Windows does not answer.</summary>
    /// <returns>The locale name.</returns>
    private static unsafe string UserLocale()
    {
        char* buffer = stackalloc char[LOCALE_NAME_MAX_LENGTH];
        int length = GetUserDefaultLocaleName(buffer, LOCALE_NAME_MAX_LENGTH);
        return length > 1 ? new string(buffer, 0, length - 1) : EnglishLocale;
    }

    /// <summary>A method of a COM object's vtable.</summary>
    /// <param name="instance">The object.</param>
    /// <param name="slot">The method's slot.</param>
    /// <returns>The method's address.</returns>
    private static unsafe nint Slot(nint instance, int slot) => (*(nint**)instance)[slot];

    /// <summary>Releases a COM object (<c>IUnknown::Release</c>); nothing for 0.</summary>
    /// <param name="instance">The object, or 0.</param>
    private static unsafe void Release(nint instance)
    {
        if (instance != 0)
        {
            ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(instance, IUnknownReleaseSlot))(instance);
        }
    }
}
