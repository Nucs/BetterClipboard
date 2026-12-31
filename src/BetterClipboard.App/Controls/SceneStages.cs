using System.Globalization;
using System.Numerics;
using BetterClipboard.Core.WhatsNew;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;

namespace BetterClipboard.App.Controls;

/// <summary>
/// How one kind of <see cref="PictureScene"/> is drawn in a box (CLAUDE.md §2.96): its elements are made once, placed whenever the
/// box changes its size, and moved at every frame by <see cref="Draw"/>. What stands where at which moment is Core's
/// (<see cref="SceneMotion"/>, <see cref="SceneLayout"/>); here are only the elements.
/// </summary>
/// <remarks>
/// <b><see cref="Draw"/> asks for no layout.</b> It runs up to sixty times a second for as long as a clip plays, so it changes
/// transforms and opacities only; a width or a <c>Canvas.Left</c> set there would lay the page out again at every frame.
/// </remarks>
internal abstract class SceneStage
{
    /// <summary>What the pictures asked for so far need until they show; see <see cref="Ready"/>.</summary>
    private readonly List<Task> loading = [];

    /// <summary>The pictures drawn, each as it was last asked for.</summary>
    private readonly List<Asked> asked = [];

    /// <summary>What each element waits for, or got: the picture asked for last.</summary>
    private readonly Dictionary<Image, Task<ImageSource?>> awaited = [];

    /// <summary>Begins a stage in an empty box.</summary>
    /// <param name="box">The box the elements go into; its owner clips it.</param>
    /// <param name="pictures">The version's pictures.</param>
    protected SceneStage(Canvas box, ScenePictures pictures)
    {
        Box = box;
        Pictures = pictures;
    }

    /// <summary>Whether a scene of looks writes their names beside the picture, so that the line under it need not.</summary>
    public virtual bool NamesBesidePicture => false;

    /// <summary>Completes once every picture asked for shows (or failed). Never faults.</summary>
    public Task Ready => Task.WhenAll(loading);

    /// <summary>The box.</summary>
    protected Canvas Box { get; }

    /// <summary>The version's pictures.</summary>
    protected ScenePictures Pictures { get; }

    /// <summary>Makes the stage for a scene.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="box">The box.</param>
    /// <param name="pictures">The version's pictures.</param>
    /// <returns>The stage, not placed yet.</returns>
    /// <exception cref="NotSupportedException">A kind of scene without a stage: Core got a new one, and this method did not.</exception>
    public static SceneStage For(PictureScene scene, Canvas box, ScenePictures pictures) => scene switch
    {
        ClipScene clip => new ClipStage(clip, box, pictures),
        LooksScene looks => new LooksStage(looks, box, pictures),
        WindowScene window => new WindowStage(window, box, pictures),
        GridScene grid => new GridStage(grid, box, pictures),
        SignScene sign => new SignStage(sign, box, pictures),
        _ => throw new NotSupportedException($"No stage draws a {scene.GetType().Name}."),
    };

    /// <summary>Places the elements for a box of a size, and asks for the pictures in the size they are drawn at then.</summary>
    /// <param name="width">The box's width.</param>
    /// <param name="height">The box's height.</param>
    public abstract void Place(double width, double height);

    /// <summary>Moves everything to where it is at a moment.</summary>
    /// <param name="time">The moment, in milliseconds.</param>
    public abstract void Draw(double time);

    /// <summary>
    /// Asks for every picture again in the size it is drawn at now: after a resize, or on a screen with another scaling. The ones
    /// that show stay until the new ones are there, so nothing blinks.
    /// </summary>
    public void Sharpen()
    {
        foreach (var picture in asked)
        {
            Load(picture);
        }
    }

    /// <summary>Makes an image element for a picture, in the size its scenes count it at; it shows nothing until <see cref="Show"/>.</summary>
    /// <param name="parent">Where it goes.</param>
    /// <param name="name">The picture's name.</param>
    /// <returns>The element.</returns>
    protected Image Add(Panel parent, string name)
    {
        var (width, height) = Pictures.SizeOf(name);
        var image = AsDrawn(new Image { Width = width, Height = height, Stretch = Stretch.Fill });

        // The line under the picture says what it shows; a screen reader would read out "image" for every layer of it.
        AutomationProperties.SetAccessibilityView(image, AccessibilityView.Raw);
        parent.Children.Add(image);
        return image;
    }

