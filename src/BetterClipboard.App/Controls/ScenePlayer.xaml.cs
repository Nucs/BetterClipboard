using System.Numerics;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.WhatsNew;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace BetterClipboard.App.Controls;

/// <summary>Where a <see cref="ScenePlayer"/> stands: what it shows beside the picture.</summary>
public enum ScenePlayerKind
{
    /// <summary>A small tile: the picture alone.</summary>
    Tile,

    /// <summary>
    /// The big tile: ‹ and ›, the bars and the pause button. Its line has only what the picture says at the moment (a look's name),
    /// since the tile's own words stand right below it.
    /// </summary>
    BigTile,

    /// <summary>A story: everything, with the picture's line.</summary>
    Story,
}

/// <summary>
/// A feature's pictures and clips one after the other (CLAUDE.md §2.96). They run on by themselves, ‹ and › go by hand, the bars
/// show how far the picture is and go to it, and the pause button holds it.
/// </summary>
/// <remarks>
/// <para>
/// <b>It has no clock.</b> The window has one for all its players (<c>WhatsNewView</c>) and tells the ones that may run how much
/// time went by (<see cref="Advance"/>), so nothing moves that nobody sees, and a window at rest costs nothing.
/// </para>
/// <para>
/// Nothing is loaded before the player comes near the window's view (<see cref="Prepare"/>): a version has some fifty megabytes of
/// decoded pictures, and most readers see a third of them. So a picture's files are read when its turn comes, and the one before it stays
/// until they are drawn (<see cref="ComeInAsync"/>).
/// </para>
/// <para>UI thread only.</para>
/// </remarks>
public sealed partial class ScenePlayer : UserControl
{
    /// <summary>How long a picture takes to come in, and the one before it to go.</summary>
    private static readonly TimeSpan ComeTime = TimeSpan.FromMilliseconds(300);

    /// <summary>See <see cref="ComeTime"/>.</summary>
    private static readonly TimeSpan GoTime = TimeSpan.FromMilliseconds(220);

    /// <summary>The longest a picture stays for its successor's files: past it the next one comes as it is.</summary>
    private static readonly TimeSpan ComePatience = TimeSpan.FromSeconds(1);

    private readonly List<ScaleTransform> fills = [];
    private PictureRun? run;
    private IReadOnlyList<PictureScene> scenes = [];
    private ScenePictures? pictures;
    private ScenePicture? shown;

    /// <summary>
    /// The picture that is still seen while its successor, <see cref="shown"/> already, is drawn unseen over it; <see langword="null"/> once
    /// that one is in sight. Time stands still for as long.
    /// </summary>
    private ScenePicture? staying;
    private ScenePlayerKind kind;
    private UiLanguage textLanguage = UiText.English;
    private bool slides;

    /// <summary>Whether its window has closed (<see cref="GiveUp"/>).</summary>
    private bool givenUp;

    /// <summary>Creates an empty player.</summary>
    public ScenePlayer() => InitializeComponent();

    /// <summary>The user pressed one of the buttons: whoever let the pictures rest because nobody was there wakes them.</summary>
    public event EventHandler? Used;

    /// <summary>
    /// The picture's height, the line under it not counted. Without it the picture takes what the player's parent leaves it, as in
    /// a tile; a story gives the picture a size of its own and lets the line below be as high as Windows' text size makes it.
    /// </summary>
    internal double PictureHeight
    {
        get => PictureRow.Height.IsAbsolute ? PictureRow.Height.Value : double.NaN;
        set => PictureRow.Height = double.IsNaN(value) ? new GridLength(1, GridUnitType.Star) : new GridLength(value);
    }

    /// <summary>Whether time matters to it now: it may run, and the user has not paused it.</summary>
    internal bool NeedsClock => run is { IsRunning: true, IsPaused: false };

    /// <summary>Completes once the picture that shows has its files, for a window that waits with coming up. Never faults.</summary>
    internal Task Ready => shown?.Ready ?? Task.CompletedTask;

    /// <summary>Where it is, for the player of the same pictures in another language (<see cref="GoOn"/>).</summary>
    internal PictureMoment Moment => run?.Moment ?? default;

