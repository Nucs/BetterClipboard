using System.Runtime.CompilerServices;
using BetterClipboard.Windows.Diagnostics;
using BetterClipboard.Windows.Shell;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// A .NET process of the same runtime as the tests, frozen in a known method: this test program itself, started again with
/// <see cref="Variable"/> set, whose module initializer then holds its main thread in <see cref="Hold"/> before any test
/// framework runs (CLAUDE.md §2.86). The stack reader's tests read it as the crash watcher reads a frozen BetterClipboard.
/// </summary>
internal static class FrozenTarget
{
    /// <summary>The environment variable that makes this program a frozen target instead of a test run.</summary>
    public const string Variable = "BC_TEST_FROZEN_TARGET";

    /// <summary>
    /// Runs before <c>Main</c> in every start of this test program: a normal test run goes on at once; a start with
    /// <see cref="Variable"/> set holds its main thread in <see cref="Hold"/> until it is ended.
    /// </summary>
#pragma warning disable CA2255 // A module initializer in a test program on purpose: it is the only code that runs before the test framework's Main.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Initialize()
    {
        if (Environment.GetEnvironmentVariable(Variable) == "1")
        {
            Hold();
        }
    }

    /// <summary>Waits forever on the main thread, like a UI thread stuck on a wait: the frame the tests look for.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Hold() => Thread.Sleep(Timeout.Infinite);
}