    /// <summary>
    /// Keeps an element as it is drawn in Windows' contrast themes too. WinUI makes everything there opaque that is not quite gone,
    /// which turns a fade into a cut and lets four names look alike of which one is meant (seen on 2026-12-29). Right for a page's
    /// text, wrong for what a picture is made of. For every element of a scene that is ever half transparent, and every text in it.
    /// </summary>
    /// <typeparam name="T">Its type.</typeparam>
    /// <param name="element">The element.</param>
    /// <returns>The same element.</returns>
    protected static T AsDrawn<T>(T element)
        where T : UIElement
    {
        element.HighContrastAdjustment = ElementHighContrastAdjustment.None;
        return element;
    }

    /// <summary>
    /// Gives an image its picture for the scale it is drawn at. Before the first one it is asked for at once; later calls (a window
    /// being resized calls this for every pixel) only note the scale, until <see cref="Sharpen"/>.
    /// </summary>
    /// <param name="image">The element.</param>
    /// <param name="name">The picture's name.</param>
    /// <param name="scale">Its size as drawn, a multiple of the element's.</param>
    /// <param name="on">
    /// Where the element stands on a surface of its scene, whose parts have to fit onto each other: then the picture is made for the pixels
    /// it falls on there (<see cref="ScenePictures.PlaceOn"/>), and begins up to one of them before the element's own corner.
    /// <see langword="null"/> for one that stands alone: it is drawn pixel for pixel wherever its stage puts it, in a size that differs from
    /// its own by less than a pixel (<see cref="ScenePictures.DrawnSize"/>).
    /// </param>
    protected void Show(Image image, string name, double scale, (double X, double Y)? on = null)
    {
        var picture = new Asked(image, name, scale, on);
        int index = asked.FindIndex(row => ReferenceEquals(row.Image, image));
        if (index >= 0)
        {
            asked[index] = picture;
            return;
        }

        asked.Add(picture);
        Load(picture);
    }

    /// <summary>
    /// Where a picture that can move is drawn: on whole pixels of the screen while it stands, so that its letters are sharp, and
    /// exactly where it is while it moves, since steps of a whole pixel would make a slow move tremble.
    /// </summary>
    /// <param name="place">Its place in the box.</param>
    /// <param name="stands">Whether it is at the same place a moment later.</param>
    /// <returns>The place to draw it at.</returns>
    protected double Settled(double place, bool stands) => stands ? Pictures.Snap(place) : place;

    /// <summary>
    /// A picture of a window as it stands on the gradient: round corners, and a soft shadow under it. Both parts are scaled and
    /// moved together through the returned transform.
    /// </summary>
    /// <param name="width">The picture's width.</param>
    /// <param name="height">Its height.</param>
    /// <param name="radius">The corners' radius.</param>
    /// <param name="edge">
    /// Whether a fine light line runs along its edge, as around Windows 11's own windows: needed on a dark desk, where a dark window
    /// and its shadow would melt into the ground.
    /// </param>
    /// <returns>The whole, the canvas to put the picture into, and the transform.</returns>
    protected static (Canvas Whole, Canvas Inside, CompositeTransform Move) Framed(double width, double height, double radius, bool edge = false)
    {
        var move = new CompositeTransform();
        var whole = AsDrawn(new Canvas { Width = width, Height = height, RenderTransform = move });
        var ground = new Canvas { Width = width, Height = height };
        ElementCompositionPreview.SetElementChildVisual(ground, Shadow(ground, width, height));
        whole.Children.Add(ground);
        var inside = new Canvas { Width = width, Height = height };

        // A Border cuts its child off at its round corners; the canvas inside would let the picture stand out.
        whole.Children.Add(new Border { Width = width, Height = height, CornerRadius = new CornerRadius(radius), Child = inside });
        if (edge)
        {
            // Over the picture, not around it: a border of the frame itself would push the picture in by its own thickness.
            whole.Children.Add(new Border
            {
                Width = width,
                Height = height,
                CornerRadius = new CornerRadius(radius),
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(ColorHelper.FromArgb(0x2E, 0xFF, 0xFF, 0xFF)),
            });
        }

        return (whole, inside, move);
    }

