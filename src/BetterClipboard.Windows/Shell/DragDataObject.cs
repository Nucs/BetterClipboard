using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Windows.Clipboard;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Shell;

/// <summary>One format a drag offers to other programs, made only when one of them really takes it.</summary>
/// <param name="Name">The format's name, as in the history (<c>CF_HDROP</c>, <c>HTML Format</c>).</param>
/// <param name="Render">
/// Makes the format's bytes. Called once at most, on a thread of COM's: it may wait for the disk, and the program that asked
/// waits with it. <see langword="null"/> means that there is nothing to give after all.
/// </param>
public sealed record DragFormat(string Name, Func<byte[]?> Render);

/// <summary>
/// The data of a drag that leaves BetterClipboard, as COM hands it to the program under the pointer (CLAUDE.md §2.94): it
/// names its formats at once and makes each one the first time a program takes it, so a drag that ends nowhere costs
/// nothing.
/// </summary>
/// <remarks>
/// <para>
/// <b>Threads.</b> The object is agile in the plain sense: every method may be called on any thread, also several at once, and
/// none needs the UI thread. A format that is being made holds up only those who ask for that one.
/// </para>
/// <para>
/// <b>What others leave here.</b> Windows' drag picture keeps its state in the data object (<see cref="SetData"/>): the
/// picture, the text beside it, its window. Those pieces are kept and given back as they came, and freed with the object.
/// </para>
/// <para>
/// <b>Nothing may leave a method as an exception:</b> its callers are other programs, through COM's native frames.
/// </para>
/// </remarks>
[GeneratedComClass]
internal sealed unsafe partial class DragDataObject : IOleDataObject, IOleAsyncCapability
{
    /// <summary>The formats offered, in the order in which a program should prefer them.</summary>
    private readonly Offer[] offers;

    /// <summary>Told of every format a program takes, before it is made; for the log and the tests.</summary>
    private readonly Action<string>? taken;

    /// <summary>Guards <see cref="stored"/>. Never held while a format is made.</summary>
    private readonly Lock gate = new();

    /// <summary>What others left here (<see cref="SetData"/>), by format id; owned by this object.</summary>
    private readonly Dictionary<ushort, STGMEDIUM> stored = [];

    /// <summary>Whether a target may take the data after the drop (<see cref="SetAsyncMode"/>); 1 from the start.</summary>
    private int asyncMode = 1;

    /// <summary>Whether a target is taking the data after the drop now.</summary>
    private int inOperation;

    /// <summary>Creates the data of one drag.</summary>
    /// <param name="formats">
    /// The formats, the best first: a program takes the first one it knows. One whose name Windows cannot register is left
    /// out.
    /// </param>
    /// <param name="taken">Told each format's name when a program takes it; must be quick and may be called on any thread.</param>
    /// <exception cref="ArgumentNullException"><paramref name="formats"/> is <see langword="null"/>.</exception>
    public DragDataObject(IReadOnlyList<DragFormat> formats, Action<string>? taken = null)
    {
        ArgumentNullException.ThrowIfNull(formats);
        this.taken = taken;
        offers = [.. formats
            .Select(format => new Offer((ushort)ClipboardFormatRegistry.GetOrRegisterId(format.Name), format.Name, new Lazy<byte[]?>(() => Render(format))))
            .Where(offer => offer.Format != 0)];
    }

    /// <summary>Frees what others left here and never took back.</summary>
    /// <remarks>
    /// A finalizer, because nobody knows when the last program lets go: a target may take the data long after the drop.
    /// </remarks>
    ~DragDataObject()
    {
        foreach (var medium in stored.Values)
        {
            var mine = medium;
            ReleaseStgMedium(&mine);
        }
    }

    /// <inheritdoc/>
    public int GetData(FORMATETC* format, STGMEDIUM* medium)
    {
        if (format == null || medium == null)
        {
            return E_INVALIDARG;
        }

        *medium = default;
        try
        {
            if (Find(format->cfFormat) is not { } offer)
            {
                return GiveStored(format, medium);
            }

            if (Refusal(format) is var refusal && refusal != 0)
            {
                return refusal;
            }

            taken?.Invoke(offer.Name);
            if (offer.Data.Value is not { } bytes)
            {
                // It could not be made (its files are gone, the history does not answer): for the target it is not there.
                return DV_E_FORMATETC;
            }

            medium->handle = CopyToGlobal(bytes);
            medium->tymed = TYMED_HGLOBAL;
            return 0;
        }
        catch (Exception ex)
        {
            return Failed(ex);
        }
    }

    /// <inheritdoc/>
    public int GetDataHere(FORMATETC* format, STGMEDIUM* medium) => E_NOTIMPL;

