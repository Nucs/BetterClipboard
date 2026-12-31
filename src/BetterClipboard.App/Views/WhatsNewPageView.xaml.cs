using BetterClipboard.App.Controls;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.WhatsNew;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace BetterClipboard.App.Views;

/// <summary>
/// One version in the What's new window (CLAUDE.md §2.96): its tiles, stories and fixes, laid out for the window's width. It shows
/// and reports; scrolling, keys, the clock and the change to another version are the window's (<see cref="WhatsNewView"/>).
/// </summary>
/// <remarks>
/// Made for one version in one language and given up with it, its decoded pictures included. Two are there at most, the one that shows and
/// one in reserve (<see cref="WhatsNewView"/>), and a third only while the window changes its language. UI thread only.
/// </remarks>
public sealed partial class WhatsNewPageView : UserControl
{
    /// <summary>How far the page gives when the wheel has pulled all the way, in DIPs.</summary>
    private const double MostGive = 58;

    /// <summary>The length of the ring's line in its own thickness, which is how a dash is counted.</summary>
    private const double RingLength = 2 * Math.PI * 14.5 / 2.5;

    /// <summary>How far below the window's upper edge a story stands when the page goes to it.</summary>
    private const double AboveStory = 22;

    /// <summary>The same for the last part, which has a wider gap over it already.</summary>
    private const double AboveLast = 14;

    /// <summary>The narrowest column for a group of fixes or a smaller piece of news.</summary>
    private const double NarrowestGroup = 330;

    private readonly WhatsNewRelease release;
    private readonly WhatsNewRelease? older;
    private readonly UiLanguage textLanguage;
    private readonly ScenePictures pictures;
    private readonly bool animates;
    private readonly List<Tile> tiles = [];
    private readonly List<Story> stories = [];
    private readonly List<Border> fixes = [];
    private readonly MarkdownStyles storyStyles;
    private readonly MarkdownStyles noteStyles;
    private WhatsNewPlace place = new(WhatsNewPlace.Top, false, WhatsNewPlace.Top, false, false);
    private WhatsNewLayout layout = WhatsNewLayout.For(WhatsNewLayout.OpenWidth);

    /// <summary>Whether <see cref="layout"/> is applied: a page that was made ahead is not laid out a second time.</summary>
    private bool isLaidOut;

    /// <summary>The small tile under the mouse or with the keyboard; -1 for none.</summary>
    private int pointedTile = -1;

    /// <summary>How long the arrow has winked, in milliseconds.</summary>
    private double winkTime;

    /// <summary>Whether the pictures may run at all: the window is seen and somebody is there.</summary>
    private bool awake;

    /// <summary>Makes a version's page.</summary>
    /// <param name="page">The version with its pictures, in <paramref name="language"/>.</param>
    /// <param name="older">The version the end of the page leads to, in the same language; <see langword="null"/> for the oldest one.</param>
    /// <param name="language">The language it is in: everything it says around the version's own words.</param>
    /// <param name="updatedToday">Whether this PC got the version today.</param>
    /// <param name="animates">Whether Windows' animations are on.</param>
    /// <param name="pixelScale">The screen's pixels per DIP.</param>
    /// <param name="closed">Cancelled when the window closes, whether it still has this page or not (<see cref="ScenePictures"/>).</param>
    /// <exception cref="ArgumentNullException"><paramref name="page"/> or <paramref name="language"/> is <see langword="null"/>.</exception>
    internal WhatsNewPageView(WhatsNewPage page, WhatsNewRelease? older, UiLanguage language, bool updatedToday, bool animates, double pixelScale, CancellationToken closed)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(language);
        release = page.Release;
        this.older = older;
        textLanguage = language;
        this.animates = animates;
        pictures = new ScenePictures(page.Pictures, pixelScale, closed);
        InitializeComponent();

        // Its own, not the window's: a page is made and measured while the window is still in the other language, and fades away beside
        // its successor when it is not any more. With the window's, a Chinese page would change its font on the way.
        AppController.ApplyTextLanguage(this, textLanguage);
        storyStyles = NotesStyles("StoryTextStyle");
        noteStyles = NotesStyles("NoteTextStyle");