    /// <summary>Gives it its pictures. Called once.</summary>
    /// <param name="scenes">The feature's scenes; at least one.</param>
    /// <param name="pictures">The version's pictures.</param>
    /// <param name="kind">Where it stands.</param>
    /// <param name="animates">
    /// Whether Windows' animations are on. Without them the pictures begin paused, and change without sliding: the user can still
    /// start them.
    /// </param>
    /// <param name="language">The language of the page: what its buttons are called in.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="scenes"/>, <paramref name="pictures"/> or <paramref name="language"/> is <see langword="null"/>.
    /// </exception>
    internal void Load(IReadOnlyList<PictureScene> scenes, ScenePictures pictures, ScenePlayerKind kind, bool animates, UiLanguage language)
    {
        ArgumentNullException.ThrowIfNull(scenes);
        ArgumentNullException.ThrowIfNull(pictures);
        ArgumentNullException.ThrowIfNull(language);
        this.scenes = scenes;
        this.pictures = pictures;
        this.kind = kind;
        textLanguage = language;
        slides = animates;
        run = new PictureRun(scenes);
        if (!animates)
        {
            run.Pause();
        }

        bool alone = scenes.Count == 1;
        PreviousButton.Visibility = NextButton.Visibility = Bars.Visibility = kind == ScenePlayerKind.Tile || alone ? Visibility.Collapsed : Visibility.Visible;
        Foot.Visibility = kind == ScenePlayerKind.Tile ? Visibility.Collapsed : Visibility.Visible;
        if (kind != ScenePlayerKind.Story)
        {
            // A tile's own round corners cut it off.
            Ground.CornerRadius = new CornerRadius(0);
        }

        if (kind == ScenePlayerKind.Tile)
        {
            return;
        }

        if (kind == ScenePlayerKind.BigTile)
        {
            // Its picture reaches the tile's edges; the line under it starts where the tile's own words do.
            Foot.Padding = new Thickness(20, 0, 14, 0);
        }

        if (!alone)
        {
            NameButton(PreviousButton, UiText.Translate("Previous picture", textLanguage));
            NameButton(NextButton, UiText.Translate("Next picture", textLanguage));
            MakeBars();
        }

        ShowPause();
    }

    /// <summary>
    /// Goes on where the player of the same pictures in another language is (<see cref="PictureRun.GoOn"/>): the page's words change, and
    /// not what the user is watching, nor whether they hold it.
    /// </summary>
    /// <param name="moment">Where that one is.</param>
    internal void GoOn(PictureMoment moment)
    {
        if (run is null)
        {
            return;
        }

        int before = run.Index;
        run.GoOn(moment);
        if (shown is not null)
        {
            if (run.Index != before)
            {
                Put(run.Index, 0);
            }

            Draw();
        }

        if (kind != ScenePlayerKind.Tile)
        {
            ShowPause();
        }
    }

    /// <summary>
    /// Makes the picture and asks for its files, at its telling moment. Called when the player comes near the view, and by
    /// everything that needs a picture; nothing when there is one.
    /// </summary>
    internal void Prepare()
    {
        if (run is not null && shown is null)
        {
            Put(run.Index, 0);
            Draw();
        }
    }

    /// <summary>Lets it run from the beginning of its picture. Nothing while it runs already.</summary>
    internal void Play()
    {
        if (run is null || run.IsRunning)
        {
            return;
        }

        Prepare();
        run.Start();
        Draw();
    }

    /// <summary>Stops it at its picture's telling moment (out of sight, another one plays). Nothing when it rests already.</summary>
    internal void Rest()
    {
        if (run is not { IsRunning: true })
        {
            return;
        }

        run.Rest();
        Draw();
    }

    /// <summary>Lets time pass; the next picture comes when this one's is over.</summary>
    /// <param name="milliseconds">How much.</param>
    internal void Advance(double milliseconds)
    {
        if (run is null || !NeedsClock || staying is not null)
        {
            // What nobody sees yet does not begin.
            return;
        }

        // The only picture begins again where it stands: sliding it out and itself back in would look like another one.
        if (run.Advance(milliseconds) == PictureStep.Changed && run.Count > 1)
        {
            Put(run.Index, 1);
        }

        Draw();
    }

    /// <summary>‹ or ›, also by the arrow keys.</summary>
    /// <param name="direction">Negative for the picture before, positive for the one after.</param>
    internal void Step(int direction)
    {
        if (run?.Step(direction) == PictureStep.Changed)
        {
            Put(run.Index, Math.Sign(direction));
            Draw();
        }
    }

