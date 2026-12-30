using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Updates;

namespace BetterClipboard.Core.WhatsNew;

/// <summary>
/// The content of the What's new window (CLAUDE.md §2.96), embedded in this assembly: one file per version
/// (<c>WhatsNew/Content/{version}.json</c>: the words in English, the scenes, the pictures' sizes) and one per version and
/// language (<c>{version}.{language}.json</c>: English text to translation, as in the interface's catalogs).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why inside the program.</b> The Microsoft Store edition has no update dialog and makes no requests, so its users never
/// saw release notes in the app; and a window that opens after an update must not wait for GitHub.
/// </para>
/// <para>
/// <b>A text without a translation shows in English</b>, by itself, not the whole version: a translation that comes later
/// needs no other change. <c>WhatsNewContentTests</c> fail while one is missing, so a release has them all.
/// </para>
/// <para>
/// <b>Pictures</b> lie beside the program (<c>Assets/WhatsNew/{version}/{name}.png</c>), a whole set in English. Another
/// language brings a second file with only what differs from the English one, <c>{name}.{language}.over.png</c>
/// (<see cref="PictureOverlay"/>), about a sixth of a whole picture; one with transparent parts comes whole,
/// <c>{name}.{language}.png</c> (<see cref="PictureFiles"/>). Both are shown where the interface has that language, and every
/// other reader keeps the English picture. A version has all of its pictures in a language or none
/// (<see cref="SameInEveryLanguage"/> names those that need no second file), or a clip would change its language halfway.
/// </para>
/// <para>Reading is not cached: the window reads a version when it shows it, and gives everything back when it closes.</para>
/// </remarks>
public static class WhatsNewCatalog
{
    /// <summary>What the embedded files' names begin with.</summary>
    internal const string ResourcePrefix = "BetterClipboard.Core.WhatsNew.Content.";

    /// <summary>The host of a link that leads into Settings (<see cref="SettingsCard"/>).</summary>
    private const string SettingsHost = "settings";

    /// <summary>
    /// Strict on purpose: a misspelled member of a content file is an error the tests see, where a lenient reader would show a
    /// story without its picture.
    /// </summary>
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        AllowOutOfOrderMetadataProperties = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    /// <summary>
    /// The versions the window can show in a program of version <paramref name="current"/>, the newest first: read from the
    /// files' names alone, so every start may ask.
    /// </summary>
    /// <param name="current">
    /// The running version. A development build of 0.2.17 counts as 0.2.17; content of a version newer than the program (a
    /// branch that already holds the next one's) is left out.
    /// </param>
    /// <returns>The versions; empty when none fits.</returns>
    public static IReadOnlyList<SemanticVersion> Versions(SemanticVersion current)
    {
        var limit = new SemanticVersion(current.Major, current.Minor, current.Patch);
        return [.. AllVersions().Where(version => version <= limit)];
    }

    /// <summary>Every version there is content for, the newest first.</summary>
    /// <returns>The versions.</returns>
    internal static IReadOnlyList<SemanticVersion> AllVersions()
    {
        var versions = new List<SemanticVersion>();
        foreach (string name in Assembly.GetExecutingAssembly().GetManifestResourceNames())
        {
            // "0.2.17.json" is a version, "0.2.17.zh-Hans.json" a translation of it, which no version number is.
            if (name.StartsWith(ResourcePrefix, StringComparison.Ordinal)
                && name.EndsWith(".json", StringComparison.Ordinal)
                && SemanticVersion.TryParse(name[ResourcePrefix.Length..^".json".Length], out var version)
                && !version.IsPrerelease)
            {
                versions.Add(version);
            }
        }

        versions.Sort((a, b) => b.CompareTo(a));
        return versions;
    }

