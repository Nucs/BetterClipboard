using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;

namespace BetterClipboard.Core.Integrations;

/// <summary>
/// One saved version of a file: when it was written, how long it is, and what is in it. The same for a file that was renamed,
/// moved or copied; a new one once somebody saves over it.
/// </summary>
/// <param name="WrittenTicks">Its last write time (UTC <see cref="DateTime.Ticks"/>).</param>
/// <param name="Length">Its size in bytes.</param>
/// <param name="Content">
/// A fingerprint of its bytes (<see cref="WithContent"/>), or 0 when nobody read it. Time and size alone nearly always tell
/// two files apart, but Windows' clock stands still for up to 16 ms: of two files saved in one such moment, with the same
/// size, the second was taken for the first and never imported (2026-12-23).
/// </param>
public readonly record struct FileStamp(long WrittenTicks, long Length, long Content = 0) : IComparable<FileStamp>
{
    /// <summary>The write time.</summary>
    public DateTimeOffset WrittenUtc => new(WrittenTicks, TimeSpan.Zero);

    /// <summary>Whether another stamp has the same time and size: the same file, or a twin that only the content tells apart.</summary>
    /// <param name="other">The other stamp.</param>
    /// <returns>Whether it has.</returns>
    public bool HasTimeAndSizeOf(FileStamp other) => WrittenTicks == other.WrittenTicks && Length == other.Length;

    /// <summary>The stamp of the same version now that it was read.</summary>
    /// <param name="bytes">All of the file.</param>
    /// <returns>The stamp with <see cref="Content"/>.</returns>
    public FileStamp WithContent(ReadOnlySpan<byte> bytes)
    {
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(bytes, hash);

        // Never 0, which says that nobody read it.
        long content = BinaryPrimitives.ReadInt64LittleEndian(hash) & long.MaxValue;
        return this with { Content = content == 0 ? 1 : content };
    }

    /// <summary>Takes a file's stamp, without its content.</summary>
    /// <param name="info">The file, as read last (<see cref="FileSystemInfo.Refresh"/> is the caller's business).</param>
    /// <returns>The stamp.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="info"/> is <see langword="null"/>.</exception>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="IOException">The file could not be asked.</exception>
    public static FileStamp Of(FileInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        return new FileStamp(info.LastWriteTimeUtc.Ticks, info.Length);
    }

    /// <summary>Orders by write time; files of the same instant by size, then by content, so that none is taken for another.</summary>
    /// <param name="other">Another stamp.</param>
    /// <returns>Less than, equal to or greater than zero.</returns>
    public int CompareTo(FileStamp other)
    {
        int byTime = WrittenTicks.CompareTo(other.WrittenTicks);
        int bySize = byTime != 0 ? byTime : Length.CompareTo(other.Length);
        return bySize != 0 ? bySize : Content.CompareTo(other.Content);
    }
}

/// <summary>What a <see cref="FileLedger"/> knows about a file (<see cref="FileLedger.Ask"/>).</summary>
public enum LedgerAnswer
{
    /// <summary>Nothing: it was not dealt with since the ledger began.</summary>
    New,

    /// <summary>It was dealt with, under this name or another.</summary>
    DealtWith,

    /// <summary>One of the same time and size was: read it and ask again with its content.</summary>
    ReadIt,
}

/// <summary>What <see cref="FileLedger.Read"/> tells: what is dealt with, in a form that can be kept.</summary>
/// <param name="Mark">Every file written up to here is dealt with.</param>
/// <param name="Beyond">The files written after it that are dealt with all the same, in the order they were written.</param>
public sealed record LedgerPage(DateTimeOffset Mark, ImmutableArray<FileStamp> Beyond)
{
    /// <summary>Writes <see cref="Beyond"/> as text for the store's state.</summary>
    /// <returns>The text; empty for none.</returns>
    public string FormatBeyond() =>
        string.Join(' ', Beyond.Select(stamp => string.Create(CultureInfo.InvariantCulture, $"{stamp.WrittenTicks}:{stamp.Length}:{stamp.Content:x}")));

