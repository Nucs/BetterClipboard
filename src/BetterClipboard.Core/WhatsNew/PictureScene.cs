using System.Text.Json.Serialization;

namespace BetterClipboard.Core.WhatsNew;

/// <summary>
/// One picture or clip of the What's new window (CLAUDE.md §2.96), described as data: which pictures it is made of, what
/// moves, and for how long. The app draws it for a moment in time (<see cref="SceneMotion"/>), so a clip is a few sharp
/// pictures and some numbers, not a recording: small, crisp at every scale, and the same clip serves a tile and the large
/// picture beside a story.
/// </summary>
/// <remarks>
/// <para>
/// Scenes live in the content files (<c>WhatsNew/Content/{version}.json</c>), so a release brings its own without code.
/// All lengths are in milliseconds, all places in the scene's own pixels: the size the app has on a screen at 100 %.
/// </para>
/// <para><b>Footgun:</b> a <c>kind</c> renamed here breaks every content file that uses it; <c>WhatsNewContentTests</c> read them all.</para>
/// </remarks>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(ClipScene), "clip")]
[JsonDerivedType(typeof(LooksScene), "looks")]
[JsonDerivedType(typeof(WindowScene), "window")]
[JsonDerivedType(typeof(GridScene), "grid")]
[JsonDerivedType(typeof(SignScene), "sign")]
public abstract record PictureScene
{
    /// <summary>
    /// The line under the picture, in English as a key of the version's translations; empty for none. Also what a screen
    /// reader hears of the picture, so a scene without one stays silent.
    /// </summary>
    public string Caption { get; init; } = string.Empty;

    /// <summary>How long the scene shows before the next one comes, in milliseconds.</summary>
    public required double Length { get; init; }

    /// <summary>
    /// The one moment that says what the scene is about, in milliseconds: a scene that does not play stands there (a tile
    /// nobody points at, a story out of sight, or every scene while Windows' animations are off).
    /// </summary>
    public double Still { get; init; }

    /// <summary>The names of the pictures the scene draws, each a key of the version's <c>pictures</c>.</summary>
    /// <returns>The names, in drawing order; a name may come twice.</returns>
    public abstract IEnumerable<string> PictureNames();

    /// <summary>Every text the scene shows, for the translations and their test.</summary>
    /// <returns>The English texts; none is empty.</returns>
    public virtual IEnumerable<string> Texts() => Caption.Length > 0 ? [Caption] : [];
}

/// <summary>
/// Pictures lying on one surface, a camera that moves over it, and a mouse pointer that clicks: a recording made of still
/// pictures (choosing four cards and pasting them, dragging a card onto a file's name).
/// </summary>
public sealed record ClipScene : PictureScene
{
    /// <summary>The surface's width and height. The camera never shows anything beyond it.</summary>
    public required IReadOnlyList<double> Size { get; init; }

    /// <summary>What lies on the surface, the lowest first.</summary>
    public required IReadOnlyList<SceneLayer> Layers { get; init; }

    /// <summary>The mouse pointer; <see langword="null"/> for a scene without one.</summary>
    public ScenePointer? Pointer { get; init; }

    /// <summary>
    /// Where the camera looks: keyframes of <c>[time, left, top, width]</c>, the corner of what is seen and how much of the
    /// surface's width must be in sight. A larger box sees more instead of enlarging the picture, and where the pointer clicks or drags
    /// something outside of what they show, the camera goes there by itself (<see cref="SceneMotion.Look(ClipScene, double, double, double)"/>).
    /// </summary>
    public required IReadOnlyList<IReadOnlyList<double>> Camera { get; init; }

    /// <summary>The camera of a small box (a tile): closer to what matters; <see langword="null"/> uses <see cref="Camera"/>.</summary>
    public IReadOnlyList<IReadOnlyList<double>>? CloseUp { get; init; }

    /// <summary>Lines that replace <see cref="PictureScene.Caption"/> from a moment on, in the order of their times.</summary>
    public IReadOnlyList<SceneCaption> Captions { get; init; } = [];

    /// <inheritdoc/>
    public override IEnumerable<string> PictureNames() => Layers.Select(layer => layer.Picture);