    /// <summary>Reads one version, its words in a language.</summary>
    /// <param name="version">One of <see cref="Versions"/>.</param>
    /// <param name="languageTag">The interface language's tag (<c>zh-Hans</c>); one without translations gives English.</param>
    /// <returns>
    /// The version's content, ready to draw: Hebrew embedded as the interface's own Hebrew is, and the keys of every shortcut glued
    /// together (<see cref="StoredText.KeepShortcutsTogether"/>), or a line would end between "Shift" and "+click".
    /// </returns>
    /// <exception cref="InvalidDataException">There is no such version, or its file is damaged or says something it must not.</exception>
    public static WhatsNewRelease Read(SemanticVersion version, string languageTag)
    {
        var file = ReadFile(version);
        var translations = ReadTranslations(version, languageTag);
        var language = UiText.TryFind(languageTag, out var found) ? found : UiText.English;
        string T(string english) => StoredText.KeepShortcutsTogether(
            translations.TryGetValue(english, out string? translated) && translated.Length > 0 ? UiText.Embed(translated, language) : english);

        return new WhatsNewRelease(
            version,
            file.Date,
            [
                .. file.Features.Select(feature => new WhatsNewFeature(
                    feature.Id,
                    T(feature.Title),
                    T(feature.Summary),
                    T(feature.Text),
                    feature.Action,
                    feature.Card,
                    [.. feature.Scenes.Select(name => Translate(Sized(file.Scenes[name], file.Pictures), languageTag, T))])),
            ],
            [.. file.Also.Select(note => new WhatsNewNote(T(note.Title), T(note.Text)))],
            [.. file.Fixes.Select(group => new WhatsNewFixGroup(T(group.Area), [.. group.Lines.Select(T)]))]);
    }

    /// <summary>
    /// Reads a version with the files of its pictures: everything the window needs to draw it. Touches the disk (the words and the
    /// first bytes of each picture), so the app calls it off the UI thread.
    /// </summary>
    /// <param name="version">One of <see cref="Versions"/>.</param>
    /// <param name="languageTag">The interface language's tag.</param>
    /// <param name="programFolder">The folder of the running program, where <see cref="PictureFiles"/> begin.</param>
    /// <returns>The version, ready to show. A picture whose file is missing is only counted: a damaged copy still shows its words.</returns>
    /// <exception cref="InvalidDataException">There is no such version, or its file is damaged or says something it must not.</exception>
    public static WhatsNewPage Load(SemanticVersion version, string languageTag, string programFolder)
    {
        var release = Read(version, languageTag);
        var sizes = PictureSizes(version);
        var pictures = WhatsNewPictureFiles.Find(version, sizes, languageTag, programFolder);
        return new WhatsNewPage(release, pictures, sizes.Count - pictures.Count);
    }

    /// <summary>
    /// The size of a version's pictures as their scenes count it: the app draws a picture file, whatever its own resolution,
    /// into this many units.
    /// </summary>
    /// <param name="version">One of <see cref="Versions"/>.</param>
    /// <returns>Width and height by the pictures' names.</returns>
    /// <exception cref="InvalidDataException">There is no such version, or its file is damaged.</exception>
    public static IReadOnlyDictionary<string, IReadOnlyList<double>> PictureSizes(SemanticVersion version) => ReadFile(version).Pictures;

    /// <summary>
    /// The pictures that look the same whatever language BetterClipboard speaks (the desk, a window of File Explorer, whose words
    /// are Windows'): one file serves every reader. Every other picture has a file in each language the version has pictures in.
    /// </summary>
    /// <param name="version">One of <see cref="Versions"/>.</param>
    /// <returns>Names among those of <see cref="PictureSizes"/>; empty for a version whose pictures are in English only.</returns>
    /// <exception cref="InvalidDataException">There is no such version, or its file is damaged.</exception>
    internal static IReadOnlyList<string> SameInEveryLanguage(SemanticVersion version) => ReadFile(version).SameInEveryLanguage;

    /// <summary>
    /// The folder of all pictures, below the program's own: one folder in it per version, named by the version's number. Nothing else belongs
    /// there, so an update may take away what it no longer ships (<c>PortableUpdateHelper</c>), and the installer knows the files by
    /// their place (<c>install.ps1</c>, <c>$OwnFilePattern</c>).
    /// </summary>
    public const string PicturesFolder = "Assets/WhatsNew";

    /// <summary>The files a whole picture may lie in, the reader's language first: the first that exists is shown.</summary>
    /// <param name="version">The version.</param>
    /// <param name="picture">The picture's name.</param>
    /// <param name="languageTag">The interface language's tag.</param>
    /// <returns>Paths below the program's folder, with forward slashes; the last one always exists in a complete copy.</returns>
    public static IReadOnlyList<string> PictureFiles(SemanticVersion version, string picture, string languageTag)
    {
        string file = $"{PicturesFolder}/{version}/{picture}";
        return languageTag is "" or "en" ? [file + ".png"] : [$"{file}.{languageTag}.png", file + ".png"];
    }