    /// <summary>Reads what <see cref="FormatBeyond"/> wrote.</summary>
    /// <param name="text">The text, or <see langword="null"/> when nothing was ever kept.</param>
    /// <returns>The files; what cannot be read is left out: such a file is imported once more, which loses nothing.</returns>
    public static IReadOnlyList<FileStamp> ParseBeyond(string? text)
    {
        var stamps = new List<FileStamp>();
        foreach (var part in (text ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = part.Split(':');
            if (fields.Length == 3
                && long.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out long ticks)
                && long.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out long length)
                && long.TryParse(fields[2], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out long content)
                && ticks <= DateTime.MaxValue.Ticks)
            {
                stamps.Add(new FileStamp(ticks, length, content));
            }
        }

        return stamps;
    }
}

/// <summary>
/// Which files of a watched folder are dealt with, so that every one is dealt with once: none is forgotten when BetterClipboard
/// ends in the middle of something, and none comes a second time (the ShareX and Snipping tabs, CLAUDE.md §2.10, §2.22).
/// </summary>
/// <remarks>
/// <para>
/// <b>One time is not enough.</b> What was dealt with used to be a time, the newest file's, and the next start looked only at
/// what was written after it. Files are not dealt with in the order they are written, though: while a catch-up works through a
/// hundred, a new one is saved and is done first; one is held open by another program; one cannot be stored because the drive
/// is full. Each of those was older than the time that was kept, and nobody ever looked at it again (2026-12-23).
/// </para>
/// <para>
/// <b>How it works.</b> Whatever is under way holds the mark back (<see cref="Hold"/>): the mark never passes a file somebody
/// still works on. Files dealt with beyond the mark are kept one by one, usually none, and go once the mark has passed them.
/// The mark and that list together are the <see cref="LedgerPage"/> to keep, and after an end at any moment the next start
/// finds exactly what is left: everything written after the mark that is not on the list. The mark alone still means what the
/// one time did, for an older BetterClipboard that reads it.
/// </para>
/// <para>
/// <b>Without a lock.</b> All of it is one immutable value, replaced in one step; whoever comes second in the same moment does
/// its change again on the new value. A reader always sees one state from start to end, and a thread that stops in the middle
/// (a slow drive) is in nobody's way.
/// </para>
/// </remarks>
public sealed class FileLedger
{
    /// <summary>
    /// How far ahead of the clock a file's time may be to move the mark. A network drive's clock is never quite the PC's; a
    /// file from tomorrow, though (the PC's own clock was wrong for a moment, as after another system ran on it), would make
    /// the next start overlook everything saved until then.
    /// </summary>
    public static readonly TimeSpan ClockTolerance = TimeSpan.FromMinutes(1);

    private readonly TimeProvider time;
    private readonly long since;
    private State state;
    private long lastHold;

    /// <summary>Begins a ledger.</summary>
    /// <param name="since">
    /// Everything written up to here is dealt with: the mark of the last page, or now to begin fresh. One from the future is
    /// taken for now (<see cref="ClockTolerance"/>).
    /// </param>
    /// <param name="beyond">The files beyond it that are dealt with already (the last page's); <see langword="null"/> for none.</param>
    /// <param name="time">The clock; <see langword="null"/> for the system's.</param>
    public FileLedger(DateTimeOffset since, IEnumerable<FileStamp>? beyond = null, TimeProvider? time = null)
    {
        this.time = time ?? TimeProvider.System;
        this.since = Math.Min(since.UtcTicks, Latest());
        state = new State([.. beyond ?? []], ImmutableDictionary<long, long>.Empty, []);
    }

    /// <summary>
    /// Raised after every change, on the thread that made it: whoever keeps the pages looks at <see cref="Read"/>, in its own
    /// time. Must be quick, and must not throw.
    /// </summary>
    public event Action? Changed;

    /// <summary>Where the ledger began. Nothing written up to here is known by name: it counts as dealt with.</summary>
    public DateTimeOffset Since => new(since, TimeSpan.Zero);

    /// <summary>How many files or looks are under way (for tests and the log).</summary>
    public int HoldCount => Volatile.Read(ref state).Holds.Count;

