using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using BetterClipboard.Core.Model;
using BetterClipboard.Windows.Clipboard;
using BetterClipboard.Windows.Shell;
using static BetterClipboard.Windows.Interop.NativeMethods;
using FORMATETC = System.Runtime.InteropServices.ComTypes.FORMATETC;
using STGMEDIUM = System.Runtime.InteropServices.ComTypes.STGMEDIUM;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// The data of a drag that leaves the panel (<see cref="DragDataObject"/>, CLAUDE.md §2.94), asked the way other programs ask
/// it: through COM, with .NET's own <see cref="IDataObject"/>, as a Windows Forms or WPF program does.
/// </summary>
public sealed class DragDataObjectTests
{
    /// <summary>A format no program knows, for what others leave with the drag.</summary>
    private const string ForeignFormat = "BC-TEST foreign";

    /// <summary>The formats are listed in the given order without any of them being made: every window under the pointer asks for the list.</summary>
    [Fact]
    public void ListsItsFormats_WithoutMakingThem()
    {
        int made = 0;
        IDataObject data = Data(
            new DragFormat(ClipFormatNames.HDrop, () => Count(ref made)),
            new DragFormat(ClipFormatNames.PreferredDropEffect, () => Count(ref made)),
            new DragFormat(ClipFormatNames.UnicodeText, () => Count(ref made)));

        Assert.Equal([Id(ClipFormatNames.HDrop), Id(ClipFormatNames.PreferredDropEffect), Id(ClipFormatNames.UnicodeText)], Listed(data));
        Assert.Equal(0, Query(data, ClipFormatNames.UnicodeText));
        Assert.Equal(DV_E_FORMATETC, Query(data, ClipFormatNames.Html));
        Assert.Equal(0, made);
    }

    /// <summary>A format is made when a program takes it, once, and every later program gets the same bytes; the others stay unmade.</summary>
    [Fact]
    public void MakesAFormat_OnceAndOnlyWhenTaken()
    {
        int text = 0;
        int files = 0;
        var told = new List<string>();
        IDataObject data = Data(
            told.Add,
            new DragFormat(ClipFormatNames.HDrop, () => Count(ref files)),
            new DragFormat(ClipFormatNames.UnicodeText, () => Count(ref text)));

        Assert.Equal("BC-TEST 1", Take(data, ClipFormatNames.UnicodeText));
        Assert.Equal("BC-TEST 1", Take(data, ClipFormatNames.UnicodeText));
        Assert.Equal((1, 0), (text, files));
        Assert.Equal([ClipFormatNames.UnicodeText, ClipFormatNames.UnicodeText], told);
    }

    /// <summary>Several programs that take one format at the same time wait for one making of it.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task SeveralAtOnce_ShareOneMaking()
    {
        int made = 0;
        using var go = new ManualResetEventSlim();
        IDataObject data = Data(new DragFormat(ClipFormatNames.UnicodeText, () =>
        {
            go.Wait(TimeSpan.FromSeconds(30));
            return Encoding.ASCII.GetBytes($"BC-TEST {Interlocked.Increment(ref made)}");
        }));

        Task<string>[] takers = [.. Enumerable.Range(0, 4).Select(_ => Task.Run(() => Take(data, ClipFormatNames.UnicodeText)))];
        go.Set();
        Assert.All(await Task.WhenAll(takers), got => Assert.Equal("BC-TEST 1", got));
        Assert.Equal(1, made);
    }

    /// <summary>
    /// What cannot be made after all (its files are gone, the history does not answer) is not there for the program that asked;
    /// the drag's other formats still are.
    /// </summary>
    [Fact]
    public void WhatCannotBeMade_IsNotThere()
    {
        IDataObject data = Data(
            new DragFormat(ClipFormatNames.HDrop, () => null),
            new DragFormat(ClipFormatNames.Html, () => throw new IOException("BC-TEST")),
            new DragFormat(ClipFormatNames.UnicodeText, () => "BC-TEST"u8.ToArray()));

        Assert.Equal(DV_E_FORMATETC, Assert.ThrowsAny<COMException>(() => Take(data, ClipFormatNames.HDrop)).HResult);
        Assert.Equal(DV_E_FORMATETC, Assert.ThrowsAny<COMException>(() => Take(data, ClipFormatNames.Html)).HResult);
        Assert.Equal("BC-TEST", Take(data, ClipFormatNames.UnicodeText));
    }

