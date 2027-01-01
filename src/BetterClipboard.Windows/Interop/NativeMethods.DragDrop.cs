using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace BetterClipboard.Windows.Interop;

/// <summary>
/// Declarations for a drag that leaves BetterClipboard (<see cref="Shell.DragDataObject"/>, CLAUDE.md §2.94): COM's data
/// object as other programs ask it, the memory its answers travel in, and what the mouse does meanwhile
/// (<see cref="Input.MouseState"/>).
/// </summary>
internal static partial class NativeMethods
{
    /// <summary><c>SM_SWAPBUTTON</c>: nonzero while the user has the two mouse buttons swapped.</summary>
    internal const int SM_SWAPBUTTON = 23;

    /// <summary><c>VK_LBUTTON</c>: the button at the left of the mouse, whatever it is used for.</summary>
    internal const int VK_LBUTTON = 0x01;

    /// <summary><c>VK_RBUTTON</c>: the button at the right of the mouse, whatever it is used for.</summary>
    internal const int VK_RBUTTON = 0x02;

    /// <summary><c>GA_ROOT</c>: the top-level window a window lies in; unlike <see cref="GA_ROOTOWNER"/> a dialog is its own.</summary>
    internal const uint GA_ROOT = 2;

    /// <summary><c>DVASPECT_CONTENT</c>: the data itself, not a thumbnail or an icon of it.</summary>
    internal const uint DVASPECT_CONTENT = 1;

    /// <summary><c>TYMED_HGLOBAL</c>: the data comes as a block of global memory, as on the clipboard.</summary>
    internal const uint TYMED_HGLOBAL = 1;

    /// <summary><c>TYMED_ISTREAM</c>: the data comes as a COM stream (what the shell's drag picture stores).</summary>
    internal const uint TYMED_ISTREAM = 4;

    /// <summary><c>DATADIR_GET</c>: the formats <c>GetData</c> gives (the other direction is what <c>SetData</c> takes).</summary>
    internal const uint DATADIR_GET = 1;

    /// <summary><c>DATA_S_SAMEFORMATETC</c>: a format asked for in another way gives the same data.</summary>
    internal const int DATA_S_SAMEFORMATETC = 0x00040130;

    /// <summary><c>DV_E_FORMATETC</c>: the data object does not have that format.</summary>
    internal const int DV_E_FORMATETC = unchecked((int)0x80040064);

    /// <summary><c>DV_E_TYMED</c>: it has the format, but not in that kind of storage.</summary>
    internal const int DV_E_TYMED = unchecked((int)0x80040069);

    /// <summary><c>OLE_E_ADVISENOTSUPPORTED</c>: nobody is told of changes (the data of a drag never changes).</summary>
    internal const int OLE_E_ADVISENOTSUPPORTED = unchecked((int)0x80040003);

    /// <summary><c>E_NOTIMPL</c>: a method this object does without.</summary>
    internal const int E_NOTIMPL = unchecked((int)0x80004001);

    /// <summary><c>E_INVALIDARG</c>: a missing pointer.</summary>
    internal const int E_INVALIDARG = unchecked((int)0x80070057);

    /// <summary><c>E_OUTOFMEMORY</c>: the answer did not fit in memory.</summary>
    internal const int E_OUTOFMEMORY = unchecked((int)0x8007000E);

    /// <summary><c>E_UNEXPECTED</c>: something failed here that the caller cannot do anything about.</summary>
    internal const int E_UNEXPECTED = unchecked((int)0x8000FFFF);

    /// <summary><c>IID_IDataObject</c>.</summary>
    internal static readonly Guid IID_IDataObject = new("0000010E-0000-0000-C000-000000000046");

    /// <summary>
    /// COM's <c>FORMATETC</c>: which format, which view of it, and in which kinds of storage a caller takes it.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct FORMATETC
    {
        /// <summary>The clipboard format's id.</summary>
        public ushort cfFormat;

        /// <summary>The device the data is drawn for; 0 for any.</summary>
        public nint ptd;

        /// <summary>The view (<see cref="DVASPECT_CONTENT"/>).</summary>
        public uint dwAspect;

        /// <summary>The page of a view split into pages; −1 for all of it.</summary>
        public int lindex;

        /// <summary>The kinds of storage (<see cref="TYMED_HGLOBAL"/> and the like), several joined.</summary>
        public uint tymed;
    }