    /// <inheritdoc/>
    public override IEnumerable<string> Texts() => base.Texts().Concat(Captions.Select(caption => caption.Text));
}

/// <summary>A caption that holds from a moment on.</summary>
/// <param name="From">When it takes over, in milliseconds.</param>
/// <param name="Text">The line, in English as a key of the version's translations.</param>
public sealed record SceneCaption(double From, string Text);

/// <summary>
/// One picture on a clip's surface: at a place of its own, or carried by the pointer; there all the time, for a while, or
/// fading by keyframes.
/// </summary>
/// <param name="Picture">The picture's name.</param>
/// <param name="X">Its left edge on the surface, or its distance from the pointer's tip when <paramref name="Follows"/>.</param>
/// <param name="Y">Its top edge on the surface, or its distance from the pointer's tip.</param>
/// <param name="From">When it appears; 0 from the start.</param>
/// <param name="To">When it goes; <see langword="null"/> for never.</param>
/// <param name="Fade">How long it takes to appear and to go; 0 at once.</param>
/// <param name="Follows">Whether the pointer carries it (a dragged card).</param>
/// <param name="Opacity">
/// Keyframes of <c>[time, opacity]</c> in place of <paramref name="From"/>, <paramref name="To"/> and <paramref name="Fade"/>:
/// for a panel that turns see-through and then goes.
/// </param>
/// <param name="Window">
/// Whether it is a whole window standing on the desk: the app gives it the round corners, the fine edge and the shadow Windows 11
/// draws. A test desktop without a graphics card draws none of them, so a photo from there would look like an older Windows.
/// </param>
public sealed record SceneLayer(
    string Picture,
    double X = 0,
    double Y = 0,
    double From = 0,
    double? To = null,
    double Fade = 0,
    bool Follows = false,
    IReadOnlyList<IReadOnlyList<double>>? Opacity = null,
    bool Window = false)
{
    /// <summary>
    /// The picture's width and height, so that the camera can have all of a dragged card in sight. <see cref="WhatsNewCatalog.Read"/>
    /// takes it from the version's <c>pictures</c>; a scene cannot say it. Empty for a layer made by hand: then the camera looks after
    /// the pointer alone.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<double> Size { get; init; } = [];
}

/// <summary>The mouse pointer of a clip.</summary>
/// <param name="Path">Where its tip is: keyframes of <c>[time, x, y]</c>.</param>
/// <param name="Clicks">When it clicks, in milliseconds: each draws a ring for a moment, and the camera has it in sight.</param>
/// <param name="Key">A key held meanwhile, drawn beside it ("Ctrl"); <see langword="null"/> for none. Never translated: it names a key cap.</param>
/// <param name="KeyFrom">When the key goes down.</param>
/// <param name="KeyTo">When it is let go.</param>
/// <param name="Until">When the pointer goes; <see langword="null"/> stays to the end.</param>
/// <param name="PathIn">
/// Keyframes that replace those of the same time in the pictures of a language, by its tag: a button stands elsewhere when the words
/// on it and beside it are longer, and the pointer would click its neighbor ("Копировать" where the English panel has "Paste").
/// Only for a language the version has pictures in. <c>tools/whats-new/make_pictures.py</c> finds the button in every language's photo and
/// says which place is missing or wrong.
/// </param>
public sealed record ScenePointer(
    IReadOnlyList<IReadOnlyList<double>> Path,
    IReadOnlyList<double> Clicks,
    string? Key = null,
    double KeyFrom = 0,
    double KeyTo = 0,
    double? Until = null,
    IReadOnlyDictionary<string, IReadOnlyList<IReadOnlyList<double>>>? PathIn = null)
{
    /// <summary>The pointer as it moves over the pictures of a language.</summary>
    /// <param name="languageTag">The interface language's tag.</param>
    /// <returns>
    /// The pointer with that language's own places; the same one where it has none, which is so for English and for every language whose
    /// words leave the buttons where they are.
    /// </returns>
    public ScenePointer In(string languageTag) => PathIn is not null && PathIn.TryGetValue(languageTag, out var own)
        ? this with { Path = [.. Path.Select(frame => own.FirstOrDefault(place => place[0] == frame[0]) ?? frame)] }
        : this;
}