/// <summary>
/// Tests for the reader of a frozen app's UI thread stack (<see cref="FrozenStackReader"/>, CLAUDE.md §2.86): against a real
/// frozen .NET process (<see cref="FrozenTarget"/>), and the refusals for a process that is not the one asked for or not one
/// of this runtime.
/// </summary>
public sealed class FrozenStackReaderTests
{
    /// <summary>
    /// The stack of a frozen .NET process's main thread is read whole, down to the method it is stuck in, and the process is
    /// let go again (it still runs after the read).
    /// </summary>
    [Fact]
    public void Read_GivesTheStack_OfAFrozenProcess()
    {
        string program = Path.ChangeExtension(typeof(FrozenTarget).Assembly.Location, ".exe");
        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [FrozenTarget.Variable] = "1" };
        using var started = QuietProcess.Start(program, string.Empty, Path.GetTempPath(), noConsoleWindow: true, environment: environment);
        int id = started.Id;
        using var target = WatchedProcess.Adopt(started.DetachHandle(), id);
        try
        {
            long ticks = WatchedProcess.StartTicksOf(target.Handle);

            // Read until the main thread reached the hold: the process needs a moment to start its runtime.
            FrozenStack result = FrozenStack.Failed("not read yet");
            var deadline = DateTime.UtcNow + CrashTestWait.Deadline;
            while (DateTime.UtcNow < deadline)
            {
                result = FrozenStackReader.Read(id, ticks);
                if (result.Stack?.Contains("FrozenTarget.Hold", StringComparison.Ordinal) == true)
                {
                    break;
                }

                Thread.Sleep(100);
            }

            Assert.True(result.Stack is not null, $"no stack: {result.Problem}");
            var lines = result.Stack!.Split('\n');
            Assert.Contains(lines, line => line.StartsWith("   at BetterClipboard.Windows.Tests.FrozenTarget.Hold(", StringComparison.Ordinal));
            Assert.Contains(lines, line => line.StartsWith("   at BetterClipboard.Windows.Tests.FrozenTarget.Initialize(", StringComparison.Ordinal));
            Assert.Null(result.Problem);
            Assert.False(target.HasExited);
        }
        finally
        {
            target.TryEnd(0, out _);
        }
    }

    /// <summary>A process that is not the one asked for (another start time: its id was reused) is not read.</summary>
    [Fact]
    public void Read_RefusesAnotherProcessWithTheId()
    {
        using var standIn = StandIn.Start();

        var result = FrozenStackReader.Read(standIn.Id, standIn.StartTicks + 1);

        Assert.Null(result.Stack);
        Assert.Contains("not the frozen app", result.Problem, StringComparison.Ordinal);
    }

    /// <summary>A process without this runtime (a native program) is not read: no debugging library of its own is loaded for it.</summary>
    [Fact]
    public void Read_RefusesAProcessWithoutThisRuntime()
    {
        using var standIn = StandIn.Start();

        var result = FrozenStackReader.Read(standIn.Id, standIn.StartTicks);

        Assert.Null(result.Stack);
        Assert.Contains("runtime", result.Problem, StringComparison.Ordinal);
    }

    /// <summary>The helper's command line is exactly what its reader parses; anything else is refused without a read.</summary>
    [Fact]
    public void Command_ParsesItsOwnArguments_AndRefusesOthers()
    {
        var arguments = FrozenStackCommand.Arguments(1234, 5678, @"C:\BC-TEST\out.txt");
        Assert.Equal([FrozenStackCommand.Switch, "1234:5678", @"C:\BC-TEST\out.txt"], arguments);
        Assert.True(FrozenStackCommand.Matches(arguments));
        Assert.Equal(FrozenStackCommand.BadArguments, FrozenStackCommand.Run([FrozenStackCommand.Switch, "1234", @"C:\BC-TEST\out.txt"]));
        Assert.Equal(FrozenStackCommand.BadArguments, FrozenStackCommand.Run([FrozenStackCommand.Switch, "1234:5678", "relative.txt"]));
        Assert.Equal(FrozenStackCommand.BadArguments, FrozenStackCommand.Run([FrozenStackCommand.Switch, "0:5678", @"C:\BC-TEST\out.txt"]));
        Assert.False(FrozenStackCommand.Matches(["--watch-crashes"]));
    }

    /// <summary>
    /// The debugging library is loaded only from the reader's own runtime folder (a self-contained copy: every release) or
    /// another version of the same shared installation (a framework-dependent build): never from a folder beside a
    /// self-contained copy, another installation, another framework or a drive's root.
    /// </summary>
    /// <param name="appRuntime">The folder of the app's <c>coreclr.dll</c>.</param>
    /// <param name="ownRuntime">The folder of the reader's <c>System.Private.CoreLib.dll</c>.</param>
    /// <param name="trusted">Whether the library there may be loaded.</param>
    [Theory]
    [InlineData(@"C:\Users\u\AppData\Local\Programs\BetterClipboard", @"C:\Users\u\AppData\Local\Programs\BetterClipboard", true)]
    [InlineData(@"C:\Users\u\AppData\Local\Programs\BetterClipboard", @"c:\users\u\appdata\local\programs\betterclipboard\", true)]
    [InlineData(@"C:\Users\u\AppData\Local\Programs\Other", @"C:\Users\u\AppData\Local\Programs\BetterClipboard", false)]
    [InlineData(@"C:\Users\u\AppData\Local\Programs\BetterClipboard\sub", @"C:\Users\u\AppData\Local\Programs\BetterClipboard", false)]
    [InlineData(@"C:\Program Files\dotnet\shared\Microsoft.NETCore.App\10.0.1", @"C:\Program Files\dotnet\shared\Microsoft.NETCore.App\10.0.2", true)]
    [InlineData(@"C:\Users\u\.dotnet\shared\Microsoft.NETCore.App\10.0.1", @"C:\Program Files\dotnet\shared\Microsoft.NETCore.App\10.0.1", false)]
    [InlineData(@"C:\Program Files\dotnet\shared\Microsoft.WindowsDesktop.App\10.0.1", @"C:\Program Files\dotnet\shared\Microsoft.NETCore.App\10.0.1", false)]
    [InlineData(@"C:\", @"C:\", false)]
    public void IsTrustedRuntimeFolder_OnlyItsOwnFolder_OrOneSharedInstallation(string appRuntime, string ownRuntime, bool trusted)
    {
        Assert.Equal(trusted, FrozenStackReader.IsTrustedRuntimeFolder(appRuntime, ownRuntime));
    }
}