    /// <summary>Text on the gradient: white in every theme, as the gradient is the same in every theme.</summary>
    /// <param name="text">The words.</param>
    /// <param name="size">The font's size.</param>
    /// <param name="lineHeight">The height of a line.</param>
    /// <returns>The element.</returns>
    /// <remarks>As drawn in contrast themes too: Windows' black box behind the words would hide the ground they lie on.</remarks>
    protected static TextBlock Words(string text, double size, double lineHeight) => AsDrawn(new TextBlock
    {
        Text = text,
        FontSize = size,
        LineHeight = lineHeight,
        LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        Foreground = new SolidColorBrush(Colors.White),
    });

    /// <summary>The shadow of a window: far below it and wide, as on a desk with light from above.</summary>
    /// <param name="host">The element it hangs on.</param>
    /// <param name="width">The window's width.</param>
    /// <param name="height">The window's height.</param>
    /// <returns>A visual without a picture of its own, which draws only its shadow.</returns>
    private static Microsoft.UI.Composition.SpriteVisual Shadow(UIElement host, double width, double height)
    {
        var compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;
        var shadow = compositor.CreateDropShadow();
        shadow.BlurRadius = 60;
        shadow.Offset = new Vector3(0, 20, 0);
        shadow.Color = Colors.Black;
        shadow.Opacity = 0.5f;
        var sprite = compositor.CreateSpriteVisual();
        sprite.Size = new Vector2((float)width, (float)height);
        sprite.Shadow = shadow;
        return sprite;
    }

    /// <summary>Has a picture decoded and shown, and remembers that <see cref="Ready"/> waits for it.</summary>
    /// <param name="wanted">What is asked for.</param>
    private void Load(Asked wanted)
    {
        loading.RemoveAll(task => task.IsCompleted);
        Task<ImageSource?> picture;
        (double X, double Y, double Width, double Height) drawn;
        if (wanted.On is { } at && Pictures.PlaceOn(wanted.Name, at.X, at.Y, wanted.Scale) is { } place)
        {
            // From the screen's pixels back to the surface's: what scales the surface scales them into the very same pixels again.
            double pixels = wanted.Scale * Pictures.PixelScale;
            picture = Pictures.GetAsync(wanted.Name, place);
            drawn = ((place.Left / pixels) - at.X, (place.Top / pixels) - at.Y, place.Width / pixels, place.Height / pixels);
        }
        else
        {
            var (width, height) = Pictures.DrawnSize(wanted.Name, wanted.Scale);
            picture = Pictures.GetAsync(wanted.Name, wanted.Scale);
            drawn = (0, 0, width, height);
        }

        awaited[wanted.Image] = picture;
        loading.Add(GiveAsync(wanted, picture, drawn));
    }

    /// <summary>Puts a picture into its element once it is there.</summary>
    /// <param name="wanted">What was asked for.</param>
    /// <param name="picture">The picture on its way.</param>
    /// <param name="drawn">Where to draw it, from the element's own corner on, and in which size.</param>
    /// <returns>A task that completes then; it never faults, since the pictures' tasks never do.</returns>
    private async Task GiveAsync(Asked wanted, Task<ImageSource?> picture, (double X, double Y, double Width, double Height) drawn)
    {
        // A slow disk may give the picture of the old size after that of the new one: then it comes too late. An element still
        // empty takes it all the same.
        var image = wanted.Image;
        if (await picture.ConfigureAwait(true) is { } bitmap && !Pictures.IsClosed && (image.Source is null || ReferenceEquals(awaited[image], picture)))
        {
            image.Source = bitmap;

            // Without WinUI's own rounding: it rounds to whole pixels before the scale, which would undo the size and the place.
            image.UseLayoutRounding = false;
            image.Width = drawn.Width;
            image.Height = drawn.Height;
            if (wanted.On is not null)
            {
                // Not for one that stands alone: a stage may have a transform of its own on it.
                image.RenderTransform = new TranslateTransform { X = drawn.X, Y = drawn.Y };
            }
        }
    }

    /// <summary>A picture as it was asked for (<see cref="Show"/>).</summary>
    /// <param name="Image">The element.</param>
    /// <param name="Name">The picture's name.</param>
    /// <param name="Scale">Its size as drawn, a multiple of its own.</param>
    /// <param name="On">Where the element stands on a surface it has to fit onto; <see langword="null"/> for one that stands alone.</param>
    private readonly record struct Asked(Image Image, string Name, double Scale, (double X, double Y)? On);
}