        VersionText.Text = release.Version.ToString();
        InfoText.Text = WhatsNewText.Info(release, updatedToday, textLanguage);
        WinkText.Text = UiText.Translate("More details", textLanguage);
        AutomationProperties.SetName(WinkButton, WinkText.Text);
        AlsoTitle.Text = UiText.Translate("Also new", textLanguage);
        MakeTiles();
        WinkRow.Visibility = release.Features.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        MakeStories();
        MakeLastPart();
        MakeEnd();
    }

    /// <summary>A tile or "More details" was pressed: go down to a story (the number of its feature).</summary>
    internal event EventHandler<int>? TileChosen;

    /// <summary>The end of the page was pressed: on to the older version, or to the versions on GitHub.</summary>
    internal event EventHandler? EndChosen;

    /// <summary>The button beside a story was pressed.</summary>
    internal event EventHandler<WhatsNewFeature>? ActionChosen;

    /// <summary>A link in a text was pressed: a card of Settings (<see cref="WhatsNewCatalog.SettingsCard"/>) or a page on the web.</summary>
    internal event EventHandler<Uri>? LinkChosen;

    /// <summary>The user did something with the pictures: they are there, and the pictures may move again.</summary>
    internal event EventHandler? Used;

    /// <summary>Something on the page began to move and wants to be told of the time (<see cref="Advance"/>).</summary>
    internal event EventHandler? ClockNeeded;

    /// <summary>The version it shows.</summary>
    internal WhatsNewRelease Release => release;

    /// <summary>Whether anything on the page moves now.</summary>
    internal bool NeedsClock => awake && (Winks || Players.Any(player => player.NeedsClock));

    /// <summary>
    /// Completes once the pictures of the first screen show, for a window that waits with coming up: the tiles', and that of the
    /// first story, whose upper part stands under them. Without them their places would be empty for a moment. Asked for once the
    /// page is laid out: before that nothing knows how large a picture is needed. Never faults.
    /// </summary>
    internal Task FirstScreenReady => Task.WhenAll([.. tiles.Select(tile => tile.Player.Ready), .. stories.Take(1).Select(story => story.Player.Ready)]);

    /// <summary>
    /// Completes once every picture shows that was asked for until now (<see cref="PrepareNear"/>): for a page that takes the place of
    /// another one in the middle of it, where the pictures of its first screen are not the ones that count. Never faults.
    /// </summary>
    internal Task PicturesReady => Task.WhenAll([.. Players.Select(player => player.Ready)]);

    /// <summary>
    /// Where the pictures of each player are, for the same version's page in another language (<see cref="GoOn"/>). Of no use for any other
    /// page, whose players are others.
    /// </summary>
    internal IReadOnlyList<PictureMoment> Moments => [.. Players.Select(player => player.Moment)];

    /// <summary>Whether the arrow winks: it is seen, and Windows' animations are on.</summary>
    private bool Winks => animates && release.Features.Count > 0 && WinkRow.Opacity > 0.02;

    /// <summary>All players of the page, the tiles' first.</summary>
    private IEnumerable<ScenePlayer> Players => tiles.Select(tile => tile.Player).Concat(stories.Select(story => story.Player));

    /// <summary>Lays the page out for the window's width.</summary>
    /// <param name="layout">The sizes.</param>
    internal void Apply(WhatsNewLayout layout)
    {
        if (isLaidOut && layout == this.layout)
        {
            return;
        }

        isLaidOut = true;
        this.layout = layout;
        ApplyTiles();
        foreach (var story in stories)
        {
            ApplyStory(story);
        }

        ApplyLastPart();
    }

    /// <summary>
    /// Where each story begins and where the last part does, from the top of what scrolls: what <see cref="WhatsNewPlace.Find"/>
    /// needs. Added up from the layout, never asked of <c>TransformToVisual</c>, whose answer is a frame old while the page scrolls.
    /// </summary>
    /// <returns>The stories' tops in order, and the last part's.</returns>
    internal (double[] Stories, double Last) Tops()
    {
        double page = Page.ActualOffset.Y;
        return ([.. stories.Select(story => page + Stories.ActualOffset.Y + story.Row.ActualOffset.Y)], page + LastPart.ActualOffset.Y);
    }

    /// <summary>How far to scroll for a stop of the page.</summary>
    /// <param name="stop"><see cref="WhatsNewPlace.Top"/>, a story's number, or the number of stories for the last part.</param>
    /// <returns>The scroll position; the scroller itself stops at the page's end.</returns>
    internal double OffsetOf(int stop)
    {
        if (stop <= WhatsNewPlace.Top)
        {
            return 0;
        }

        var (tops, last) = Tops();
        return Math.Max(0, stop < tops.Length ? tops[stop] - AboveStory : last - AboveLast);
    }

    /// <summary>Lets the pictures play that belong to the place, and rests all others.</summary>
    /// <param name="place">Where the page is.</param>
    /// <param name="offset">How far it is scrolled: the arrow goes away with the first turns of the wheel.</param>
    internal void Follow(WhatsNewPlace place, double offset)
    {
        this.place = place;
        WinkRow.Opacity = Math.Clamp(1 - ((offset - 40) / 160), 0, 1);

        // An arrow that is as good as gone must not take a click meant for the tile or story it lies between.
        WinkButton.IsHitTestVisible = WinkRow.Opacity > 0.3;
        Run();
    }

    /// <summary>
    /// Makes the pictures of every player that is in the window's view or a window's height away from it, so that they are there
    /// when it comes into view.
    /// </summary>
    /// <param name="offset">How far the page is scrolled.</param>
    /// <param name="viewport">How much of it shows.</param>
    internal void PrepareNear(double offset, double viewport)
    {
        if (offset < viewport * 2)
        {
            foreach (var tile in tiles)
            {
                tile.Player.Prepare();
            }
        }

        double top = Page.ActualOffset.Y + Stories.ActualOffset.Y;
        foreach (var story in stories)
        {
            double begins = top + story.Row.ActualOffset.Y;
            if (begins < offset + (viewport * 2) && begins + story.Row.ActualHeight > offset - viewport)
            {
                story.Player.Prepare();
            }
        }
    }

    /// <summary>Lets the pictures move, or rests all of them at their telling moments (nobody is there, or the window is not seen).</summary>
    /// <param name="awake">Whether they may.</param>
    internal void SetAwake(bool awake)
    {
        if (this.awake != awake)
        {
            this.awake = awake;
            Run();
        }
    }

    /// <summary>Lets time pass for everything that moves.</summary>
    /// <param name="milliseconds">How much.</param>
    internal void Advance(double milliseconds)
    {
        foreach (var player in Players)
        {
            player.Advance(milliseconds);
        }

        if (Winks)
        {
            winkTime += milliseconds;
            var (down, height, opacity) = SceneMotion.WinkAt(winkTime);
            Wink.TranslateY = down;
            Wink.ScaleY = height;
            WinkIcon.Opacity = opacity;
        }
    }

    /// <summary>← and →: the picture before or after, of the story the page is at, or of the big tile at the top.</summary>
    /// <param name="direction">Negative for the one before.</param>
    internal void Step(int direction)
    {
        var player = place.Story >= 0 && place.Story < stories.Count ? stories[place.Story].Player : tiles.Count > 0 ? tiles[0].Player : null;
        player?.Step(direction);
    }

    /// <summary>Shows how far the wheel has pulled at an end of the page: the page gives, and at its lower end the ring fills.</summary>
    /// <param name="pull">-1 (up, to the newer version) to 1 (down, to the older one).</param>
    internal void Pull(double pull)
    {
        Give.Y = -pull * MostGive;
        double share = Math.Clamp(pull, 0, 1);

        // A dash without a length would still draw its two round ends, as a dot at the top.
        RingFill.Opacity = share > 0.01 ? 1 : 0;
        RingFill.StrokeDashArray = [share * RingLength, RingLength * 2];
    }

    /// <summary>
    /// Has its pictures go on where those of the same version's page in another language are. Before they are asked for, that brings the right
    /// ones; once the page shows and its place is known (<see cref="Follow"/>), the very moment.
    /// </summary>
    /// <param name="moments">What that page's <see cref="Moments"/> say.</param>
    internal void GoOn(IReadOnlyList<PictureMoment> moments)
    {
        foreach (var (player, moment) in Players.Zip(moments))
        {
            player.GoOn(moment);
        }
    }

    /// <summary>Asks for all pictures in the size they are drawn at now.</summary>
    /// <param name="pixelScale">The screen's pixels per DIP.</param>
    internal void Sharpen(double pixelScale)
    {
        pictures.PixelScale = pixelScale;
        pictures.Forget();
        foreach (var player in Players)
        {
            player.Sharpen();
        }
    }

    /// <summary>The window closes: whatever a picture of the page is still doing ends without touching it (<see cref="ScenePlayer.GiveUp"/>).</summary>
    internal void GiveUp()
    {
        foreach (var player in Players)
        {
            player.GiveUp();
        }
    }

    /// <summary>Lets exactly those players run that the place, the mouse and the window allow.</summary>
    private void Run()
    {
        for (int i = 0; i < tiles.Count; i++)
        {
            Set(tiles[i].Player, i == 0 ? place.BigTilePlays : place.TilesInSight && i == pointedTile);
        }

        for (int i = 0; i < stories.Count; i++)
        {
            Set(stories[i].Player, i == place.PlayingStory);
        }

        if (NeedsClock)
        {
            ClockNeeded?.Invoke(this, EventArgs.Empty);
        }

        void Set(ScenePlayer player, bool plays)
        {
            if (plays && awake)
            {
                player.Play();
            }
            else
            {
                player.Rest();
            }
        }
    }

    /// <summary>Makes a tile for each of the first features.</summary>
    private void MakeTiles()
    {
        int count = WhatsNewLayout.TileCount(release.Features.Count);
        for (int i = 0; i < count; i++)
        {
            tiles.Add(MakeTile(release.Features[i], i));
            Tiles.Children.Add(tiles[i].Whole);
        }
    }

    /// <summary>Makes one tile: a button as large as the tile, and on it the picture and the words, which let every click through.</summary>
    /// <param name="feature">Its feature.</param>
    /// <param name="index">Its number; 0 is the big one, with all pictures of its feature and the buttons to go through them.</param>
    /// <returns>The tile; it gets its place in <see cref="ApplyTiles"/>.</returns>
    private Tile MakeTile(WhatsNewFeature feature, int index)
    {
        bool big = index == 0;
        var button = new Button { Style = (Style)Resources["TileButtonStyle"] };
        AutomationProperties.SetName(button, feature.Title);
        AutomationProperties.SetHelpText(button, feature.Summary);
        button.Click += (_, _) => TileChosen?.Invoke(this, index);

        var player = new ScenePlayer();
        player.Load(big ? feature.Scenes : [feature.Scenes[0]], pictures, big ? ScenePlayerKind.BigTile : ScenePlayerKind.Tile, animates, textLanguage);
        player.Used += (_, _) => Used?.Invoke(this, EventArgs.Empty);

        // The button says these words to a screen reader already.
        var title = new TextBlock { Text = feature.Title, Style = (Style)Resources[big ? "StoryTitleStyle" : "TileTitleStyle"] };
        var summary = new TextBlock { Text = feature.Summary, Style = (Style)Resources[big ? "BigTileTextStyle" : "TileTextStyle"] };
        AutomationProperties.SetAccessibilityView(title, AccessibilityView.Raw);
        AutomationProperties.SetAccessibilityView(summary, AccessibilityView.Raw);
        var words = new StackPanel { IsHitTestVisible = false, Spacing = big ? 0 : 1 };
        words.Children.Add(title);
        words.Children.Add(summary);

        var face = new Grid { Style = (Style)Resources["TileFaceStyle"] };
        face.Children.Add(player);
        face.Children.Add(words);
        var whole = new Grid();
        whole.Children.Add(button);
        whole.Children.Add(face);
        if (!big)
        {
            // A small tile plays while the mouse is on it or the keyboard has come to it. Leaving counts only for the tile it is
            // on: between two neighbors, WinUI may tell of the new one first.
            button.PointerEntered += (_, _) => Point(index);
            button.PointerExited += (_, _) => Leave(index);
            button.GotFocus += (_, _) =>
            {
                if (button.FocusState == FocusState.Keyboard)
                {
                    Point(index);
                }
            };
            button.LostFocus += (_, _) => Leave(index);
        }

        return new Tile(whole, face, player, words);
    }

    /// <summary>The mouse or the keyboard came to a small tile: it plays.</summary>
    /// <param name="tile">The tile's number; -1 for none.</param>
    private void Point(int tile)
    {
        if (pointedTile != tile)
        {
            pointedTile = tile;
            Run();
        }
    }

    /// <summary>The mouse or the keyboard left a small tile: it rests, unless another one has taken its place already.</summary>
    /// <param name="tile">The tile's number.</param>
    private void Leave(int tile)
    {
        if (pointedTile == tile)
        {
            Point(-1);
        }
    }

    /// <summary>Puts the tiles into their places and gives picture and words their room.</summary>
    private void ApplyTiles()
    {
        var places = WhatsNewLayout.Places(tiles.Count, layout.TilesAreStacked);
        Tiles.ColumnDefinitions.Clear();
        Tiles.RowDefinitions.Clear();
        if (places.Count == 0)
        {
            return;
        }

        for (int i = 0; i < (layout.TilesAreStacked ? 2 : 3); i++)
        {
            bool big = i == 0 && !layout.TilesAreStacked && tiles.Count > 1;
            Tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = big ? new GridLength(layout.BigTileWidth) : new GridLength(1, GridUnitType.Star) });
        }

        // Rows grow with their words (a larger text size in Windows' settings, a long word in Russian) and never cut one off.
        int rows = places.Max(place => place.Row + place.Rows);
        for (int i = 0; i < rows; i++)
        {
            double height = i == 0 && layout.TilesAreStacked ? layout.BigTileAloneHeight : layout.TileRowHeight;
            Tiles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = height });
        }

        for (int i = 0; i < places.Count; i++)
        {
            Grid.SetRow(tiles[i].Whole, places[i].Row);
            Grid.SetColumn(tiles[i].Whole, places[i].Column);
            Grid.SetRowSpan(tiles[i].Whole, places[i].Rows);
            Grid.SetColumnSpan(tiles[i].Whole, places[i].Columns);
            Arrange(tiles[i], places[i]);
        }
    }

    /// <summary>Gives the picture and the words of a tile their room.</summary>
    /// <param name="tile">The tile.</param>
    /// <param name="place">Its place and shape.</param>
    private void Arrange(Tile tile, TilePlace place)
    {
        tile.Face.RowDefinitions.Clear();
        tile.Face.ColumnDefinitions.Clear();
        var rest = new GridLength(1, GridUnitType.Star);
        var picture = layout.TilePicture(place);
        if (place.Shape == TileShape.Wide)
        {
            tile.Face.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(picture.Width) });
            tile.Face.ColumnDefinitions.Add(new ColumnDefinition { Width = rest });
            Grid.SetRow(tile.Words, 0);
            Grid.SetColumn(tile.Words, 1);
            tile.Words.VerticalAlignment = VerticalAlignment.Center;
            tile.Words.Margin = new Thickness(20, 14, 20, 14);
            return;
        }

        Grid.SetRow(tile.Words, 1);
        Grid.SetColumn(tile.Words, 0);
        tile.Words.VerticalAlignment = VerticalAlignment.Top;
        bool big = place.Shape == TileShape.Big;
        tile.Words.Margin = big ? new Thickness(20, 2, 20, 14) : new Thickness(14, 10, 14, 11);
        if (!big && place.Rows == 1)
        {
            // Of one height in every tile of the row, also where the words of one of them need more.
            tile.Face.RowDefinitions.Add(new RowDefinition { Height = new GridLength(picture.Height) });
            tile.Face.RowDefinitions.Add(new RowDefinition { Height = rest, MinHeight = layout.TileRowHeight - WhatsNewLayout.TileEdges - picture.Height });
            return;
        }

        tile.Face.RowDefinitions.Add(new RowDefinition { Height = rest, MinHeight = picture.Height + (big ? WhatsNewLayout.PictureLine : 0) });
        tile.Face.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = WhatsNewLayout.BigWords });
    }

    /// <summary>Makes a story for each feature.</summary>
    private void MakeStories()
    {
        foreach (var feature in release.Features)
        {
            var player = new ScenePlayer();
            player.Load(feature.Scenes, pictures, ScenePlayerKind.Story, animates, textLanguage);
            player.Used += (_, _) => Used?.Invoke(this, EventArgs.Empty);

            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var title = new TextBlock { Text = feature.Title, Style = (Style)Resources["StoryTitleStyle"] };
            AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level2);
            words.Children.Add(title);
            var text = new StackPanel { Margin = new Thickness(0, 7, 0, 0), Spacing = 8 };
            MarkdownRenderer.Append(text, MarkdownParser.Parse(feature.Text), storyStyles, OpenLink);
            words.Children.Add(text);
            if (ActionName(feature) is { } action)
            {
                var button = new Button { Content = action, Margin = new Thickness(0, 14, 0, 0) };
                button.Click += (_, _) => ActionChosen?.Invoke(this, feature);
                words.Children.Add(button);
            }

            var row = new Grid { ColumnSpacing = WhatsNewLayout.StoryGap };
            row.Children.Add(player);
            row.Children.Add(words);
            Stories.Children.Add(row);
            stories.Add(new Story(row, player, words, stories.Count % 2 == 1));
        }
    }

    /// <summary>Puts a story's picture beside its words, on alternating sides, or above them.</summary>
    /// <param name="story">The story.</param>
    private void ApplyStory(Story story)
    {
        story.Row.ColumnDefinitions.Clear();
        story.Row.RowDefinitions.Clear();
        story.Player.PictureHeight = layout.PictureHeight;
        if (layout.StoriesAreStacked)
        {
            story.Row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            story.Row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetColumn(story.Player, 0);
            Grid.SetColumn(story.Words, 0);
            Grid.SetRow(story.Words, 1);
            story.Words.Margin = new Thickness(0, 6, 0, 10);
            return;
        }

        var picture = new ColumnDefinition { Width = new GridLength(layout.PictureWidth) };
        var words = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
        story.Row.ColumnDefinitions.Add(story.IsFlipped ? words : picture);
        story.Row.ColumnDefinitions.Add(story.IsFlipped ? picture : words);
        Grid.SetColumn(story.Player, story.IsFlipped ? 1 : 0);
        Grid.SetColumn(story.Words, story.IsFlipped ? 0 : 1);
        Grid.SetRow(story.Words, 0);

        // Centered on the picture, not on the picture with the line under it.
        story.Words.Margin = new Thickness(0, 0, 0, 30);
    }

    /// <summary>What the button beside a story says.</summary>
    /// <param name="feature">The feature.</param>
    /// <returns>The words; <see langword="null"/> for a feature without a button.</returns>
    private string? ActionName(WhatsNewFeature feature) => feature.Action switch
    {
        WhatsNewAction.Panel => UiText.Translate("Open the panel", textLanguage),
        WhatsNewAction.Settings when feature.Card is not null => UiText.Translate("Show in Settings", textLanguage),
        WhatsNewAction.Settings => UiText.Translate("Open Settings", textLanguage),
        _ => null,
    };

    /// <summary>Makes the smaller news and the groups of fixes; they get their columns in <see cref="ApplyLastPart"/>.</summary>
    private void MakeLastPart()
    {
        AlsoCard.Visibility = release.Also.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var note in release.Also)
        {
            var one = new StackPanel { Spacing = 2 };
            one.Children.Add(new TextBlock { Text = note.Title, Style = (Style)Resources["GroupTitleStyle"], FontSize = 13 });
            MarkdownRenderer.Append(one, MarkdownParser.Parse(note.Text), noteStyles, OpenLink);
            AlsoNotes.Children.Add(one);
        }

        FixColumns.Visibility = release.Fixes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var group in release.Fixes)
        {
            var mark = new FontIcon { Style = (Style)Resources["FixedMarkStyle"], VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetAccessibilityView(mark, AccessibilityView.Raw);
            var title = new TextBlock { Text = WhatsNewText.FixesHeading(group.Area, textLanguage), Style = (Style)Resources["GroupTitleStyle"] };
            AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level2);
            var count = new TextBlock { Text = $"{group.Lines.Count:N0}", Style = (Style)Resources["GroupCountStyle"], VerticalAlignment = VerticalAlignment.Center };
            var head = new Grid { ColumnSpacing = 9, Margin = new Thickness(0, 0, 0, 1) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(title, 1);
            Grid.SetColumn(count, 2);
            head.Children.Add(mark);
            head.Children.Add(title);
            head.Children.Add(count);

            var one = new StackPanel { Spacing = 6 };
            one.Children.Add(head);
            foreach (string line in group.Lines)
            {
                MarkdownRenderer.Append(one, MarkdownParser.Parse(line), noteStyles, OpenLink);
            }

            fixes.Add(new Border { Style = (Style)Resources["GroupStyle"], Child = one });
        }
    }

    /// <summary>Gives the smaller news and the groups of fixes as many columns as the page has room for.</summary>
    private void ApplyLastPart()
    {
        // Side by side while each has a readable width: a line across the whole window is hard to follow with the eye.
        int columns = Math.Clamp((int)(layout.ContentWidth / NarrowestGroup), 1, Math.Max(1, AlsoNotes.Children.Count));
        AlsoNotes.ColumnDefinitions.Clear();
        AlsoNotes.RowDefinitions.Clear();
        for (int i = 0; i < columns; i++)
        {
            AlsoNotes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        for (int i = 0; i < AlsoNotes.Children.Count; i++)
        {
            if (i % columns == 0)
            {
                AlsoNotes.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            Grid.SetRow((FrameworkElement)AlsoNotes.Children[i], i / columns);
            Grid.SetColumn((FrameworkElement)AlsoNotes.Children[i], i % columns);
        }

        bool two = fixes.Count > 1 && layout.ContentWidth >= (2 * NarrowestGroup) + WhatsNewLayout.TileGap;
        int left = fixes.Count;
        if (two)
        {
            // Roughly how high each group gets, counted from its texts: nothing is laid out yet, and only the balance matters.
            double room = ((layout.ContentWidth - WhatsNewLayout.TileGap) / 2) - 34;
            left = WhatsNewLayout.FirstColumn([.. release.Fixes.Select(group => 50 + group.Lines.Sum(line => 6 + (18 * Math.Ceiling(line.Length * 6.6 / room))))]);
        }

        FixColumns.ColumnSpacing = two ? WhatsNewLayout.TileGap : 0;
        RightColumn.Width = two ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        if (LeftFixes.Children.Count == left && LeftFixes.Children.Count + RightFixes.Children.Count == fixes.Count)
        {
            return;
        }

        // An element has one parent: both columns let go of all groups before either takes them.
        LeftFixes.Children.Clear();
        RightFixes.Children.Clear();
        for (int i = 0; i < fixes.Count; i++)
        {
            (i < left ? LeftFixes : RightFixes).Children.Add(fixes[i]);
        }
    }

    /// <summary>Words the page's end: the version it leads to with its first features, or where the older ones are.</summary>
    private void MakeEnd()
    {
        if (older is not null)
        {
            EndTitle.Text = UiText.Format($"Keep scrolling for {older.Version}", textLanguage);
            EndText.Text = UiText.JoinLine(" · ", older.Features.Take(3).Select(feature => feature.Title), textLanguage);
        }
        else
        {
            EndTitle.Text = UiText.Format($"That was {release.Version}", textLanguage);
            EndText.Text = UiText.Translate("Older versions are on GitHub.", textLanguage);
            RingIcon.Glyph = "\uE8A7";
        }

        EndText.Visibility = EndText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(EndButton, EndTitle.Text);
        AutomationProperties.SetHelpText(EndButton, EndText.Text);
    }

    /// <summary>The styles of a text with the notes' Markdown.</summary>
    /// <param name="text">The name of the text's style.</param>
    /// <returns>The styles; a link has no tooltip where it leads into Settings.</returns>
    private MarkdownStyles NotesStyles(string text)
    {
        var plain = (Style)Resources["PlainBorderStyle"];
        return new MarkdownStyles((Style)Resources[text], plain, plain, plain, plain, (FontFamily)Application.Current.Resources["MonoFontFamily"])
        {
            LinkTip = link => WhatsNewCatalog.SettingsCard(link) is null ? link.AbsoluteUri : null,
        };
    }

    /// <summary>A link of a text was pressed.</summary>
    /// <param name="link">Its address.</param>
    private void OpenLink(Uri link) => LinkChosen?.Invoke(this, link);

    /// <summary>"More details": down to the first story.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Nothing.</param>
    private void WinkButton_Click(object sender, RoutedEventArgs e) => TileChosen?.Invoke(this, 0);

    /// <summary>The end of the page was pressed.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Nothing.</param>
    private void EndButton_Click(object sender, RoutedEventArgs e) => EndChosen?.Invoke(this, EventArgs.Empty);

    /// <summary>A tile's elements.</summary>
    /// <param name="Whole">All of it.</param>
    /// <param name="Face">What lies on its button.</param>
    /// <param name="Player">Its pictures.</param>
    /// <param name="Words">Its title and summary.</param>
    private sealed record Tile(Grid Whole, Grid Face, ScenePlayer Player, StackPanel Words);

    /// <summary>A story's elements.</summary>
    /// <param name="Row">All of it.</param>
    /// <param name="Player">Its pictures.</param>
    /// <param name="Words">Its title, text and button.</param>
    /// <param name="IsFlipped">Whether the picture stands at the right: every second one, so that the eye goes down in a zigzag.</param>
    private sealed record Story(Grid Row, ScenePlayer Player, StackPanel Words, bool IsFlipped);
}