    /// <summary>
    /// The file with what a language changes in the English picture, to be laid over it (<see cref="WhatsNewPicture.Over"/>). Made for
    /// exactly one English picture: whoever takes that one anew makes the languages' files anew, which <c>WhatsNewContentTests</c>
    /// notice by the mark in each of them.
    /// </summary>
    /// <param name="version">The version.</param>
    /// <param name="picture">The picture's name.</param>
    /// <param name="languageTag">The interface language's tag.</param>
    /// <returns>The path below the program's folder, with forward slashes; there is no such file for English and for a picture that comes whole.</returns>
    public static string PictureOverlay(SemanticVersion version, string picture, string languageTag) =>
        $"{PicturesFolder}/{version}/{picture}.{languageTag}.over.png";

    /// <summary>
    /// The card of Settings a link in a story leads to: <c>https://settings/What%20cards%20show</c> is written like a web
    /// address, because the notes' Markdown knows no other kind, and never leaves the app.
    /// </summary>
    /// <param name="link">A link of a text.</param>
    /// <returns>The card's English title; <see langword="null"/> for a real web address.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="link"/> is <see langword="null"/>.</exception>
    public static string? SettingsCard(Uri link)
    {
        ArgumentNullException.ThrowIfNull(link);
        return string.Equals(link.Host, SettingsHost, StringComparison.OrdinalIgnoreCase)
            ? Uri.UnescapeDataString(link.AbsolutePath.TrimStart('/'))
            : null;
    }

    /// <summary>
    /// Every English text of a version that needs a translation, each once, in the order of the file. A group of fixes without an
    /// area (its version's notes had none) brings no text for it.
    /// </summary>
    /// <param name="version">The version.</param>
    /// <returns>The texts.</returns>
    /// <exception cref="InvalidDataException">There is no such version, or its file is damaged.</exception>
    internal static IReadOnlyList<string> Texts(SemanticVersion version)
    {
        var file = ReadFile(version);
        return
        [
            .. file.Features.SelectMany(feature => new[] { feature.Title, feature.Summary, feature.Text }.Concat(feature.Scenes.SelectMany(name => file.Scenes[name].Texts())))
                .Concat(file.Also.SelectMany(note => new[] { note.Title, note.Text }))
                .Concat(file.Fixes.SelectMany(group => group.Lines.Prepend(group.Area)))
                .Where(text => text.Length > 0)
                .Distinct(StringComparer.Ordinal),
        ];
    }