    /// <summary>
    /// The drag is asked for memory and content only: a program that wants an icon of it, or a stream, is told so and can ask
    /// again.
    /// </summary>
    [Fact]
    public void OtherViewsAndStorage_AreRefused()
    {
        IDataObject data = Data(new DragFormat(ClipFormatNames.UnicodeText, () => "BC-TEST"u8.ToArray()));

        FORMATETC icon = Wanted(ClipFormatNames.UnicodeText);
        icon.dwAspect = DVASPECT.DVASPECT_ICON;
        Assert.Equal(DV_E_FORMATETC, data.QueryGetData(ref icon));

        FORMATETC stream = Wanted(ClipFormatNames.UnicodeText);
        stream.tymed = TYMED.TYMED_ISTREAM;
        Assert.Equal(DV_E_TYMED, data.QueryGetData(ref stream));

        // Several kinds of storage at once are fine as long as memory is one of them.
        stream.tymed = TYMED.TYMED_ISTREAM | TYMED.TYMED_HGLOBAL;
        Assert.Equal(0, data.QueryGetData(ref stream));
    }

    /// <summary>
    /// The drag's picture keeps its state in the data object: what somebody leaves is listed and given back, a newer piece
    /// takes the place of the older one, and every reader gets a copy of its own.
    /// </summary>
    [Fact]
    public void KeepsWhatOthersLeave()
    {
        IDataObject data = Data(new DragFormat(ClipFormatNames.UnicodeText, () => "BC-TEST"u8.ToArray()));

        Leave(data, ForeignFormat, "BC-TEST first");
        Assert.Contains(Id(ForeignFormat), Listed(data));
        Assert.Equal("BC-TEST first", Take(data, ForeignFormat));

        Leave(data, ForeignFormat, "BC-TEST second");
        Assert.Equal("BC-TEST second", Take(data, ForeignFormat));
        Assert.Equal("BC-TEST second", Take(data, ForeignFormat));
        Assert.Single(Listed(data), Id(ForeignFormat));
    }

    /// <summary>What the user drags is not another program's to change: a window under the pointer cannot replace it.</summary>
    [Fact]
    public void ItsOwnFormats_CannotBeReplaced()
    {
        IDataObject data = Data(new DragFormat(ClipFormatNames.UnicodeText, () => "BC-TEST mine"u8.ToArray()));

        Assert.ThrowsAny<COMException>(() => Leave(data, ClipFormatNames.UnicodeText, "BC-TEST yours"));
        Assert.Equal("BC-TEST mine", Take(data, ClipFormatNames.UnicodeText));
    }

    /// <summary>
    /// A target may take the data after the drop (Explorer copies files that way): the object says so from the start and keeps
    /// count of the operation.
    /// </summary>
    [Fact]
    public void TheDataMayBeTakenAfterTheDrop()
    {
        var late = (IDataObjectAsyncCapability)Data(new DragFormat(ClipFormatNames.HDrop, () => [0]));

        Assert.True(late.GetAsyncMode());
        Assert.False(late.InOperation());
        late.StartOperation(null);
        Assert.True(late.InOperation());
        late.EndOperation(0, null, 1);
        Assert.False(late.InOperation());

        late.SetAsyncMode(false);
        Assert.False(late.GetAsyncMode());
    }