    /// <summary>Asks whether this version of a file was dealt with since <see cref="Since"/>.</summary>
    /// <param name="stamp">The version, with its content once it was read.</param>
    /// <returns>
    /// The answer; <see cref="LedgerAnswer.New"/> also for one written before, which the ledger does not know.
    /// <see cref="LedgerAnswer.ReadIt"/> only for a stamp without content.
    /// </returns>
    public LedgerAnswer Ask(FileStamp stamp)
    {
        var dealt = Volatile.Read(ref state).Dealt;
        int place = dealt.IndexOf(stamp with { Content = 0 });
        if (place >= 0)
        {
            return LedgerAnswer.DealtWith; // left out unread: nobody knows what was in it, so its time and size have to do
        }

        // All of the same time and size stand behind one another from here on.
        for (int i = ~place; i < dealt.Count && dealt[i].HasTimeAndSizeOf(stamp); i++)
        {
            if (stamp.Content == 0)
            {
                return LedgerAnswer.ReadIt;
            }

            if (dealt[i].Content == stamp.Content)
            {
                return LedgerAnswer.DealtWith;
            }
        }

        return LedgerAnswer.New;
    }

    /// <summary>
    /// Holds the mark where it is, for something that began and whose time is not known yet: a file that just changed, a look
    /// at a folder.
    /// </summary>
    /// <returns>
    /// The hold. It stays until <see cref="Release"/>, also after an end: what is not released is still owed at the next start.
    /// </returns>
    public long Hold()
    {
        long hold = Interlocked.Increment(ref lastHold);
        Change(now => now.WithHold(hold, MarkOf(now) + 1));
        return hold;
    }

    /// <summary>The time of what a hold stands for is known now: the mark may come up to it, and goes back before it if it is past it.</summary>
    /// <param name="hold">The hold; one that was released is left alone.</param>
    /// <param name="writtenUtc">
    /// When the file was written; for a look at many, the oldest one's that is left. One from before <see cref="Since"/> (an
    /// old file that was copied in) leaves the hold as it is: no later start would look for it, so nothing is gained by going
    /// back for it.
    /// </param>
    public void Place(long hold, DateTimeOffset writtenUtc) =>
        Change(now => writtenUtc.UtcTicks > since && now.Holds.ContainsKey(hold) ? now.WithHold(hold, writtenUtc.UtcTicks) : now);

    /// <summary>
    /// A file is dealt with: stored, or left out on purpose. Its hold stays for a newer version of the same file, which may
    /// have been saved meanwhile, and no longer for this one.
    /// </summary>
    /// <param name="hold">The hold under which it was dealt with.</param>
    /// <param name="stamp">The version that was read.</param>
    public void DealtWith(long hold, FileStamp stamp) => Change(now =>
    {
        var next = now with { Dealt = now.Dealt.Add(stamp) };
        return now.Holds.ContainsKey(hold) ? next.WithHold(hold, stamp.WrittenTicks + 1) : next;
    });

    /// <summary>Files that are left out on purpose, all at once (the older ones, when a catch-up has a limit).</summary>
    /// <param name="stamps">The files.</param>
    /// <exception cref="ArgumentNullException"><paramref name="stamps"/> is <see langword="null"/>.</exception>
    public void LeaveOut(IReadOnlyCollection<FileStamp> stamps)
    {
        ArgumentNullException.ThrowIfNull(stamps);
        if (stamps.Count > 0)
        {
            Change(now => now with { Dealt = now.Dealt.Union(stamps) });
        }
    }

    /// <summary>What the hold stood for is over: dealt with, or nothing was there after all.</summary>
    /// <param name="hold">The hold; one that was released already is no mistake.</param>
    public void Release(long hold) => Change(now => now.WithoutHold(hold));

    /// <summary>What is dealt with right now.</summary>
    /// <returns>The page to keep.</returns>
    public LedgerPage Read()
    {
        var now = Volatile.Read(ref state);
        long mark = MarkOf(now);

        // Everything after the mark, from the end: usually nothing, however many files there were in this session.
        int first = now.Dealt.Count;
        while (first > 0 && now.Dealt[first - 1].WrittenTicks > mark)
        {
            first--;
        }

        var beyond = ImmutableArray.CreateBuilder<FileStamp>(now.Dealt.Count - first);
        for (int i = first; i < now.Dealt.Count; i++)
        {
            beyond.Add(now.Dealt[i]);
        }

        return new LedgerPage(new DateTimeOffset(mark, TimeSpan.Zero), beyond.MoveToImmutable());
    }