/// <summary>
/// One window in several looks, each fading into the next where it stands, with the looks' names beside it where the box is
/// wide enough and as the caption where it is not (the panel with a card's parts above, below, on hover).
/// </summary>
public sealed record LooksScene : PictureScene
{
    /// <summary>How long each look shows, in milliseconds.</summary>
    public const double EachLook = 1750;

    /// <summary>How long a look takes to fade in, in milliseconds.</summary>
    public const double LookFade = 320;

    /// <summary>The looks, in order; all their pictures have the same width.</summary>
    public required IReadOnlyList<SceneLook> Looks { get; init; }

    /// <summary>How far down the picture a small box looks: past the window's header, to the part that changes.</summary>
    public double CloseUpTop { get; init; }

    /// <inheritdoc/>
    public override IEnumerable<string> PictureNames() => Looks.Select(look => look.Picture);

    /// <inheritdoc/>
    public override IEnumerable<string> Texts() => base.Texts().Concat(Looks.Select(look => look.Name).Where(name => name.Length > 0));
}

/// <summary>One look of a <see cref="LooksScene"/>.</summary>
/// <param name="Picture">Its picture's name.</param>
/// <param name="Name">What the look is called, in English as a key of the version's translations; empty for a scene of one look.</param>
/// <param name="Pointer">Where the mouse stands in it, <c>[x, y]</c>; <see langword="null"/> for none.</param>
/// <param name="Top">How far the picture is rolled up in a box too low for all of it, so that its lower part is in sight.</param>
public sealed record SceneLook(string Picture, string Name = "", IReadOnlyList<double>? Pointer = null, double Top = 0);

/// <summary>One picture of a window or a dialog, whole where it fits; a tall one rolls slowly while it shows.</summary>
public sealed record WindowScene : PictureScene
{
    /// <summary>The picture's name.</summary>
    public required string Picture { get; init; }

    /// <summary>A second picture that fades over the first from <see cref="ThenFrom"/> on (a dialog after a click); <see langword="null"/> for none.</summary>
    public string? Then { get; init; }

    /// <summary>When <see cref="Then"/> begins to show.</summary>
    public double ThenFrom { get; init; }

    /// <summary>The largest the picture is drawn, as a multiple of its size: above 1 only for something small, such as a notification.</summary>
    public double Largest { get; init; } = 1;

    /// <summary>What a small box shows: <c>[left, top, width]</c> of the picture.</summary>
    public required IReadOnlyList<double> CloseUp { get; init; }

    /// <inheritdoc/>
    public override IEnumerable<string> PictureNames() => Then is null ? [Picture] : [Picture, Then];
}

/// <summary>Parts of pictures side by side under their names: the same card in four looks at once.</summary>
public sealed record GridScene : PictureScene
{
    /// <summary>The cells, left to right and top to bottom, two in a row; all of one size.</summary>
    public required IReadOnlyList<SceneCell> Cells { get; init; }

    /// <summary>Every cell's width and height.</summary>
    public required IReadOnlyList<double> CellSize { get; init; }

    /// <inheritdoc/>
    public override IEnumerable<string> PictureNames() => Cells.Select(cell => cell.Picture);

    /// <inheritdoc/>
    public override IEnumerable<string> Texts() => base.Texts().Concat(Cells.Select(cell => cell.Name));
}

/// <summary>One cell of a <see cref="GridScene"/>.</summary>
/// <param name="Picture">The picture it is cut out of.</param>
/// <param name="Name">The words over it, in English as a key of the version's translations.</param>
/// <param name="X">The left edge of the part.</param>
/// <param name="Y">The top edge of the part.</param>
public sealed record SceneCell(string Picture, string Name, double X, double Y);

/// <summary>
/// A change nobody can take a picture of (an app that closes when asked): its sign, large on the icon's gradient, so that
/// it stands beside the others as something and not as a hole.
/// </summary>
public sealed record SignScene : PictureScene
{
    /// <summary>The sign: one glyph of Segoe Fluent Icons as its four hexadecimal digits ("E7E8"), never the character itself.</summary>
    public required string Glyph { get; init; }

    /// <inheritdoc/>
    public override IEnumerable<string> PictureNames() => [];
}