    /// <summary>Asks for its pictures in the size they are drawn at now, after the window was resized or came to another screen.</summary>
    internal void Sharpen() => shown?.Sharpen();

    /// <summary>
    /// Its window closes: a picture that slides out right now stays where it is. The slide ends on Windows' own clock, up to a fifth of a
    /// second later, and when the app exits WinUI is gone by then: every touch of an element fails, and an error stood in the log.
    /// </summary>
    internal void GiveUp() => givenUp = true;

    /// <summary>Makes a bar for each picture.</summary>
    private void MakeBars()
    {
        for (int i = 0; i < scenes.Count; i++)
        {
            int index = i;
            var fill = new ScaleTransform { ScaleX = 0 };
            var bar = new Button
            {
                Style = (Style)Application.Current.Resources["SceneBarStyle"],
                Content = new Border { Style = (Style)Application.Current.Resources["SceneBarFillStyle"], RenderTransform = fill },
            };
            NameButton(bar, UiText.Format($"Picture {i + 1} of {scenes.Count}", textLanguage));
            bar.Click += (_, _) => GoTo(index);
            fills.Add(fill);
            Bars.Children.Add(bar);
        }
    }

    /// <summary>A bar was pressed: its picture shows, from its beginning.</summary>
    /// <param name="index">Which one.</param>
    private void GoTo(int index)
    {
        if (run is null)
        {
            return;
        }

        int direction = index < run.Index ? -1 : 1;
        bool same = index == run.Index;
        run.Show(index);
        if (!same)
        {
            Put(index, direction);
        }

        Draw();
        Used?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Puts a picture on the ground; the one before it slides out as the new one slides in, once that one is drawn.</summary>
    /// <param name="index">Which one.</param>
    /// <param name="direction">
    /// Where it comes from: positive from the right, negative from the left, 0 at once and without a move, for a player that is not seen
    /// itself (<see cref="GoOn"/>).
    /// </param>
    private void Put(int index, int direction)
    {
        if (pictures is null)
        {
            return;
        }

        var old = shown;
        shown = new ScenePicture(scenes[index], pictures);
        shown.Place(Ground.ActualWidth, Ground.ActualHeight);
        Layers.Children.Add(shown);
        if (old is null)
        {
            return;
        }

        if (direction == 0)
        {
            Layers.Children.Remove(old);
            if (staying is not null)
            {
                Layers.Children.Remove(staying);
                staying = null;
            }

            return;
        }

        if (staying is null)
        {
            staying = old;
        }
        else
        {
            // Pressed on before it was in sight: the one that is seen gives way to the last one asked for.
            Layers.Children.Remove(old);
        }

        UnseenDrawing.Hide(shown);
        _ = ComeInAsync(shown, direction);
    }

    /// <summary>Waits until a picture is drawn, and lets it take the place of the one that is seen.</summary>
    /// <param name="coming">The picture, on the ground and hidden.</param>
    /// <param name="direction">Where it comes from, as in <see cref="Put"/>.</param>
    /// <returns>A task completing when it begins to come in, or another one was asked for meanwhile. Never faults.</returns>
    private async Task ComeInAsync(ScenePicture coming, int direction)
    {
        await UnseenDrawing.DrawnAsync(coming.Ready, ComePatience).ConfigureAwait(true);
        UiCallbacks.Run(() => ComeIn(coming, direction));
    }

    /// <summary>A picture is drawn: it slides in, and the one that was seen until now slides out. Without Windows' animations they change at once.</summary>
    /// <param name="coming">The picture.</param>
    /// <param name="direction">Where it comes from.</param>
    private void ComeIn(ScenePicture coming, int direction)
    {
        if (givenUp || !ReferenceEquals(shown, coming) || staying is not { } old)
        {
            return;
        }

        staying = null;
        Draw();
        if (!slides)
        {
            UnseenDrawing.Show(coming);
            Layers.Children.Remove(old);
            return;
        }

        Slide(coming, direction * 0.07 * Ground.ActualWidth, 0, 0, 1, ComeTime, null);
        Slide(old, 0, -direction * 0.05 * Ground.ActualWidth, 1, 0, GoTime, () =>
        {
            if (!givenUp)
            {
                Layers.Children.Remove(old);
            }
        });
    }

    /// <summary>Moves and fades a picture on Windows' own animation clock, which goes on evenly while the page is laid out.</summary>
    /// <param name="picture">The picture.</param>
    /// <param name="fromX">Where it begins, in DIPs beside its place.</param>
    /// <param name="toX">Where it ends.</param>
    /// <param name="fromOpacity">Its opacity at the beginning.</param>
    /// <param name="toOpacity">Its opacity at the end.</param>
    /// <param name="length">How long it takes.</param>
    /// <param name="after">What happens then; <see langword="null"/> for nothing.</param>
    private static void Slide(UIElement picture, double fromX, double toX, double fromOpacity, double toOpacity, TimeSpan length, Action? after)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(picture, true);
        var visual = ElementCompositionPreview.GetElementVisual(picture);
        var compositor = visual.Compositor;
        var easing = compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f));
        var move = compositor.CreateVector3KeyFrameAnimation();
        move.InsertKeyFrame(0, new Vector3((float)fromX, 0, 0));
        move.InsertKeyFrame(1, new Vector3((float)toX, 0, 0), easing);
        move.Duration = length;
        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, (float)fromOpacity);
        fade.InsertKeyFrame(1, (float)toOpacity, easing);
        fade.Duration = length;
        if (after is null)
        {
            visual.StartAnimation("Translation", move);
            visual.StartAnimation("Opacity", fade);
            return;
        }

        var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        batch.Completed += (_, _) => UiCallbacks.Run(after);
        visual.StartAnimation("Translation", move);
        visual.StartAnimation("Opacity", fade);
        batch.End();
    }

    /// <summary>Draws the moment: the picture, its line, and how far the bars are.</summary>
    private void Draw()
    {
        if (run is null || shown is null)
        {
            return;
        }

        shown.Draw(run.Time);
        if (kind == ScenePlayerKind.Tile)
        {
            return;
        }

        for (int i = 0; i < fills.Count; i++)
        {
            fills[i].ScaleX = i < run.Index ? 1 : i == run.Index ? run.Share : 0;
        }

        if (staying is not null)
        {
            // The line belongs to the picture that is seen and changes with it; the bars answer a press at once.
            return;
        }

        string line = SceneMotion.CaptionAt(shown.Scene, run.Time, shown.NamesBesidePicture);
        if (kind == ScenePlayerKind.BigTile && line == shown.Scene.Caption)
        {
            line = string.Empty;
        }

        if (Caption.Text != line)
        {
            Caption.Text = line;

            // Without words it is nothing for a screen reader to stop at.
            AutomationProperties.SetAccessibilityView(Caption, line.Length > 0 ? AccessibilityView.Content : AccessibilityView.Raw);
        }
    }

    /// <summary>Shows on the pause button what a press would do.</summary>
    private void ShowPause()
    {
        bool paused = run?.IsPaused == true;
        PauseButton.Content = paused ? "\uE768" : "\uE769";
        NameButton(PauseButton, paused ? UiText.Translate("Play", textLanguage) : UiText.Translate("Pause", textLanguage));
    }

    /// <summary>Gives a button without words its name, for a screen reader and as its tooltip.</summary>
    /// <param name="button">The button.</param>
    /// <param name="name">The name, in the language of the page.</param>
    private static void NameButton(Button button, string name)
    {
        AutomationProperties.SetName(button, name);
        ToolTipService.SetToolTip(button, name);
    }

    /// <summary>The picture's room changed: it is cut off at the new edges and placed anew.</summary>
    /// <param name="sender">The ground.</param>
    /// <param name="e">The sizes.</param>
    private void Ground_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        Ground.Clip = new RectangleGeometry { Rect = new global::Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
        shown?.Place(e.NewSize.Width, e.NewSize.Height);
        Draw();
    }

    /// <summary>‹ was pressed.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Nothing.</param>
    private void PreviousButton_Click(object sender, RoutedEventArgs e)
    {
        Step(-1);
        Used?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>› was pressed.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Nothing.</param>
    private void NextButton_Click(object sender, RoutedEventArgs e)
    {
        Step(1);
        Used?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The pause button was pressed: hold the picture, or go on.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Nothing.</param>
    private void PauseButton_Click(object sender, RoutedEventArgs e)
    {
        if (run is null)
        {
            return;
        }

        if (run.IsPaused)
        {
            run.Play();
        }
        else
        {
            run.Pause();
        }

        ShowPause();
        Draw();
        Used?.Invoke(this, EventArgs.Empty);
    }
}