/// <summary>Draws a <see cref="ClipScene"/>: pictures on a surface seen through a camera, and the mouse pointer over them.</summary>
internal sealed class ClipStage : SceneStage
{
    /// <summary>The radius of a window's corners, Windows 11's own.</summary>
    private const double WindowCorners = 8;

    private readonly ClipScene clip;
    private readonly CompositeTransform look = new();

    /// <summary>What lies on the surface: its picture, and what shows, fades and moves, which for a window is the whole frame.</summary>
    private readonly (SceneLayer Layer, Image Image, FrameworkElement Shown, TranslateTransform? Carried)[] layers;
    private readonly ScenePointerView? pointer;
    private double width;
    private double height;

    /// <summary>Makes the clip's elements.</summary>
    /// <param name="clip">The clip.</param>
    /// <param name="box">The box.</param>
    /// <param name="pictures">The version's pictures.</param>
    public ClipStage(ClipScene clip, Canvas box, ScenePictures pictures)
        : base(box, pictures)
    {
        this.clip = clip;

        // Without WinUI's rounding, for all that lies on it: a layer moved to a whole pixel before the surface is scaled is on none after it.
        var surface = new Canvas { Width = clip.Size[0], Height = clip.Size[1], RenderTransform = look, UseLayoutRounding = false };
        box.Children.Add(surface);
        layers = new (SceneLayer, Image, FrameworkElement, TranslateTransform?)[clip.Layers.Count];
        for (int i = 0; i < layers.Length; i++)
        {
            var layer = clip.Layers[i];
            Image image;
            FrameworkElement shown;
            if (layer.Window)
            {
                var size = pictures.SizeOf(layer.Picture);
                var (whole, inside, _) = Framed(size.Width, size.Height, WindowCorners, edge: true);
                surface.Children.Add(whole);
                image = Add(inside, layer.Picture);
                shown = whole;
            }
            else
            {
                shown = image = Add(surface, layer.Picture);
            }

            TranslateTransform? carried = null;
            if (layer.Follows)
            {
                shown.RenderTransform = carried = new TranslateTransform();
            }
            else
            {
                Canvas.SetLeft(shown, layer.X);
                Canvas.SetTop(shown, layer.Y);
            }

            layers[i] = (layer, image, shown, carried);
        }

        if (clip.Pointer is { } mouse)
        {
            // Beside the surface, not on it: the camera moves the pointer along but must not make it tiny.
            pointer = new ScenePointerView(mouse.Key);
            box.Children.Add(pointer);
        }
    }

    /// <inheritdoc/>
    public override void Place(double width, double height)
    {
        this.width = width;
        this.height = height;
        double scale = SceneMotion.LargestScale(clip, width, height);
        foreach (var (layer, image, _, _) in layers)
        {
            // What the pointer carries has nothing to fit onto.
            Show(image, layer.Picture, scale, layer.Follows ? null : (layer.X, layer.Y));
        }
    }

    /// <inheritdoc/>
    public override void Draw(double time)
    {
        var view = SceneMotion.Look(clip, time, width, height);
        look.ScaleX = look.ScaleY = view.Scale;

        bool stands = SceneMotion.Look(clip, time + 1, width, height) == view;
        look.TranslateX = Settled(-view.Left * view.Scale, stands);
        look.TranslateY = Settled(-view.Top * view.Scale, stands);

        PointerMoment mouse = clip.Pointer is { } path ? SceneMotion.PointerAt(path, time) : default;
        PointerMoment soon = clip.Pointer is { } same ? SceneMotion.PointerAt(same, time + 1) : default;
        bool rests = stands && soon.X == mouse.X && soon.Y == mouse.Y;
        foreach (var (layer, _, shown, carried) in layers)
        {
            shown.Opacity = SceneMotion.OpacityAt(layer, time);
            if (carried is not null)
            {
                // It lies on the scaled surface: the screen's whole pixels are whole ones only after the scaling.
                carried.X = Settled((mouse.X + layer.X) * view.Scale, rests) / view.Scale;
                carried.Y = Settled((mouse.Y + layer.Y) * view.Scale, rests) / view.Scale;
            }
        }

        pointer?.Show(mouse, (mouse.X - view.Left) * view.Scale, (mouse.Y - view.Top) * view.Scale, view.Scale);
    }
}

