using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace BetterClipboard.Windows.Interop;

/// <summary>
/// The declaration needed to ask Windows which folder a path leads to: .NET opens files only, and
/// <see cref="GetFileInformationByHandle"/> wants a handle.
/// </summary>
internal static partial class NativeMethods
{
    /// <summary><c>FILE_READ_ATTRIBUTES</c>: enough for a file's identity, and never in the way of another program.</summary>
    internal const uint FILE_READ_ATTRIBUTES = 0x0080;

    /// <summary><c>FILE_SHARE_READ</c> | <c>FILE_SHARE_WRITE</c> | <c>FILE_SHARE_DELETE</c>: others may do anything meanwhile.</summary>
    internal const uint FILE_SHARE_EVERYTHING = 0x0007;

    /// <summary><c>OPEN_EXISTING</c>: never creates anything.</summary>
    internal const uint OPEN_EXISTING = 3;

    /// <summary><c>FILE_FLAG_BACKUP_SEMANTICS</c>: what <c>CreateFile</c> wants to hear before it opens a folder; needs no privilege.</summary>
    internal const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;

    /// <summary>Opens a file or, with <see cref="FILE_FLAG_BACKUP_SEMANTICS"/>, a folder.</summary>
    /// <param name="lpFileName">The path.</param>
    /// <param name="dwDesiredAccess">What the handle may do (<see cref="FILE_READ_ATTRIBUTES"/>).</param>
    /// <param name="dwShareMode">What others may do meanwhile (<see cref="FILE_SHARE_EVERYTHING"/>).</param>
    /// <param name="lpSecurityAttributes">0: not inherited by child processes.</param>
    /// <param name="dwCreationDisposition"><see cref="OPEN_EXISTING"/>.</param>
    /// <param name="dwFlagsAndAttributes">Flags.</param>
    /// <param name="hTemplateFile">0.</param>
    /// <returns>The handle; an invalid one when Windows refuses (ask <see cref="Marshal.GetLastPInvokeError"/>).</returns>
    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    internal static partial SafeFileHandle CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode, nint lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, nint hTemplateFile);
}