    /// <summary>
    /// Where a look for missed files has to begin when nobody watched since a certain time: at the mark, or at that time when
    /// the mark has passed it already (another folder's files moved it on), and never before <see cref="Since"/>.
    /// </summary>
    /// <param name="watchedUntil">When every change was last sure to be noticed.</param>
    /// <returns>The time; files written after it that the ledger does not know (<see cref="Ask"/>) were missed.</returns>
    public DateTimeOffset MissedSince(DateTimeOffset watchedUntil)
    {
        // A minute less: the clock of a network drive that stamps its files is not this PC's.
        long safe = watchedUntil.UtcTicks - ClockTolerance.Ticks;
        return new DateTimeOffset(Math.Max(Math.Min(since, Latest()), Math.Min(MarkOf(Volatile.Read(ref state)), safe)), TimeSpan.Zero);
    }

    /// <summary>
    /// The mark of a state: the newest file dealt with that is older than everything under way. A function of the state
    /// alone, never a value that was once written down, so it can go back when an older file turns up.
    /// </summary>
    /// <param name="of">The state.</param>
    /// <returns>
    /// The mark in ticks; at least <see cref="since"/>, unless that is in the future by now (the clock was set back): a page
    /// with such a mark would hide everything from the next start until then.
    /// </returns>
    private long MarkOf(State of)
    {
        long latest = Latest();
        long before = latest + 1;
        if (of.Order.Count > 0)
        {
            before = Math.Min(before, of.Order.Min.From);
        }

        // The place where the first file at or after that time is, or would be: the one in front of it is the newest before.
        int place = of.Dealt.IndexOf(new FileStamp(before, long.MinValue, long.MinValue));
        int next = place >= 0 ? place : ~place;
        return Math.Min(latest, next == 0 ? since : Math.Max(since, of.Dealt[next - 1].WrittenTicks));
    }

    /// <summary>The latest time a file may have to move the mark.</summary>
    /// <returns>The time in ticks.</returns>
    private long Latest() => time.GetUtcNow().UtcTicks + ClockTolerance.Ticks;

    /// <summary>Replaces the state in one step, as often as it takes: a change that another one overtook is made again on the new state.</summary>
    /// <param name="change">Makes the new state from the present one; may run several times, so it only computes.</param>
    private void Change(Func<State, State> change)
    {
        var seen = Volatile.Read(ref state);
        while (true)
        {
            var next = change(seen);
            var found = Interlocked.CompareExchange(ref state, next, seen);
            if (ReferenceEquals(found, seen))
            {
                break;
            }

            seen = found;
        }

        Changed?.Invoke();
    }

    /// <summary>Everything the ledger knows, never changed once made.</summary>
    /// <param name="Dealt">The files dealt with since the ledger began, and those it was given, by time.</param>
    /// <param name="Holds">What is under way: hold → the earliest time a file of it may have.</param>
    /// <param name="Order">
    /// The same holds by that time, so that the earliest is found at once: when a thousand files arrive together, each of
    /// them asks for it, on a thread that has to be quick.
    /// </param>
    private sealed record State(ImmutableSortedSet<FileStamp> Dealt, ImmutableDictionary<long, long> Holds, ImmutableSortedSet<(long From, long Hold)> Order)
    {
        /// <summary>The state with a hold at a time, whether or not it was there before.</summary>
        /// <param name="hold">The hold.</param>
        /// <param name="from">The earliest time a file of it may have, in ticks.</param>
        /// <returns>The new state.</returns>
        public State WithHold(long hold, long from)
        {
            var order = Holds.TryGetValue(hold, out long before) ? Order.Remove((before, hold)) : Order;
            return this with { Holds = Holds.SetItem(hold, from), Order = order.Add((from, hold)) };
        }

        /// <summary>The state without a hold.</summary>
        /// <param name="hold">The hold; one that is not there changes nothing.</param>
        /// <returns>The new state.</returns>
        public State WithoutHold(long hold) =>
            Holds.TryGetValue(hold, out long before) ? this with { Holds = Holds.Remove(hold), Order = Order.Remove((before, hold)) } : this;
    }
}