/// <summary>Draws a <see cref="LooksScene"/>: one window in several looks, with their names beside it where there is room.</summary>
internal sealed class LooksStage : SceneStage
{
    /// <summary>How opaque the name of a look is while another one shows.</summary>
    private const double Quiet = 0.5;

    /// <summary>How long a name takes to come forward, in milliseconds.</summary>
    private const double NameTime = 250;

    private readonly LooksScene scene;
    private readonly double pictureWidth;
    private readonly double[] heights;
    private readonly Canvas window;
    private readonly CompositeTransform move;
    private readonly TranslateTransform roll = new();
    private readonly Image[] images;
    private readonly ScenePointerView?[] pointers;
    private readonly StackPanel names = new() { Spacing = 14 };
    private LooksPlace place;

    /// <summary>Makes the scene's elements.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="box">The box.</param>
    /// <param name="pictures">The version's pictures.</param>
    public LooksStage(LooksScene scene, Canvas box, ScenePictures pictures)
        : base(box, pictures)
    {
        this.scene = scene;
        pictureWidth = pictures.SizeOf(scene.Looks[0].Picture).Width;
        heights = [.. scene.Looks.Select(look => pictures.SizeOf(look.Picture).Height)];
        (window, var inside, move) = Framed(pictureWidth, heights.Max(), 8);
        box.Children.Add(window);
        var rolled = new Canvas { RenderTransform = roll };
        inside.Children.Add(rolled);
        images = [.. scene.Looks.Select(look => Add(rolled, look.Picture))];
        pointers = new ScenePointerView?[scene.Looks.Count];
        for (int i = 0; i < pointers.Length; i++)
        {
            if (scene.Looks[i].Pointer is not null)
            {
                pointers[i] = new ScenePointerView(null);
                rolled.Children.Add(pointers[i]);
            }
        }

        foreach (var look in scene.Looks)
        {
            var name = Words(look.Name, 15, 20);
            name.FontWeight = FontWeights.SemiBold;
            name.TextWrapping = TextWrapping.Wrap;
            names.Children.Add(AsDrawn(new Border
            {
                BorderBrush = new SolidColorBrush(Colors.White),
                BorderThickness = new Thickness(3, 0, 0, 0),
                Padding = new Thickness(14, 0, 0, 0),
                Child = name,
            }));
        }

        box.Children.Add(names);
    }

    /// <inheritdoc/>
    public override bool NamesBesidePicture => place.NamesBesidePicture;

    /// <inheritdoc/>
    public override void Place(double width, double height)
    {
        place = SceneLayout.Looks(scene, pictureWidth, width, height);
        move.ScaleX = move.ScaleY = place.Scale;
        move.TranslateX = Pictures.Snap(place.Left);
        move.TranslateY = Pictures.Snap(place.Top);
        for (int i = 0; i < images.Length; i++)
        {
            Show(images[i], scene.Looks[i].Picture, place.Scale);
        }

        names.Visibility = place.NamesBesidePicture ? Visibility.Visible : Visibility.Collapsed;
        if (place.NamesBesidePicture)
        {
            names.Width = place.NamesWidth;
            names.Measure(new global::Windows.Foundation.Size(place.NamesWidth, double.PositiveInfinity));
            Canvas.SetLeft(names, SceneLayout.NamesLeft);
            Canvas.SetTop(names, Pictures.Snap(Math.Max(0, (height - names.DesiredSize.Height) / 2)));
        }
    }

    /// <inheritdoc/>
    public override void Draw(double time)
    {
        double up = SceneLayout.LooksRollAt(scene, place, heights, time);

        // The roll lies inside the scaled window: the screen's whole pixels are whole ones only after the scaling.
        bool stands = SceneLayout.LooksRollAt(scene, place, heights, time + 1) == up;
        roll.Y = -Settled(up * place.Scale, stands) / place.Scale;
        int shown = SceneMotion.LookAt(scene, time);
        double since = time - (shown * LooksScene.EachLook);
        double forward = shown == 0 ? 1 : SceneMotion.Progress(since, 0, NameTime);
        for (int i = 0; i < images.Length; i++)
        {
            images[i].Opacity = SceneLayout.LookOpacityAt(scene, i, time);
            if (pointers[i] is { } pointer && scene.Looks[i].Pointer is { } at)
            {
                pointer.Show(new PointerMoment(at[0], at[1], true, false, null), at[0], at[1], 1);
                pointer.Opacity = SceneLayout.LookPointerOpacityAt(scene, i, time);
            }

            // The name that comes grows brighter as the one before it goes back; both by the same clock as the pictures.
            names.Children[i].Opacity = i == shown ? Quiet + ((1 - Quiet) * forward) : i == shown - 1 ? 1 - ((1 - Quiet) * forward) : Quiet;
        }
    }
}

