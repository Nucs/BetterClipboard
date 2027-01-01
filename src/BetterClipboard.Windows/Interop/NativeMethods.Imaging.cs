using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace BetterClipboard.Windows.Interop;

/// <summary>What the pictures need of COM: a way to a WinRT bitmap's pixels that copies nothing.</summary>
internal static partial class NativeMethods
{
    /// <summary>
    /// The memory behind a locked WinRT bitmap (memorybuffer.h). WinRT itself hands pixels out only as copies in managed memory, where
    /// several megabytes for each picture wait for the garbage collector.
    /// </summary>
    [GeneratedComInterface]
    [Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D")]
    internal unsafe partial interface IMemoryBufferByteAccess
    {
        /// <summary>
        /// Gives the memory's address. It is valid only as long as the reference it was asked from is not disposed: a pointer kept longer
        /// reads and writes somebody else's memory.
        /// </summary>
        /// <param name="value">Receives the address of the first byte.</param>
        /// <param name="capacity">Receives how many bytes there are.</param>
        /// <returns>An HRESULT; <c>RO_E_CLOSED</c> once the reference is disposed.</returns>
        [PreserveSig]
        int GetBuffer(byte** value, uint* capacity);
    }
}