    /// <summary>
    /// COM's <c>STGMEDIUM</c>: a piece of data in one kind of storage, and who frees it. The receiver frees it with
    /// <see cref="ReleaseStgMedium"/>.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct STGMEDIUM
    {
        /// <summary>The kind of storage (one <c>TYMED_*</c> value).</summary>
        public uint tymed;

        /// <summary>The memory handle or the interface pointer, by <see cref="tymed"/>.</summary>
        public nint handle;

        /// <summary>0: the receiver frees the storage itself; else the object it releases instead.</summary>
        public nint pUnkForRelease;
    }

    /// <summary>
    /// COM's <c>IDataObject</c>, the methods in the vtable's order (objidl.idl). Every method answers with an HRESULT and may
    /// not let an exception out: its callers are other programs, through COM.
    /// </summary>
    [GeneratedComInterface]
    [Guid("0000010E-0000-0000-C000-000000000046")]
    internal unsafe partial interface IOleDataObject
    {
        /// <summary>Gives the data in one format, in storage the caller frees.</summary>
        /// <param name="format">What is asked for.</param>
        /// <param name="medium">Receives the data.</param>
        /// <returns><c>S_OK</c>, or why not (<see cref="DV_E_FORMATETC"/>).</returns>
        [PreserveSig]
        int GetData(FORMATETC* format, STGMEDIUM* medium);

        /// <summary>Writes the data into storage the caller brings.</summary>
        /// <param name="format">What is asked for.</param>
        /// <param name="medium">The caller's storage.</param>
        /// <returns>An HRESULT.</returns>
        [PreserveSig]
        int GetDataHere(FORMATETC* format, STGMEDIUM* medium);

        /// <summary>Whether <see cref="GetData"/> would give this format; asked while the pointer is over a window.</summary>
        /// <param name="format">What is asked about.</param>
        /// <returns><c>S_OK</c> when it would, else why not.</returns>
        [PreserveSig]
        int QueryGetData(FORMATETC* format);

        /// <summary>Which other description of a format gives the same data.</summary>
        /// <param name="format">The description.</param>
        /// <param name="canonical">Receives the simplest one.</param>
        /// <returns><see cref="DATA_S_SAMEFORMATETC"/> when it is the same one.</returns>
        [PreserveSig]
        int GetCanonicalFormatEtc(FORMATETC* format, FORMATETC* canonical);

        /// <summary>Leaves something with the data object, for whoever asks for it later.</summary>
        /// <param name="format">Its format.</param>
        /// <param name="medium">The data.</param>
        /// <param name="release">Whether the data object owns the storage from now on (when it answers <c>S_OK</c>).</param>
        /// <returns>An HRESULT.</returns>
        [PreserveSig]
        int SetData(FORMATETC* format, STGMEDIUM* medium, int release);

        /// <summary>Lists the formats.</summary>
        /// <param name="direction"><see cref="DATADIR_GET"/>.</param>
        /// <param name="formats">Receives an <c>IEnumFORMATETC</c>.</param>
        /// <returns>An HRESULT.</returns>
        [PreserveSig]
        int EnumFormatEtc(uint direction, nint* formats);

        /// <summary>Asks to be told of changes.</summary>
        /// <param name="format">The format.</param>
        /// <param name="flags">How to be told.</param>
        /// <param name="sink">Who is told.</param>
        /// <param name="connection">Receives the number to end it with.</param>
        /// <returns>An HRESULT.</returns>
        [PreserveSig]
        int DAdvise(FORMATETC* format, uint flags, nint sink, uint* connection);

        /// <summary>Ends <see cref="DAdvise"/>.</summary>
        /// <param name="connection">Its number.</param>
        /// <returns>An HRESULT.</returns>
        [PreserveSig]
        int DUnadvise(uint connection);

        /// <summary>Lists who is told of changes.</summary>
        /// <param name="advises">Receives the list.</param>
        /// <returns>An HRESULT.</returns>
        [PreserveSig]
        int EnumDAdvise(nint* advises);
    }