/// <summary>Draws a <see cref="WindowScene"/>: a window's picture on the gradient, or a part of it filling a tile.</summary>
internal sealed class WindowStage : SceneStage
{
    private readonly WindowScene scene;
    private readonly (string Name, Canvas Whole, CompositeTransform Move, Image Image)[] windows;
    private WindowPlace place;
    private bool isSmall;

    /// <summary>Makes the scene's elements.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="box">The box.</param>
    /// <param name="pictures">The version's pictures.</param>
    public WindowStage(WindowScene scene, Canvas box, ScenePictures pictures)
        : base(box, pictures)
    {
        this.scene = scene;
        windows =
        [
            .. scene.PictureNames().Select(name =>
            {
                var (width, height) = pictures.SizeOf(name);
                var (whole, inside, move) = Framed(width, height, 8);
                box.Children.Add(whole);
                return (name, whole, move, Add(inside, name));
            }),
        ];
    }

    /// <inheritdoc/>
    public override void Place(double width, double height)
    {
        isSmall = SceneMotion.IsCloseUp(width, height);
        double pictureWidth = windows.Max(window => Pictures.SizeOf(window.Name).Width);
        double pictureHeight = windows.Max(window => Pictures.SizeOf(window.Name).Height);
        place = SceneLayout.Window(scene, pictureWidth, pictureHeight, width, height);
        foreach (var (name, _, move, image) in windows)
        {
            double scale = place.Scale;
            if (isSmall)
            {
                // A tile shows the part that matters, from edge to edge.
                var own = Pictures.SizeOf(name);
                var view = SceneMotion.Look(own.Width, own.Height, width, height, scene.CloseUp[0], scene.CloseUp[1], scene.CloseUp[2]);
                scale = view.Scale;
                move.TranslateX = Pictures.Snap(-view.Left * scale);
                move.TranslateY = Pictures.Snap(-view.Top * scale);
            }
            else
            {
                move.TranslateX = Pictures.Snap(place.Left);
                move.TranslateY = Pictures.Snap(place.Top);
            }

            move.ScaleX = move.ScaleY = scale;
            Show(image, name, scale);
        }
    }

    /// <inheritdoc/>
    public override void Draw(double time)
    {
        for (int i = 0; i < windows.Length; i++)
        {
            var (_, whole, move, _) = windows[i];
            whole.Opacity = i == 0 ? 1 : SceneLayout.ThenOpacityAt(scene, time);
            if (!isSmall && place.Roll > 0)
            {
                double top = SceneLayout.WindowTopAt(place, time);
                move.TranslateY = Settled(top, SceneLayout.WindowTopAt(place, time + 1) == top);
            }
        }
    }
}

/// <summary>Draws a <see cref="GridScene"/>: parts of pictures side by side, each under its name.</summary>
internal sealed class GridStage : SceneStage
{
    private readonly GridScene scene;
    private readonly CompositeTransform move = new();
    private readonly (Canvas Cell, TranslateTransform Come, Image Image)[] cells;
    private GridPlace place;

    /// <summary>Makes the scene's elements.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="box">The box.</param>
    /// <param name="pictures">The version's pictures.</param>
    public GridStage(GridScene scene, Canvas box, ScenePictures pictures)
        : base(box, pictures)
    {
        this.scene = scene;
        var all = new Canvas { RenderTransform = move };
        box.Children.Add(all);
        cells = new (Canvas, TranslateTransform, Image)[scene.Cells.Count];
        for (int i = 0; i < cells.Length; i++)
        {
            var part = scene.Cells[i];
            var come = new TranslateTransform();
            var cell = AsDrawn(new Canvas { RenderTransform = come, UseLayoutRounding = false });
            var name = Words(part.Name, 13, 20);
            name.Opacity = 0.86;
            cell.Children.Add(name);
            var (whole, inside, _) = Framed(scene.CellSize[0], scene.CellSize[1], 6);
            Canvas.SetTop(whole, SceneLayout.CellNameHeight);
            cell.Children.Add(whole);
            var image = Add(inside, part.Picture);
            Canvas.SetLeft(image, -part.X);
            Canvas.SetTop(image, -part.Y);
            var (left, top) = SceneLayout.Cell(scene, i);
            Canvas.SetLeft(cell, left);
            Canvas.SetTop(cell, top);
            all.Children.Add(cell);
            cells[i] = (cell, come, image);
        }
    }

