using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Windows.Input;
using BetterClipboard.Windows.Interop;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// The looks for a place under dragged cards that takes a paste but no drop (CLAUDE.md §2.95), on real windows: what is found, how long it holds, and what makes it go.
/// The windows stand far outside every screen, where nobody sees them and no mouse gets; Windows answers there as everywhere.
/// </summary>
public sealed class DropPlaceFinderTests : IDisposable
{
    /// <summary>A place no screen reaches, and no other test's windows stand at: classes of tests run side by side.</summary>
    private const int Far = -26_000;

    /// <summary><c>WS_CHILD | WS_VISIBLE</c>.</summary>
    private const uint Child = 0x50000000;

    /// <summary><c>WS_POPUP | WS_VISIBLE</c>.</summary>
    private const uint Shown = 0x90000000;

    /// <summary><c>WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE</c>: in no list of windows, and never with the keyboard.</summary>
    private const uint Quiet = 0x08000080;

    /// <summary><c>ES_READONLY</c>.</summary>
    private const uint ReadOnly = 0x0800;

    /// <summary>The class of the plain windows here. Windows' own labels would do, but for the mouse, which goes through them.</summary>
    private const string PlainClass = "BC-TEST window";

    /// <summary>The class of a window XAML draws into, as File Explorer has them.</summary>
    private const string DrawnClass = "Microsoft.UI.Content.DesktopChildSiteBridge";

    /// <summary>The windows' thread, and the panel's in the looks: the sign is shown and hidden there.</summary>
    private readonly MessageWindowThread thread = new("BC-TEST finder", messageOnly: false, sta: true);

    /// <summary>Makes the class of the plain windows.</summary>
    public DropPlaceFinderTests() => Register(PlainClass);

    /// <summary>Takes the windows down with their thread.</summary>
    public void Dispose() => thread.Dispose();

