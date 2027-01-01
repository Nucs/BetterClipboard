using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using static BetterClipboard.Windows.Interop.NativeMethods;

namespace BetterClipboard.Windows.Shell;

/// <summary>
/// Hands the data of a drag (<see cref="DragDataObject"/>) to COM so that other programs' questions never wait for, or hold
/// up, the UI thread.
/// </summary>
/// <remarks>
/// COM calls an object where it was handed over. The object is therefore handed over on a thread of the pool, which belongs to
/// COM's multithreaded part: a program that takes twenty pictures is answered by one of COM's own threads, while the panel
/// stays alive and Windows' drag goes on.
/// </remarks>
public static class DragData
{
    /// <summary>Gives a WinRT data package a data object that offers these formats in place of the package's own content.</summary>
    /// <param name="package">A <c>DataPackage</c>, as WinUI hands it out when a drag starts.</param>
    /// <param name="formats">The formats, the best first.</param>
    /// <param name="taken">Told each format's name when a program takes it, on any thread; for the log.</param>
    /// <exception cref="ArgumentNullException"><paramref name="package"/> or <paramref name="formats"/> is <see langword="null"/>.</exception>
    /// <exception cref="COMException">The package, or COM, refused the object.</exception>
    public static unsafe void Give(global::Windows.ApplicationModel.DataTransfer.DataPackage package, IReadOnlyList<DragFormat> formats, Action<string>? taken = null)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(formats);
        nint data = CreateForThisThread(formats, taken);
        nint inspectable = 0;
        nint provider = 0;
        try
        {
            inspectable = WinRT.MarshalInspectable<object>.FromManaged(package);
            Guid wanted = typeof(IOleDataObjectProvider).GUID;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(inspectable, in wanted, out provider));
            var typed = ComInterfaceMarshaller<IOleDataObjectProvider>.ConvertToManaged((void*)provider)!;
            Marshal.ThrowExceptionForHR(typed.SetDataObject(data));
        }
        finally
        {
            foreach (nint pointer in (ReadOnlySpan<nint>)[provider, inspectable, data])
            {
                if (pointer != 0)
                {
                    Marshal.Release(pointer);
                }
            }
        }
    }

    /// <summary>Creates a drag's data object and gives this thread a pointer to it.</summary>
    /// <param name="formats">The formats, the best first.</param>
    /// <param name="taken">Told each format's name when a program takes it.</param>
    /// <returns>An <c>IDataObject</c> for this thread's apartment; the caller releases it.</returns>
    /// <exception cref="COMException">COM could not hand the object over.</exception>
    internal static nint CreateForThisThread(IReadOnlyList<DragFormat> formats, Action<string>? taken)
    {
        // Written down on a pool thread (see the class remarks), read back here. The wait is a few microseconds: nothing of the
        // formats is made yet.
        nint stream = Task.Run(() => WriteDown(new DragDataObject(formats, taken))).GetAwaiter().GetResult();
        Marshal.ThrowExceptionForHR(CoGetInterfaceAndReleaseStream(stream, IID_IDataObject, out nint pointer));
        return pointer;
    }

    /// <summary>Writes a data object down for another apartment.</summary>
    /// <param name="data">The object.</param>
    /// <returns>The stream to read it from, once.</returns>
    /// <exception cref="COMException">COM refused.</exception>
    private static unsafe nint WriteDown(DragDataObject data)
    {
        nint unknown = (nint)ComInterfaceMarshaller<IOleDataObject>.ConvertToUnmanaged(data);
        try
        {
            Marshal.ThrowExceptionForHR(CoMarshalInterThreadInterfaceInStream(IID_IDataObject, unknown, out nint stream));
            return stream;
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }
}