    /// <summary>A version's translations into a language, by the English text.</summary>
    /// <param name="version">The version.</param>
    /// <param name="languageTag">The language's tag.</param>
    /// <returns>The translations; empty for English and for a language this version has none in.</returns>
    /// <exception cref="InvalidDataException">The file is damaged.</exception>
    internal static IReadOnlyDictionary<string, string> ReadTranslations(SemanticVersion version, string languageTag)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"{ResourcePrefix}{version}.{languageTag}.json");
        if (stream is null)
        {
            return new Dictionary<string, string>();
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(stream, Options) ?? [];
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"The {languageTag} translations of What's new in {version} are damaged: {ex.Message}", ex);
        }
    }

    /// <summary>Reads and checks a version's file.</summary>
    /// <param name="version">The version.</param>
    /// <returns>The file.</returns>
    /// <exception cref="InvalidDataException">
    /// There is none, or it is damaged, or it names a scene it does not have or a picture without a size.
    /// </exception>
    private static ContentFile ReadFile(SemanticVersion version)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"{ResourcePrefix}{version}.json")
            ?? throw new InvalidDataException($"There is no What's new content for {version}.");
        ContentFile file;
        try
        {
            file = JsonSerializer.Deserialize<ContentFile>(stream, Options) ?? throw new InvalidDataException($"The What's new content of {version} is empty.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"The What's new content of {version} is damaged: {ex.Message}", ex);
        }

        // Checked here once, so that the window can take every scene and size for granted.
        foreach (var feature in file.Features)
        {
            if (feature.Scenes.Count == 0)
            {
                throw new InvalidDataException($"What's new in {version}: the feature {feature.Id} has no scene.");
            }

            if (feature.Scenes.FirstOrDefault(name => !file.Scenes.ContainsKey(name)) is { } scene)
            {
                throw new InvalidDataException($"What's new in {version}: the feature {feature.Id} names the scene {scene}, which is not there.");
            }
        }

        foreach (var (name, scene) in file.Scenes)
        {
            if (scene.PictureNames().FirstOrDefault(picture => !file.Pictures.TryGetValue(picture, out var size) || size.Count != 2) is { } picture)
            {
                throw new InvalidDataException($"What's new in {version}: the scene {name} draws the picture {picture}, which has no width and height.");
            }
        }

        return file;
    }

    /// <summary>Tells every layer of a clip how large its picture is (<see cref="SceneLayer.Size"/>); every other scene stays.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="pictures">The sizes of the version's pictures; every picture of the scene is there (<see cref="ReadFile"/>).</param>
    /// <returns>The scene with the sizes.</returns>
    private static PictureScene Sized(PictureScene scene, IReadOnlyDictionary<string, IReadOnlyList<double>> pictures) => scene is ClipScene clip
        ? clip with { Layers = [.. clip.Layers.Select(layer => layer with { Size = pictures[layer.Picture] })] }
        : scene;

    /// <summary>Puts a scene's words into the reader's language, and its pointer where that language's buttons are; everything else stays.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="languageTag">The reader's language.</param>
    /// <param name="translate">Gives the translation of an English text.</param>
    /// <returns>The scene to show.</returns>
    private static PictureScene Translate(PictureScene scene, string languageTag, Func<string, string> translate)
    {
        string Words(string english) => english.Length == 0 ? english : translate(english);
        var captioned = scene with { Caption = Words(scene.Caption) };
        return captioned switch
        {
            ClipScene clip => clip with
            {
                Captions = [.. clip.Captions.Select(caption => caption with { Text = Words(caption.Text) })],
                Pointer = clip.Pointer?.In(languageTag),
            },
            LooksScene looks => looks with { Looks = [.. looks.Looks.Select(look => look with { Name = Words(look.Name) })] },
            GridScene grid => grid with { Cells = [.. grid.Cells.Select(cell => cell with { Name = Words(cell.Name) })] },
            _ => captioned,
        };
    }

    /// <summary>A version's file as written.</summary>
    /// <param name="Date">The release's day, added when it is released.</param>
    /// <param name="Features">The features.</param>
    /// <param name="Fixes">The fixes.</param>
    /// <param name="Scenes">The scenes by name.</param>
    /// <param name="Pictures">The pictures' sizes in scene units, by name.</param>
    private sealed record ContentFile(
        IReadOnlyList<ContentFeature> Features,
        IReadOnlyList<WhatsNewFixGroup> Fixes,
        IReadOnlyDictionary<string, PictureScene> Scenes,
        IReadOnlyDictionary<string, IReadOnlyList<double>> Pictures,
        DateOnly? Date = null)
    {
        /// <summary>The smaller news; a version may have none.</summary>
        public IReadOnlyList<WhatsNewNote> Also { get; init; } = [];

        /// <summary>See <see cref="WhatsNewCatalog.SameInEveryLanguage"/>; read by the picture tool and the tests, never by the window.</summary>
        public IReadOnlyList<string> SameInEveryLanguage { get; init; } = [];
    }

    /// <summary>A feature as written: its scenes by name.</summary>
    /// <param name="Id">Its name.</param>
    /// <param name="Title">See <see cref="WhatsNewFeature.Title"/>.</param>
    /// <param name="Summary">See <see cref="WhatsNewFeature.Summary"/>.</param>
    /// <param name="Text">See <see cref="WhatsNewFeature.Text"/>.</param>
    /// <param name="Scenes">The names of its scenes.</param>
    /// <param name="Action">What its button does.</param>
    /// <param name="Card">The card of Settings.</param>
    private sealed record ContentFeature(
        string Id,
        string Title,
        string Summary,
        string Text,
        IReadOnlyList<string> Scenes,
        WhatsNewAction Action = WhatsNewAction.None,
        string? Card = null);
}