    /// <summary>
    /// A field is found by the first look, as large as it is to see, and stays the same object for every look at it, so the sign is put up once. Beside it there is none, and
    /// the window there is still told of: the end of the drag asks for it.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public Task AField_IsFoundOnce_AndHeldWhileThePointerIsInIt() => thread.InvokeAsync(() =>
    {
        nint window = Make(PlainClass, Shown, 0, Far, Far, 300, 200, Quiet);
        nint field = Make("Edit", Child, window, 20, 30, 100, 20);
        var finder = Finder();
        var place = finder.Look(At(30, 40), sign: null);
        Assert.Equal(new DropPlace(DropPlaceKind.TextBox, window, field, new ScreenRect(Far + 20, Far + 30, Far + 120, Far + 50)), place! with { Buttons = place.Buttons });
        Assert.False(place.IsDrawn);
        Assert.Same(place, finder.Look(At(119, 49), sign: null));
        Assert.Same(place, finder.Place);
        Assert.Equal(window, finder.Under);
        Assert.False(finder.AwaitsAnswer);

        Assert.Null(finder.Look(At(120, 40), sign: null));
        Assert.Null(finder.Place);
        Assert.Equal(window, finder.Under);
        Assert.Null(finder.Look(new ScreenPoint(Far - 50, Far), sign: null));
        Assert.Equal(0, finder.Under);
        return true;
    });

    /// <summary>
    /// The sign stands over the place it belongs to, and Windows' own answer would be the sign. It hides nothing from the next look, and is taken away by the first one
    /// that finds the pointer elsewhere.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public Task TheSignOverThePlace_IsLookedThrough_AndGoesWithIt() => thread.InvokeAsync(() =>
    {
        nint window = Make(PlainClass, Shown, 0, Far, Far, 300, 200, Quiet);
        Make("Edit", Child, window, 20, 30, 100, 20);
        using var sign = new DropSign("BC-TEST here");
        var finder = Finder();
        var place = finder.Look(At(30, 40), sign);
        sign.Cover(place!.Area);
        Assert.True(IsWindowVisible(sign.Handle));
        Assert.Same(place, finder.Look(At(60, 40), sign));
        Assert.True(IsWindowVisible(sign.Handle));

        Assert.Null(finder.Look(At(200, 100), sign));
        Assert.False(IsWindowVisible(sign.Handle));
        return true;
    });

    /// <summary>
    /// A window that comes over the place, a notification or a dialog, ends it: the cards would be let go on that. The same holds for the last question before the
    /// click (<see cref="DropPlaceFinder.IsAt"/>).
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public Task AWindowOverThePlace_EndsIt() => thread.InvokeAsync(() =>
    {
        nint window = Make(PlainClass, Shown, 0, Far, Far, 300, 200, Quiet);
        Make("Edit", Child, window, 20, 30, 100, 20);
        var finder = Finder();
        var place = finder.Look(At(30, 40), sign: null)!;
        Assert.True(DropPlaceFinder.IsAt(place, At(30, 40)));
        Assert.False(DropPlaceFinder.IsAt(place, At(200, 40)));

        nint over = Make(PlainClass, Shown, 0, Far + 25, Far, 50, 200, Quiet);
        SetWindowPos(over, 0, 0, 0, 0, 0, 0x0013);
        Assert.False(DropPlaceFinder.IsAt(place, At(30, 40)));
        Assert.Null(finder.Look(At(30, 40), sign: null));
        Assert.Equal(over, finder.Under);

        // Beside it the field is still there, and found anew.
        Assert.Equal(place.Area, finder.Look(At(100, 40), sign: null)?.Area);
        return true;
    });

    /// <summary>
    /// What takes no paste is no place: a locked field, a label, a kind these cards are of no use for, a window that waits behind a dialog of its own, and in the app itself
    /// every window of BetterClipboard's.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public Task WhereAPasteWouldNotGo_ThereIsNoPlace() => thread.InvokeAsync(() =>
    {
        nint window = Make(PlainClass, Shown, 0, Far, Far, 300, 200, Quiet);
        Make("Edit", Child, window, 20, 30, 100, 20);
        Make("Edit", Child | ReadOnly, window, 20, 60, 100, 20);
        Make("Button", Child, window, 20, 90, 100, 20);
        Assert.Null(Finder().Look(At(30, 70), sign: null));
        Assert.Null(Finder().Look(At(30, 100), sign: null));

        var useless = Finder(takes: kind => kind != DropPlaceKind.TextBox);
        Assert.Null(useless.Look(At(30, 40), sign: null));
        Assert.Equal(window, useless.Under);

        var ours = new DropPlaceFinder(_ => true);
        Assert.Null(ours.Look(At(30, 40), sign: null));
        Assert.Equal(window, ours.Under);

        // A console with its properties open: Windows blocks it, and gives neither a click nor a key to it.
        Register("ConsoleWindowClass");
        nint console = Make("ConsoleWindowClass", Shown, 0, Far + 400, Far, 200, 100, Quiet);
        var finder = Finder();
        Assert.Equal(DropPlaceKind.Console, finder.Look(At(450, 50), sign: null)?.Kind);
        EnableWindow(console, false);
        Assert.Null(Finder().Look(At(450, 50), sign: null));
        return true;
    });

    /// <summary>
    /// A program that is busy when the cards come over it is asked again, and its field is found at one of the next looks. One that goes on saying nothing holds the panel's thread
    /// three times and is left alone for the rest of the drag.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task ABusyProgram_IsAskedAgain_ASilentOneIsNot()
    {
        using var program = new MessageWindowThread("BC-TEST busy", messageOnly: false);
        await program.InvokeAsync(() => Make("Edit", Child, Make(PlainClass, Shown, 0, Far, Far, 300, 200, Quiet), 20, 30, 100, 20));

        using (var done = new ManualResetEventSlim())
        {
            var working = program.InvokeAsync(() => done.Wait(TimeSpan.FromSeconds(20)));
            var finder = Finder();
            Assert.Null(finder.Look(At(30, 40), sign: null));
            Assert.Null(finder.Look(At(31, 40), sign: null));
            done.Set();
            await working;
            Assert.Equal(DropPlaceKind.TextBox, finder.Look(At(32, 40), sign: null)?.Kind);
        }

        using (var done = new ManualResetEventSlim())
        {
            var working = program.InvokeAsync(() => done.Wait(TimeSpan.FromSeconds(20)));
            var finder = Finder();
            for (int look = 0; look < 3; look++)
            {
                Assert.Null(finder.Look(At(30 + look, 40), sign: null));
            }

            // Ten more questions would take half a second.
            long began = Stopwatch.GetTimestamp();
            for (int look = 0; look < 10; look++)
            {
                Assert.Null(finder.Look(At(40 + look, 40), sign: null));
            }

            Assert.InRange(Stopwatch.GetElapsedTime(began), TimeSpan.Zero, TimeSpan.FromMilliseconds(250));
            done.Set();
            await working;
            Assert.Null(finder.Look(At(60, 40), sign: null));
        }
    }

    /// <summary>
    /// A window that draws its fields has none until it has answered, and says so: cards let go meanwhile wait for the answer instead of being given up. Once it is there,
    /// the field is found, and a spot without one is known to be none.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task AWindowThatDrawsItsFields_IsWaitedForUntilItAnswers()
    {
        using var answer = new ManualResetEventSlim();
        var asked = new ConcurrentQueue<nint>();
        var fields = new DrawnFields(
            window =>
            {
                asked.Enqueue(window);
                answer.Wait(TimeSpan.FromSeconds(20));
                return [new DrawnField(new ScreenRect(Far + 20, Far + 30, Far + 120, Far + 50), [])];
            },
            () => Stopwatch.GetElapsedTime(0));
        var (window, drawing, finder) = await thread.InvokeAsync(() =>
        {
            Register(DrawnClass);
            nint top = Make(PlainClass, Shown, 0, Far, Far, 300, 200, Quiet);
            nint site = Make(DrawnClass, Child, top, 0, 0, 300, 200);

            // XAML's innermost window only takes the mouse.
            Make(PlainClass, Child, site, 0, 0, 300, 200);
            var made = Finder(fields: fields);
            Assert.Null(made.Look(At(30, 40), sign: null));
            Assert.True(made.AwaitsAnswer);
            return (top, site, made);
        });

        answer.Set();
        Assert.True(SpinWait.SpinUntil(() => fields.HasAnswered(drawing), TimeSpan.FromSeconds(20)), "The window's answer never came.");
        await thread.InvokeAsync(() =>
        {
            var place = finder.Look(At(30, 40), sign: null);
            Assert.Equal((DropPlaceKind.TextBox, window, drawing), (place!.Kind, place.Window, place.Control));

            // Its keyboard is waited for after the click.
            Assert.True(place.IsDrawn);
            Assert.False(finder.AwaitsAnswer);
            Assert.True(DropPlaceFinder.IsAt(place, At(30, 40)));

            Assert.Null(finder.Look(At(30, 100), sign: null));
            Assert.False(finder.AwaitsAnswer);
            return true;
        });
        Assert.Equal([drawing], asked);
    }

    /// <summary>
    /// Cards thrown over a window that draws its fields, and is busy: its answer comes long after the hand has gone on, and the field it tells of gets them. The wait once ended at the very
    /// moment the answer came, without a look at it: so it comes in the pause between two looks here.
    /// </summary>
    /// <param name="after">When the window answers, in milliseconds after the release.</param>
    /// <returns>A task completing when done.</returns>
    [Theory]
    [InlineData(0)]
    [InlineData(250)]
    [InlineData(600)]
    public async Task ALateAnswer_IsStillLookedAt(int after)
    {
        using var answer = new ManualResetEventSlim();
        var fields = new DrawnFields(
            _ =>
            {
                answer.Wait(TimeSpan.FromSeconds(20));
                return [new DrawnField(new ScreenRect(Far + 20, Far + 30, Far + 120, Far + 50), [])];
            },
            () => Stopwatch.GetElapsedTime(0));
        var (finder, _) = await DrawnWindowAsync(fields);
        long began = Stopwatch.GetTimestamp();
        Task? answering = null;
        var place = await finder.WaitForPlaceAsync(At(30, 40), () => true, cursor: () =>
        {
            // Asked right before a look, which is over long before the answer comes; the next one is ten milliseconds away.
            if (answering is null && Stopwatch.GetElapsedTime(began).TotalMilliseconds >= after)
            {
                answering = Task.Run(() =>
                {
                    PreciseDelay.Wait(TimeSpan.FromMilliseconds(4));
                    answer.Set();
                });
            }

            return At(250, 150);
        });
        Assert.Equal(new ScreenRect(Far + 20, Far + 30, Far + 120, Far + 50), place?.Area);
    }

    /// <summary>
    /// Nothing is waited for that cannot come: a window that has answered and has no field there, when the hand has gone on; one that never answers, after its second; cards without a
    /// text; and a panel that is in another use by now.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task WhereNoPlaceWillCome_TheWaitEnds()
    {
        var gone = () => (ScreenPoint?)At(250, 150);
        var known = new DrawnFields(_ => [], () => Stopwatch.GetElapsedTime(0));
        var (answered, drawing) = await DrawnWindowAsync(known);
        Assert.True(SpinWait.SpinUntil(() => known.HasAnswered(drawing), TimeSpan.FromSeconds(20)), "The window's answer never came.");
        long began = Stopwatch.GetTimestamp();
        Assert.Null(await answered.WaitForPlaceAsync(At(30, 40), () => true, gone));
        var atOnce = Stopwatch.GetElapsedTime(began);

        using var never = new ManualResetEventSlim();
        var (silent, _) = await DrawnWindowAsync(new DrawnFields(_ => { never.Wait(TimeSpan.FromSeconds(20)); return []; }, () => Stopwatch.GetElapsedTime(0)));
        var nobody = silent.WaitForPlaceAsync(At(30, 40), () => false, gone);
        Assert.True(nobody.IsCompleted);
        Assert.Null(await nobody);
        began = Stopwatch.GetTimestamp();
        Assert.Null(await silent.WaitForPlaceAsync(At(30, 40), () => true, gone));
        var second = Stopwatch.GetElapsedTime(began);
        never.Set();
        Assert.InRange(second, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(10));
        Assert.True(atOnce < second, $"An answered window was waited for {atOnce}.");

        var (files, _) = await DrawnWindowAsync(new DrawnFields(_ => [], () => TimeSpan.Zero), takes: _ => false);
        Assert.Null(await files.WaitForPlaceAsync(At(30, 40), NobodyIsAsked, gone));
    }

    /// <summary>What must not be asked where no wait is worth anything.</summary>
    /// <returns>Nothing.</returns>
    /// <exception cref="InvalidOperationException">Always.</exception>
    private static bool NobodyIsAsked() => throw new InvalidOperationException("BC-TEST: nobody has to be asked.");

    /// <summary>
    /// A field nobody can see from outside is told by the text pointer, and only after a real move of the mouse. Notepad's own search box still showed the drag's pointer long after the
    /// release and the right one only then (live check of 2026-12-26): so the mouse is moved first, whatever the pointer shows, once.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task AFieldNobodySees_IsToldByThePointer_OnceTheMouseHasMoved()
    {
        int moves = 0;
        var (finder, window) = await PlainWindowAsync(showsText: () => moves > 0, nudge: () => moves++);
        long began = Stopwatch.GetTimestamp();
        var place = await finder.WaitForPlaceAsync(At(30, 40), () => true, () => At(33, 38));
        Assert.True(Stopwatch.GetElapsedTime(began) >= TimeSpan.FromMilliseconds(35), "The pointer was believed at once.");
        Assert.Equal((DropPlaceKind.TextBox, window, window, true), (place!.Kind, place.Window, place.Control, place.IsToldByPointer));
        Assert.Equal(new ScreenRect(Far + 30, Far + 40, Far + 31, Far + 41), place.Area);
        Assert.Equal(1, moves);
    }

    /// <summary>
    /// A text pointer left over from the last visit is not believed: the Settings app showed that of its search box at its bare edge until the mouse moved, and the card was pasted there
    /// (live check of 2026-12-26).
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task ATextPointerThatAMoveTakesAway_IsNotBelieved()
    {
        int moves = 0;
        var (finder, _) = await PlainWindowAsync(showsText: () => moves == 0, nudge: () => moves++);
        Assert.Null(await finder.WaitForPlaceAsync(At(30, 40), () => true, () => At(30, 40)));
        Assert.Equal(1, moves);
    }

    /// <summary>
    /// Where the pointer's shape says nothing the mouse is left alone: in a browser, which shows the text pointer over every text of a page; over a locked field; and when the hand has gone
    /// on, for it is somewhere else then.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task WhereTheShapeSaysNothing_TheMouseIsLeftAlone()
    {
        int moves = 0;
        var (browser, _) = await PlainWindowAsync(() => true, () => moves++, program: "Chrome_WidgetWin_1", inside: PlainClass);
        Assert.Null(await browser.WaitForPlaceAsync(At(30, 40), () => true, () => At(30, 40)));

        var (page, _) = await PlainWindowAsync(() => true, () => moves++, inside: "Chrome_RenderWidgetHostHWND");
        Assert.Null(await page.WaitForPlaceAsync(At(30, 40), () => true, () => At(30, 40)));

        var (locked, _) = await PlainWindowAsync(() => true, () => moves++, inside: "Edit", style: ReadOnly);
        Assert.Null(await locked.WaitForPlaceAsync(At(30, 40), () => true, () => At(30, 40)));

        var (left, _) = await PlainWindowAsync(() => true, () => moves++);
        Assert.Null(await left.WaitForPlaceAsync(At(30, 40), () => true, () => At(30, 60)));
        Assert.Equal(0, moves);
    }

    /// <summary>A window that says nothing of a field, looked at once.</summary>
    /// <param name="showsText">Whether the pointer has the shape it has over text.</param>
    /// <param name="nudge">Moves the mouse.</param>
    /// <param name="program">The window's class.</param>
    /// <param name="inside">The class of a window that fills it; none by default.</param>
    /// <param name="style">Style bits of that one.</param>
    /// <returns>The finder after that look, and the window.</returns>
    private Task<(DropPlaceFinder Finder, nint Window)> PlainWindowAsync(
        Func<bool> showsText, Action nudge, string program = PlainClass, string? inside = null, uint style = 0) => thread.InvokeAsync(() =>
    {
        Register(program);
        nint top = Make(program, Shown, 0, Far, Far, 300, 200, Quiet);
        if (inside is not null)
        {
            if (inside != "Edit")
            {
                Register(inside);
            }

            Make(inside, Child | style, top, 0, 0, 300, 200);
        }

        SetWindowPos(top, 0, 0, 0, 0, 0, 0x0013);
        var finder = new DropPlaceFinder(kind => kind != DropPlaceKind.None, _ => true, new DrawnFields(_ => [], () => TimeSpan.Zero), showsText, nudge);
        Assert.Null(finder.Look(At(30, 40), sign: null));
        return (finder, top);
    });

    /// <summary>A place that was known when the cards were let go is there at once, unless something has come over it since.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task AKnownPlace_IsThereAtOnce()
    {
        var (finder, window) = await thread.InvokeAsync(() =>
        {
            nint top = Make(PlainClass, Shown, 0, Far, Far, 300, 200, Quiet);
            Make("Edit", Child, top, 20, 30, 100, 20);
            var made = Finder();
            Assert.NotNull(made.Look(At(30, 40), sign: null));
            return (made, top);
        });
        var known = finder.WaitForPlaceAsync(At(30, 40), () => false);
        Assert.True(known.IsCompleted);
        Assert.Same(finder.Place, await known);

        await thread.InvokeAsync(() => SetWindowPos(Make(PlainClass, Shown, 0, Far + 25, Far, 50, 200, Quiet), 0, 0, 0, 0, 0, 0x0013));
        Assert.Null(await finder.WaitForPlaceAsync(At(30, 40), () => true));
        Assert.NotEqual(0, window);
    }

    /// <summary>A window with a part that XAML draws, looked at once where a field may be.</summary>
    /// <param name="fields">What the window answers.</param>
    /// <param name="takes">Which kinds are of use; all by default.</param>
    /// <returns>The finder after that look, and the part.</returns>
    private Task<(DropPlaceFinder Finder, nint Drawing)> DrawnWindowAsync(DrawnFields fields, Func<DropPlaceKind, bool>? takes = null) => thread.InvokeAsync(() =>
    {
        Register(DrawnClass);
        nint site = Make(DrawnClass, Child, Make(PlainClass, Shown, 0, Far, Far, 300, 200, Quiet), 0, 0, 300, 200);
        var finder = Finder(takes, fields);
        Assert.Null(finder.Look(At(30, 40), sign: null));
        return (finder, site);
    });

    /// <summary>A finder that takes this test's own windows for another program's.</summary>
    /// <param name="takes">Which kinds are of use; all by default.</param>
    /// <param name="fields">What knows the drawn fields; one that knows of none by default.</param>
    /// <returns>The finder.</returns>
    private static DropPlaceFinder Finder(Func<DropPlaceKind, bool>? takes = null, DrawnFields? fields = null) =>
        new(takes ?? (kind => kind != DropPlaceKind.None), _ => true, fields ?? new DrawnFields(_ => [], () => TimeSpan.Zero));

    /// <summary>A place in the windows of these tests.</summary>
    /// <param name="x">From the left.</param>
    /// <param name="y">From the top.</param>
    /// <returns>The place.</returns>
    private static ScreenPoint At(int x, int y) => new(Far + x, Far + y);

    /// <summary>Makes a class of windows known to this process under the name another program uses for its own.</summary>
    /// <param name="name">The name.</param>
    private static void Register(string name)
    {
        nint text = Marshal.StringToHGlobalUni(name);
        try
        {
            var description = new NativeMethods.WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.WNDCLASSEXW>(),
                lpfnWndProc = NativeLibrary.GetExport(NativeLibrary.Load("user32.dll"), "DefWindowProcW"),
                lpszClassName = text,
            };

            // ERROR_CLASS_ALREADY_EXISTS: another test was here before.
            Assert.True(NativeMethods.RegisterClassEx(in description) != 0 || Marshal.GetLastPInvokeError() == 1410);
        }
        finally
        {
            Marshal.FreeHGlobal(text);
        }
    }

    /// <summary>Makes a window.</summary>
    /// <param name="className">Its class.</param>
    /// <param name="style">Its style bits.</param>
    /// <param name="parent">Its parent, or 0.</param>
    /// <param name="x">Left edge.</param>
    /// <param name="y">Top edge.</param>
    /// <param name="width">Width.</param>
    /// <param name="height">Height.</param>
    /// <param name="exStyle">Its extended style bits.</param>
    /// <returns>The window; its thread's end destroys it.</returns>
    private static nint Make(string className, uint style, nint parent, int x, int y, int width, int height, uint exStyle = 0)
    {
        nint window = CreateWindowEx(exStyle, className, "BC-TEST", style, x, y, width, height, parent, 0, 0, 0);
        Assert.NotEqual(0, window);
        return window;
    }

    /// <summary>Makes a window.</summary>
    /// <param name="exStyle">Extended style bits.</param>
    /// <param name="className">Its class.</param>
    /// <param name="name">Its title or text.</param>
    /// <param name="style">Style bits.</param>
    /// <param name="x">Left edge.</param>
    /// <param name="y">Top edge.</param>
    /// <param name="width">Width.</param>
    /// <param name="height">Height.</param>
    /// <param name="parent">Its parent.</param>
    /// <param name="menu">Its menu or id.</param>
    /// <param name="instance">Its module.</param>
    /// <param name="param">Unused.</param>
    /// <returns>The window, or 0.</returns>
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(
        uint exStyle, string className, string name, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    /// <summary>Changes a window's place in the order of windows.</summary>
    /// <param name="hWnd">The window.</param>
    /// <param name="after">Behind which one; 0 for the front.</param>
    /// <param name="x">Unused here.</param>
    /// <param name="y">Unused here.</param>
    /// <param name="width">Unused here.</param>
    /// <param name="height">Unused here.</param>
    /// <param name="flags">What to leave alone.</param>
    /// <returns><see langword="true"/> on success.</returns>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint hWnd, nint after, int x, int y, int width, int height, uint flags);

    /// <summary>Lets a window take clicks and keys or not, as Windows does with one behind its own dialog.</summary>
    /// <param name="hWnd">The window.</param>
    /// <param name="enable">Whether it takes them.</param>
    /// <returns>Whether it took none before.</returns>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnableWindow(nint hWnd, [MarshalAs(UnmanagedType.Bool)] bool enable);

    /// <summary>Whether a window counts as shown.</summary>
    /// <param name="hWnd">The window.</param>
    /// <returns>Whether it does.</returns>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint hWnd);
}