    /// <inheritdoc/>
    public override void Place(double width, double height)
    {
        place = SceneLayout.Grid(scene, width, height);
        move.ScaleX = move.ScaleY = place.Scale;
        move.TranslateX = Pictures.Snap(place.Left);
        move.TranslateY = Pictures.Snap(place.Top);
        for (int i = 0; i < cells.Length; i++)
        {
            // Every cell's picture on whole pixels of the screen, and what is cut out of it too: drawn a little smaller than they are, all
            // but the first would lie between them, their letters blurred. A cell's name may lie anywhere: it is text.
            var (left, top) = SceneLayout.Cell(scene, i);
            Canvas.SetLeft(cells[i].Cell, Pictures.Snap(left * place.Scale) / place.Scale);
            Canvas.SetTop(cells[i].Cell, (Pictures.Snap((top + SceneLayout.CellNameHeight) * place.Scale) / place.Scale) - SceneLayout.CellNameHeight);
            Canvas.SetLeft(cells[i].Image, -Pictures.Snap(scene.Cells[i].X * place.Scale) / place.Scale);
            Canvas.SetTop(cells[i].Image, -Pictures.Snap(scene.Cells[i].Y * place.Scale) / place.Scale);
            Show(cells[i].Image, scene.Cells[i].Picture, place.Scale);
        }
    }

    /// <inheritdoc/>
    public override void Draw(double time)
    {
        for (int i = 0; i < cells.Length; i++)
        {
            var (opacity, below) = SceneLayout.CellAt(place, i, time);
            cells[i].Cell.Opacity = opacity;
            cells[i].Come.Y = below;
        }
    }
}

/// <summary>Draws a <see cref="SignScene"/>: a large glyph in three circles, for a change nobody can take a picture of.</summary>
internal sealed class SignStage : SceneStage
{
    /// <summary>The circles' sizes, the widest first, as multiples of <see cref="SceneLayout.SignCircle"/>.</summary>
    private static readonly double[] Circles = [2.1, 1.55, 1];

    private readonly Ellipse[] circles;
    private readonly FontIcon glyph;
    private readonly ScaleTransform breath = new();

    /// <summary>Makes the sign's elements.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="box">The box.</param>
    /// <param name="pictures">The version's pictures; a sign needs none.</param>
    public SignStage(SignScene scene, Canvas box, ScenePictures pictures)
        : base(box, pictures)
    {
        circles =
        [
            .. Circles.Select(_ => new Ellipse { Fill = new SolidColorBrush(Colors.White) { Opacity = 0.055 } }),
        ];
        foreach (var circle in circles)
        {
            box.Children.Add(circle);
        }

        // A glyph is a text to Windows: in a contrast theme it would stand in a black box.
        glyph = AsDrawn(new FontIcon
        {
            Glyph = ((char)ushort.Parse(scene.Glyph, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString(),
            Foreground = new SolidColorBrush(Colors.White),
            RenderTransform = breath,
        });
        box.Children.Add(glyph);
    }

    /// <inheritdoc/>
    public override void Place(double width, double height)
    {
        double circle = SceneLayout.SignCircle(width, height);
        for (int i = 0; i < circles.Length; i++)
        {
            double size = circle * Circles[i];
            circles[i].Width = circles[i].Height = size;
            Canvas.SetLeft(circles[i], (width - size) / 2);
            Canvas.SetTop(circles[i], (height - size) / 2);
        }

        glyph.FontSize = Math.Max(1, circle / 2);
        glyph.Width = glyph.Height = circle;
        Canvas.SetLeft(glyph, (width - circle) / 2);
        Canvas.SetTop(glyph, (height - circle) / 2);
        breath.CenterX = breath.CenterY = circle / 2;
    }

    /// <inheritdoc/>
    public override void Draw(double time) => breath.ScaleX = breath.ScaleY = SceneLayout.SignScaleAt(time);
}
