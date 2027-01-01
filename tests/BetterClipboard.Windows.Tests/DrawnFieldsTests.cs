using System.Collections.Concurrent;
using BetterClipboard.Windows.Input;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// The fields of windows that draw them themselves (<see cref="DrawnFields"/>, CLAUDE.md §2.95), with questions and a clock of the tests' own: nobody
/// waits for a program's answer, one is asked at a time, and none is asked so often that it notices.
/// </summary>
public sealed class DrawnFieldsTests
{
    /// <summary>A window; only its number counts here.</summary>
    private const nint Window = 77;

    /// <summary>A field.</summary>
    private static readonly DrawnField Search = new(new ScreenRect(100, 100, 300, 130), []);

    /// <summary>The time the questions are told.</summary>
    private TimeSpan now = TimeSpan.FromHours(1);

    /// <summary>
    /// The first look finds nothing and does not wait; once the window has answered, the field is there, and only inside its edges. Of two that lie in one
    /// another it is the inner one.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task TheAnswer_ComesLater()
    {
        using var asked = new SemaphoreSlim(0);
        using var answer = new ManualResetEventSlim();
        var inner = new DrawnField(new ScreenRect(110, 105, 150, 125), []);
        var fields = new DrawnFields(window =>
        {
            Assert.Equal(Window, window);
            asked.Release();
            answer.Wait();
            return [Search, inner];
        }, () => now);
        Assert.Null(fields.At(Window, new ScreenPoint(200, 110)));
        Assert.True(await asked.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
        Assert.Null(fields.At(Window, new ScreenPoint(200, 110)));
        Assert.False(fields.HasAnswered(Window));
        answer.Set();
        await Until(() => fields.At(Window, new ScreenPoint(200, 110)) is not null);
        Assert.True(fields.HasAnswered(Window));
        Assert.False(fields.HasAnswered(Window + 1));

        Assert.Equal(Search, fields.At(Window, new ScreenPoint(200, 110)));
        Assert.Equal(inner, fields.At(Window, new ScreenPoint(110, 105)));
        Assert.Equal(Search, fields.At(Window, new ScreenPoint(150, 125)));
        Assert.Null(fields.At(Window, new ScreenPoint(300, 110)));
        Assert.Null(fields.At(Window, new ScreenPoint(99, 110)));
    }

    /// <summary>
    /// However many looks there are, one question goes out at a time: a program that hangs costs a single thread. The next one follows a second after the
    /// answer, and brings what has moved meanwhile.
    /// </summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task OneQuestionAtATime_AndNotTooOften()
    {
        int questions = 0;
        using var answer = new SemaphoreSlim(0);
        var fields = new DrawnFields(_ =>
        {
            int number = Interlocked.Increment(ref questions);
            answer.Wait();
            return [new DrawnField(new ScreenRect(100 + number, 100, 300, 130), [])];
        }, () => now);
        for (int look = 0; look < 50; look++)
        {
            fields.At(Window, new ScreenPoint(200, 110));
        }

        answer.Release();
        await Until(() => fields.At(Window, new ScreenPoint(200, 110)) is not null);
        Assert.Equal(1, Volatile.Read(ref questions));

        // Not yet: everything it said is still taken for true.
        now += TimeSpan.FromMilliseconds(999);
        Assert.Equal(101, fields.At(Window, new ScreenPoint(200, 110))?.Place.Left);
        Assert.Equal(1, Volatile.Read(ref questions));

        now += TimeSpan.FromMilliseconds(1);
        Assert.Equal(101, fields.At(Window, new ScreenPoint(200, 110))?.Place.Left);
        await Until(() => Volatile.Read(ref questions) == 2);
        answer.Release();
        await Until(() => fields.At(Window, new ScreenPoint(200, 110))?.Place.Left == 102);
    }

    /// <summary>
    /// A button counts for the field it lies on, also when it sticks out of it; one beside the field does not, nor one that is as large as the field or lies around
    /// it: some programs make a whole row of a list a button, with a field in it.
    /// </summary>
    [Fact]
    public void Buttons_BelongToTheFieldTheyLieOn()
    {
        ScreenRect address = new(629, 88, 1007, 120), search = new(1015, 88, 1161, 120);
        ScreenRect crumb = new(724, 92, 784, 116), cross = new(1140, 80, 1170, 130), refresh = new(583, 88, 615, 120), row = new(600, 80, 1200, 130);
        var fields = DrawnFields.Compose([address, search], [crumb, cross, refresh, row, search]);
        Assert.Equal([address, search], fields.Select(field => field.Place));
        Assert.Equal([crumb], fields[0].Buttons);
        Assert.Equal([cross], fields[1].Buttons);
    }

    /// <summary>A window with much in it is left alone for longer: the questions take a tenth of its time at most.</summary>
    /// <param name="took">How long an answer took, in milliseconds.</param>
    /// <param name="rest">How long it is left alone, in milliseconds.</param>
    [Theory]
    [InlineData(0, 1000)]
    [InlineData(20, 1000)]
    [InlineData(100, 1000)]
    [InlineData(101, 1010)]
    [InlineData(700, 7000)]
    public void ASlowWindow_IsLeftAlone(int took, int rest) =>
        Assert.Equal(TimeSpan.FromMilliseconds(rest), DrawnFields.RestAfter(TimeSpan.FromMilliseconds(took)));

    /// <summary>A question that fails is none: the window has no fields, the drag goes on, and it is asked again after its rest.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task AFailedQuestion_IsForgotten()
    {
        var outcomes = new ConcurrentQueue<bool>([false, true]);
        int questions = 0;
        var fields = new DrawnFields(_ =>
        {
            Interlocked.Increment(ref questions);
            return outcomes.TryDequeue(out bool works) && works ? [Search] : Fail();
        }, () => now);
        Assert.Null(fields.At(Window, new ScreenPoint(200, 110)));
        await Until(() => Volatile.Read(ref questions) == 1);

        // Until the failure is dealt with, time passing asks nothing new; so it goes on until the second question.
        await Until(() =>
        {
            now += TimeSpan.FromSeconds(1);
            return fields.At(Window, new ScreenPoint(200, 110)) == Search;
        });
        Assert.InRange(Volatile.Read(ref questions), 2, int.MaxValue);
    }

    /// <summary>Two windows are asked at once, each for itself: a hanging one does not hold up the other.</summary>
    /// <returns>A task completing when done.</returns>
    [Fact]
    public async Task EachWindow_IsAskedForItself()
    {
        using var never = new ManualResetEventSlim();
        var fields = new DrawnFields(window =>
        {
            if (window == 1)
            {
                never.Wait(TimeSpan.FromSeconds(30));
            }

            return [Search];
        }, () => now);
        Assert.Null(fields.At(1, new ScreenPoint(200, 110)));
        await Until(() => fields.At(2, new ScreenPoint(200, 110)) == Search);
        Assert.Null(fields.At(1, new ScreenPoint(200, 110)));
        never.Set();
        await Until(() => fields.At(1, new ScreenPoint(200, 110)) == Search);
    }

    /// <summary>A window that is gone when it is asked.</summary>
    /// <returns>Never.</returns>
    /// <exception cref="InvalidOperationException">Always.</exception>
    private static IReadOnlyList<DrawnField> Fail() => throw new InvalidOperationException("BC-TEST");

    /// <summary>Waits until something is true.</summary>
    /// <param name="condition">It.</param>
    /// <returns>A task completing then.</returns>
    /// <exception cref="TimeoutException">It did not become true in half a minute.</exception>
    private static async Task Until(Func<bool> condition)
    {
        long began = Environment.TickCount64;
        while (!condition())
        {
            if (Environment.TickCount64 - began > 30_000)
            {
                throw new TimeoutException("The condition did not become true.");
            }

            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }
}