    /// <summary>
    /// Whatever thread a drag was started on, the data is made on one of COM's own: twenty pictures written for Explorer must
    /// not stop the thread that draws the panel or runs the drag. The thread that started it does not even answer messages here.
    /// </summary>
    [Fact]
    public void IsMadeOnAThreadOfComs()
    {
        int maker = 0;
        ApartmentState apartment = ApartmentState.Unknown;
        nint pointer = 0;
        string? got = null;
        int starter = 0;
        var thread = new Thread(() =>
        {
            starter = Environment.CurrentManagedThreadId;
            pointer = DragData.CreateForThisThread(
                [
                    new DragFormat(ClipFormatNames.UnicodeText, () =>
                    {
                        maker = Environment.CurrentManagedThreadId;
                        apartment = Thread.CurrentThread.GetApartmentState();
                        return "BC-TEST"u8.ToArray();
                    }),
                ],
                null);
            got = Take((IDataObject)Marshal.GetObjectForIUnknown(pointer), ClipFormatNames.UnicodeText);
            Marshal.Release(pointer);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "the data never came");

        Assert.Equal("BC-TEST", got);
        Assert.NotEqual(starter, maker);
        Assert.Equal(ApartmentState.MTA, apartment);
    }

    /// <summary>The data object of a drag, as another program holds it.</summary>
    /// <param name="formats">What it offers.</param>
    /// <returns>The object.</returns>
    private static IDataObject Data(params DragFormat[] formats) => Data(null, formats);

    /// <summary>The data object of a drag, as another program holds it.</summary>
    /// <param name="taken">Told what is taken.</param>
    /// <param name="formats">What it offers.</param>
    /// <returns>The object.</returns>
    private static IDataObject Data(Action<string>? taken, params DragFormat[] formats)
    {
        nint pointer = DragData.CreateForThisThread(formats, taken);
        try
        {
            return (IDataObject)Marshal.GetObjectForIUnknown(pointer);
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    /// <summary>Counts a making and gives bytes that say which it was.</summary>
    /// <param name="made">The counter.</param>
    /// <returns>The bytes.</returns>
    private static byte[] Count(ref int made) => Encoding.ASCII.GetBytes($"BC-TEST {Interlocked.Increment(ref made)}");

    /// <summary>A format's number in this session.</summary>
    /// <param name="name">Its name.</param>
    /// <returns>The number, as COM's structures hold it.</returns>
    private static short Id(string name) => unchecked((short)ClipboardFormatRegistry.GetOrRegisterId(name));

    /// <summary>How a program asks for a format's content in memory.</summary>
    /// <param name="name">The format.</param>
    /// <returns>The description.</returns>
    private static FORMATETC Wanted(string name) => new()
    {
        cfFormat = Id(name),
        dwAspect = DVASPECT.DVASPECT_CONTENT,
        lindex = -1,
        tymed = TYMED.TYMED_HGLOBAL,
    };

    /// <summary>Whether a program would get a format.</summary>
    /// <param name="data">The drag's data.</param>
    /// <param name="name">The format.</param>
    /// <returns>0, or why not.</returns>
    private static int Query(IDataObject data, string name)
    {
        FORMATETC wanted = Wanted(name);
        return data.QueryGetData(ref wanted);
    }

    /// <summary>Takes a format as a program does, and frees it.</summary>
    /// <param name="data">The drag's data.</param>
    /// <param name="name">The format.</param>
    /// <returns>Its bytes as ASCII text.</returns>
    /// <exception cref="COMException">The object did not give it.</exception>
    private static string Take(IDataObject data, string name)
    {
        FORMATETC wanted = Wanted(name);
        data.GetData(ref wanted, out STGMEDIUM medium);
        try
        {
            Assert.Equal(TYMED.TYMED_HGLOBAL, medium.tymed);
            nint source = GlobalLock(medium.unionmember);
            Assert.NotEqual(0, source);

            // Windows rounds a block up: the tests' texts end at the first zero.
            string text = Marshal.PtrToStringAnsi(source, (int)GlobalSize(medium.unionmember)).TrimEnd('\0');
            GlobalUnlock(medium.unionmember);
            return text;
        }
        finally
        {
            GlobalFree(medium.unionmember);
        }
    }

    /// <summary>Leaves something with the drag, as Windows' drag picture does; the storage stays ours.</summary>
    /// <param name="data">The drag's data.</param>
    /// <param name="name">Its format.</param>
    /// <param name="text">The content.</param>
    /// <exception cref="COMException">The object did not take it.</exception>
    private static void Leave(IDataObject data, string name, string text)
    {
        nint memory = Marshal.StringToHGlobalAnsi(text);
        try
        {
            FORMATETC format = Wanted(name);
            var medium = new STGMEDIUM { tymed = TYMED.TYMED_HGLOBAL, unionmember = memory };
            data.SetData(ref format, ref medium, release: false);
        }
        finally
        {
            Marshal.FreeHGlobal(memory);
        }
    }

    /// <summary>The formats the object lists.</summary>
    /// <param name="data">The drag's data.</param>
    /// <returns>Their numbers, in order.</returns>
    private static List<short> Listed(IDataObject data)
    {
        IEnumFORMATETC list = data.EnumFormatEtc(DATADIR.DATADIR_GET);
        var formats = new List<short>();
        var one = new FORMATETC[1];
        var fetched = new int[1];
        while (list.Next(1, one, fetched) == 0)
        {
            Assert.Equal(TYMED.TYMED_HGLOBAL, one[0].tymed);
            formats.Add(one[0].cfFormat);
        }

        return formats;
    }

    /// <summary>The shell's interface for taking data after a drop, as a target declares it.</summary>
    [ComImport]
    [Guid("3D8B0590-F691-11D2-8EA9-006097DF5BD4")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDataObjectAsyncCapability
    {
        /// <summary>Turns it on or off.</summary>
        /// <param name="doOperationAsync">On or off.</param>
        void SetAsyncMode([MarshalAs(UnmanagedType.Bool)] bool doOperationAsync);

        /// <summary>Whether it is on.</summary>
        /// <returns>On or off.</returns>
        [return: MarshalAs(UnmanagedType.Bool)]
        bool GetAsyncMode();

        /// <summary>Begins.</summary>
        /// <param name="reserved">Nothing.</param>
        void StartOperation(IBindCtx? reserved);

        /// <summary>Whether it goes on.</summary>
        /// <returns>Going on.</returns>
        [return: MarshalAs(UnmanagedType.Bool)]
        bool InOperation();

        /// <summary>Ends.</summary>
        /// <param name="result">Its result.</param>
        /// <param name="reserved">Nothing.</param>
        /// <param name="effects">What was done.</param>
        void EndOperation(int result, IBindCtx? reserved, uint effects);
    }
}