    /// <summary>
    /// The shell's <c>IDataObjectAsyncCapability</c>, the methods in the vtable's order (shldisp.idl): a target that finds it
    /// may take the data after the drop, on a thread of its own, instead of holding the drop until it is done.
    /// </summary>
    [GeneratedComInterface]
    [Guid("3D8B0590-F691-11D2-8EA9-006097DF5BD4")]
    internal unsafe partial interface IOleAsyncCapability
    {
        /// <summary>Turns taking the data after the drop on or off.</summary>
        /// <param name="doOperationAsync">On (not 0) or off.</param>
        /// <returns>An HRESULT.</returns>
        [PreserveSig]
        int SetAsyncMode(int doOperationAsync);

        /// <summary>Whether the target may take the data after the drop.</summary>
        /// <param name="isOperationAsync">Receives the answer.</param>
        /// <returns>An HRESULT.</returns>
        [PreserveSig]
        int GetAsyncMode(int* isOperationAsync);

        /// <summary>The target says it goes on after the drop.</summary>
        /// <param name="reserved">0.</param>
        /// <returns>An HRESULT.</returns>
        [PreserveSig]
        int StartOperation(nint reserved);

        /// <summary>Whether a target is still taking the data.</summary>
        /// <param name="inAsyncOperation">Receives the answer.</param>
        /// <returns>An HRESULT.</returns>
        [PreserveSig]
        int InOperation(int* inAsyncOperation);

        /// <summary>The target has everything it wanted, or failed.</summary>
        /// <param name="result">Its result.</param>
        /// <param name="reserved">0.</param>
        /// <param name="effects">What it did with the data.</param>
        /// <returns>An HRESULT.</returns>
        [PreserveSig]
        int EndOperation(int result, nint reserved, uint effects);
    }

    /// <summary>
    /// The shell's <c>IDataObjectProvider</c> (shobjidl_core.idl), which a WinRT <c>DataPackage</c> answers to: a drag of
    /// WinUI's then hands out a classic data object instead of what the package holds.
    /// </summary>
    [GeneratedComInterface]
    [Guid("3D25F6D6-4B2A-433C-9184-7C33AD35D001")]
    internal unsafe partial interface IOleDataObjectProvider
    {
        /// <summary>The data object the package stands for.</summary>
        /// <param name="dataObject">Receives it.</param>
        /// <returns>An HRESULT.</returns>
        [PreserveSig]
        int GetDataObject(nint* dataObject);

        /// <summary>Gives the package a data object of one's own.</summary>
        /// <param name="dataObject">An <c>IDataObject</c>.</param>
        /// <returns>An HRESULT.</returns>
        [PreserveSig]
        int SetDataObject(nint dataObject);
    }

    /// <summary>Writes an interface down so that a thread of another apartment can read it, once.</summary>
    /// <param name="riid">The interface.</param>
    /// <param name="unknown">The object.</param>
    /// <param name="stream">Receives the stream; <see cref="CoGetInterfaceAndReleaseStream"/> frees it.</param>
    /// <returns>An HRESULT.</returns>
    [LibraryImport("ole32.dll")]
    internal static partial int CoMarshalInterThreadInterfaceInStream(in Guid riid, nint unknown, out nint stream);

    /// <summary>Reads what <see cref="CoMarshalInterThreadInterfaceInStream"/> wrote; frees the stream either way.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="riid">The interface.</param>
    /// <param name="pointer">Receives a pointer for this thread's apartment; the caller releases it.</param>
    /// <returns>An HRESULT.</returns>
    [LibraryImport("ole32.dll")]
    internal static partial int CoGetInterfaceAndReleaseStream(nint stream, in Guid riid, out nint pointer);

    /// <summary>Frees what a data object gave, by its kind of storage, and clears the structure.</summary>
    /// <param name="medium">The storage.</param>
    [LibraryImport("ole32.dll")]
    internal static unsafe partial void ReleaseStgMedium(STGMEDIUM* medium);

    /// <summary>Makes Windows' own list of formats (<c>IEnumFORMATETC</c>) from an array, which is copied.</summary>
    /// <param name="count">The number of formats.</param>
    /// <param name="formats">The formats.</param>
    /// <param name="enumerator">Receives the list; its receiver releases it.</param>
    /// <returns>An HRESULT.</returns>
    [LibraryImport("shell32.dll")]
    internal static unsafe partial int SHCreateStdEnumFmtEtc(uint count, FORMATETC* formats, nint* enumerator);
}