    /// <inheritdoc/>
    public int QueryGetData(FORMATETC* format)
    {
        if (format == null)
        {
            return E_INVALIDARG;
        }

        if (Find(format->cfFormat) is not null)
        {
            return Refusal(format);
        }

        lock (gate)
        {
            return !stored.TryGetValue(format->cfFormat, out var medium) ? DV_E_FORMATETC
                : (format->tymed & medium.tymed) == 0 ? DV_E_TYMED
                : 0;
        }
    }

    /// <inheritdoc/>
    public int GetCanonicalFormatEtc(FORMATETC* format, FORMATETC* canonical)
    {
        if (format == null || canonical == null)
        {
            return E_INVALIDARG;
        }

        *canonical = *format;
        canonical->ptd = 0;
        return DATA_S_SAMEFORMATETC;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Taken as it comes when the caller gives it away; else copied, because its storage is the caller's again afterwards. A
    /// format of the drag itself cannot be replaced: what the user drags is not another program's to change.
    /// </remarks>
    public int SetData(FORMATETC* format, STGMEDIUM* medium, int release)
    {
        if (format == null || medium == null)
        {
            return E_INVALIDARG;
        }

        if (Find(format->cfFormat) is not null)
        {
            return DV_E_FORMATETC;
        }

        try
        {
            STGMEDIUM mine;
            if (release != 0)
            {
                mine = *medium;
            }
            else if (!TryDuplicate(*medium, out mine))
            {
                return DV_E_TYMED;
            }

            STGMEDIUM replaced;
            lock (gate)
            {
                stored.TryGetValue(format->cfFormat, out replaced);
                stored[format->cfFormat] = mine;
            }

            // Freed outside the lock: releasing a stream can call into another apartment.
            if (replaced.tymed != 0)
            {
                ReleaseStgMedium(&replaced);
            }

            return 0;
        }
        catch (Exception ex)
        {
            return Failed(ex);
        }
    }

    /// <inheritdoc/>
    public int EnumFormatEtc(uint direction, nint* formats)
    {
        if (formats == null)
        {
            return E_INVALIDARG;
        }

        *formats = 0;
        if (direction != DATADIR_GET)
        {
            return E_NOTIMPL;
        }

        try
        {
            FORMATETC[] all;
            lock (gate)
            {
                all = [.. offers.Select(offer => Describe(offer.Format, TYMED_HGLOBAL)), .. stored.Select(pair => Describe(pair.Key, pair.Value.tymed))];
            }

            fixed (FORMATETC* first = all)
            {
                return SHCreateStdEnumFmtEtc((uint)all.Length, first, formats);
            }
        }
        catch (Exception ex)
        {
            return Failed(ex);
        }
    }

    /// <inheritdoc/>
    public int DAdvise(FORMATETC* format, uint flags, nint sink, uint* connection) => OLE_E_ADVISENOTSUPPORTED;

    /// <inheritdoc/>
    public int DUnadvise(uint connection) => OLE_E_ADVISENOTSUPPORTED;

    /// <inheritdoc/>
    public int EnumDAdvise(nint* advises) => OLE_E_ADVISENOTSUPPORTED;

    /// <inheritdoc/>
    public int SetAsyncMode(int doOperationAsync)
    {
        Volatile.Write(ref asyncMode, doOperationAsync != 0 ? 1 : 0);
        return 0;
    }

    /// <inheritdoc/>
    public int GetAsyncMode(int* isOperationAsync)
    {
        if (isOperationAsync == null)
        {
            return E_INVALIDARG;
        }

        // VARIANT_TRUE is −1; any value but 0 counts.
        *isOperationAsync = Volatile.Read(ref asyncMode) != 0 ? -1 : 0;
        return 0;
    }

    /// <inheritdoc/>
    public int StartOperation(nint reserved)
    {
        Volatile.Write(ref inOperation, 1);
        return 0;
    }

    /// <inheritdoc/>
    public int InOperation(int* inAsyncOperation)
    {
        if (inAsyncOperation == null)
        {
            return E_INVALIDARG;
        }

        *inAsyncOperation = Volatile.Read(ref inOperation) != 0 ? -1 : 0;
        return 0;
    }

    /// <inheritdoc/>
    public int EndOperation(int result, nint reserved, uint effects)
    {
        Volatile.Write(ref inOperation, 0);
        return 0;
    }

    /// <summary>Makes a format's bytes, once, and never lets a failure out: an offer that fails is one that is not there.</summary>
    /// <param name="format">The format.</param>
    /// <returns>Its bytes, or <see langword="null"/>.</returns>
    private static byte[]? Render(DragFormat format)
    {
        try
        {
            return format.Render();
        }
        catch (Exception ex)
        {
            // Content-free: the format's name and the kind of failure.
            AppLog.Warn($"A drag could not make '{format.Name}' ({ex.GetType().Name}); the program under the pointer goes without it.");
            return null;
        }
    }

    /// <summary>The drag's own offer of a format.</summary>
    /// <param name="format">The format's id.</param>
    /// <returns>The offer, or <see langword="null"/> when the drag does not have it.</returns>
    private Offer? Find(ushort format) => Array.Find(offers, offer => offer.Format == format);

    /// <summary>Whether one of the drag's own formats is asked for in a way it is not given in.</summary>
    /// <param name="format">What is asked for.</param>
    /// <returns>0 when it can be given, else the answer for the caller.</returns>
    private static int Refusal(FORMATETC* format) =>
        format->dwAspect != DVASPECT_CONTENT ? DV_E_FORMATETC
        : (format->tymed & TYMED_HGLOBAL) == 0 ? DV_E_TYMED
        : 0;

    /// <summary>How a format is listed.</summary>
    /// <param name="format">Its id.</param>
    /// <param name="storage">Its kind of storage.</param>
    /// <returns>The description.</returns>
    private static FORMATETC Describe(ushort format, uint storage) =>
        new() { cfFormat = format, dwAspect = DVASPECT_CONTENT, lindex = -1, tymed = storage };

    /// <summary>Gives a copy of what somebody left here.</summary>
    /// <param name="format">What is asked for.</param>
    /// <param name="medium">Receives the copy.</param>
    /// <returns><c>S_OK</c>, or why not.</returns>
    /// <exception cref="OutOfMemoryException">The copy did not fit in memory.</exception>
    private int GiveStored(FORMATETC* format, STGMEDIUM* medium)
    {
        lock (gate)
        {
            // Copied under the lock: SetData may replace and free this very piece from another thread.
            if (!stored.TryGetValue(format->cfFormat, out var kept))
            {
                return DV_E_FORMATETC;
            }

            if ((format->tymed & kept.tymed) == 0 || !TryDuplicate(kept, out var copy))
            {
                return DV_E_TYMED;
            }

            *medium = copy;
            return 0;
        }
    }

    /// <summary>A second, independent piece of storage with the same content: memory is copied, a stream is shared.</summary>
    /// <param name="medium">The first.</param>
    /// <param name="copy">Receives the second; the caller owns it.</param>
    /// <returns><see langword="false"/> for a kind of storage nobody leaves with a drag (files, storages, pictures).</returns>
    /// <exception cref="OutOfMemoryException">The copy did not fit in memory.</exception>
    private static bool TryDuplicate(STGMEDIUM medium, out STGMEDIUM copy)
    {
        copy = default;
        switch (medium.tymed)
        {
            case TYMED_HGLOBAL when medium.handle != 0:
                nint source = GlobalLock(medium.handle);
                if (source == 0)
                {
                    return false;
                }

                try
                {
                    copy = new STGMEDIUM { tymed = TYMED_HGLOBAL, handle = CopyToGlobal(new ReadOnlySpan<byte>((void*)source, checked((int)GlobalSize(medium.handle)))) };
                    return true;
                }
                finally
                {
                    GlobalUnlock(medium.handle);
                }

            case TYMED_ISTREAM when medium.handle != 0:
                Marshal.AddRef(medium.handle);
                copy = new STGMEDIUM { tymed = TYMED_ISTREAM, handle = medium.handle };
                return true;

            default:
                return false;
        }
    }

    /// <summary>Puts bytes into a new block of global memory, which its receiver frees.</summary>
    /// <param name="bytes">The bytes; none gives a block of one, since Windows takes an empty block for a missing one.</param>
    /// <returns>The block's handle.</returns>
    /// <exception cref="OutOfMemoryException">Windows gave no block of that size.</exception>
    private static nint CopyToGlobal(ReadOnlySpan<byte> bytes)
    {
        nint memory = GlobalAlloc(GMEM_MOVEABLE, (nuint)Math.Max(1, bytes.Length));
        nint pointer = memory == 0 ? 0 : GlobalLock(memory);
        if (pointer == 0)
        {
            if (memory != 0)
            {
                GlobalFree(memory);
            }

            throw new OutOfMemoryException($"No global memory for {bytes.Length:N0} bytes.");
        }

        bytes.CopyTo(new Span<byte>((void*)pointer, bytes.Length));
        GlobalUnlock(memory);
        return memory;
    }

    /// <summary>Turns a failure into an answer for the caller, and into a line of the log (its kind only).</summary>
    /// <param name="ex">The failure.</param>
    /// <returns>The HRESULT to answer with.</returns>
    private static int Failed(Exception ex)
    {
        AppLog.Warn($"A drag's data could not be handed over ({ex.GetType().Name}).");
        return ex is OutOfMemoryException ? E_OUTOFMEMORY : E_UNEXPECTED;
    }

    /// <summary>One format on offer.</summary>
    /// <param name="Format">Its id in this session; 0 when Windows could not register it.</param>
    /// <param name="Name">Its name.</param>
    /// <param name="Data">Its bytes, made by the first program that takes them; every later one gets the same.</param>
    private sealed record Offer(ushort Format, string Name, Lazy<byte[]?> Data);
}
