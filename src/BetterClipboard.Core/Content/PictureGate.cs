using BetterClipboard.Core.Model;

namespace BetterClipboard.Core.Content;

/// <summary>
/// Lets the pictures of a paste through a few at a time, by the memory each needs (CLAUDE.md §2.94): several small ones together, a
/// big one alone or in twos.
/// </summary>
/// <remarks>
/// A picture copied as a bare bitmap (Print Screen, many programs' "Copy image") becomes a file by being encoded, and on that way
/// it exists some six times: 200 MB for a moment for the screen of a 4K monitor. Four at once took 1.35 GB on a test desktop with
/// 5 GB, which then paged for a minute and kept even the panel waiting (2026-12-25). In order of arrival, so that a big picture
/// is not overtaken by small ones for ever.
/// </remarks>
/// <param name="capacity">How many bytes of bitmap may be inside together; a bigger picture is let in alone.</param>
/// <param name="most">How many pictures may be inside at most, however small.</param>
public sealed class PictureGate(long capacity, int most)
{
    /// <summary>Guards everything below; never held while anybody waits.</summary>
    private readonly Lock gate = new();

    /// <summary>Who waits, in order, with what they need.</summary>
    private readonly Queue<(long Bytes, TaskCompletionSource Admitted)> waiting = new();

    /// <summary>The bytes that are inside.</summary>
    private long inside;

    /// <summary>The pictures that are inside.</summary>
    private int count;

    /// <summary>
    /// How big the bitmap is that has to be made into a file for an entry. A picture that was copied as a PNG goes as it is and
    /// costs next to nothing.
    /// </summary>
    /// <param name="entry">The picture's entry.</param>
    /// <returns>The bytes; <see cref="long.MaxValue"/> when its size is not known, so that it goes alone.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="entry"/> is <see langword="null"/>.</exception>
    public static long BytesOf(ClipEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.FormatNames.Contains(ClipFormatNames.Png) || entry.FormatNames.Contains(ClipFormatNames.PngMime) ? 0
            : entry is { ImageWidth: { } width, ImageHeight: { } height } ? 4L * width * height
            : long.MaxValue;
    }

    /// <summary>Waits until there is room for a picture, and takes it.</summary>
    /// <param name="bytes">What it needs (<see cref="BytesOf"/>).</param>
    /// <returns>The room, given back when disposed. Never faulted.</returns>
    public async Task<IDisposable> EnterAsync(long bytes)
    {
        TaskCompletionSource? admitted = null;
        lock (gate)
        {
            if (waiting.Count == 0 && Fits(bytes))
            {
                Admit(bytes);
            }
            else
            {
                admitted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                waiting.Enqueue((bytes, admitted));
            }
        }

        if (admitted is not null)
        {
            await admitted.Task.ConfigureAwait(false);
        }

        return new Room(this, bytes);
    }

    /// <summary>Whether a picture may go in now (under <see cref="gate"/>): always into an empty room.</summary>
    /// <param name="bytes">What it needs.</param>
    /// <returns>Whether there is room.</returns>
    private bool Fits(long bytes) => count == 0 || (count < most && bytes <= capacity - inside);

    /// <summary>Takes the room (under <see cref="gate"/>).</summary>
    /// <param name="bytes">What the picture needs.</param>
    private void Admit(long bytes)
    {
        count++;

        // Not more than all of it: an unknown size would overflow the sum.
        inside += Math.Min(bytes, capacity);
    }

    /// <summary>Gives the room back and lets in whoever fits now, in order.</summary>
    /// <param name="bytes">What the picture needed.</param>
    private void Leave(long bytes)
    {
        var next = new List<TaskCompletionSource>();
        lock (gate)
        {
            count--;
            inside -= Math.Min(bytes, capacity);
            while (waiting.TryPeek(out var first) && Fits(first.Bytes))
            {
                waiting.Dequeue();
                Admit(first.Bytes);
                next.Add(first.Admitted);
            }
        }

        foreach (var admitted in next)
        {
            admitted.SetResult();
        }
    }

    /// <summary>The room one picture takes.</summary>
    /// <param name="owner">The gate.</param>
    /// <param name="bytes">What it needs.</param>
    private sealed class Room(PictureGate owner, long bytes) : IDisposable
    {
        /// <summary>1 once the room was given back: a second dispose must not give it back twice.</summary>
        private int left;

        /// <summary>Gives the room back.</summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref left, 1) == 0)
            {
                owner.Leave(bytes);
            }
        }
    }
}
