using System.Text;
using BetterClipboard.Core.Updates;
using BetterClipboard.Windows.Packaging;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// The files the Microsoft Store edition's update switch leaves for the next BetterClipboard (CLAUDE.md §2.47): the marker
/// File Explorer's start reads its arguments from, and the helper's log the next start logs again. Each is taken once
/// (read, then deleted), and neither ever throws at a start.
/// </summary>
public sealed class StoreUpdateFilesTests : IDisposable
{
    /// <summary>A package full name the switch could start from.</summary>
    private const string Old = "Nucs.BetterClipboard_1.2.16.0_x64__mgez7y7xa0my4";

    /// <summary>A fixed "now" for the marker's age.</summary>
    private static readonly DateTime Now = new(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>A folder of this test's own, deleted afterwards.</summary>
    private readonly string folder = Directory.CreateTempSubdirectory("bc-test-store-update-files-").FullName;

    /// <summary>Removes the test's folder.</summary>
    public void Dispose() => Directory.Delete(folder, recursive: true);

    /// <summary>
    /// A fresh marker gives its arguments and is gone afterwards, so the user's next start from the Start menu is a plain
    /// start again.
    /// </summary>
    [Fact]
    public void Marker_IsTakenOnce()
    {
        string arguments = StoreUpdateRestart.ArgumentsFor(Old, 2, 77);
        string path = Write(StoreUpdateMarker.FileName, StoreUpdateMarker.Format(Now, arguments));

        Assert.Equal(arguments.Split(' '), StoreUpdateFiles.TakeMarker(path, Now.AddSeconds(4)));
        Assert.False(File.Exists(path));
        Assert.Null(StoreUpdateFiles.TakeMarker(path, Now.AddSeconds(5)));
    }

    /// <summary>
    /// A marker that is stale, smuggles another switch, or is longer than any marker gives nothing, and is deleted all the
    /// same: it can never count later.
    /// </summary>
    /// <param name="kind">Which bad marker.</param>
    [Theory]
    [InlineData("stale")]
    [InlineData("another switch")]
    [InlineData("too long")]
    public void BadMarker_GivesNothing_AndIsDeleted(string kind)
    {
        string arguments = StoreUpdateRestart.ArgumentsFor(Old, 1, 5);
        string text = kind switch
        {
            "stale" => StoreUpdateMarker.Format(Now - StoreUpdateMarker.MaxAge - TimeSpan.FromSeconds(1), arguments),
            "another switch" => StoreUpdateMarker.Format(Now, arguments + " --exit"),
            _ => StoreUpdateMarker.Format(Now, arguments) + new string('\n', StoreUpdateMarker.MaxLength),
        };
        string path = Write(StoreUpdateMarker.FileName, text);

        Assert.Null(StoreUpdateFiles.TakeMarker(path, Now));
        Assert.False(File.Exists(path));
    }

    /// <summary>No marker, or one another process holds open without sharing, gives nothing; the held one stays for later.</summary>
    [Fact]
    public void MissingOrHeldMarker_GivesNothing()
    {
        Assert.Null(StoreUpdateFiles.TakeMarker(Path.Combine(folder, StoreUpdateMarker.FileName), Now));
        Assert.Null(StoreUpdateFiles.TakeMarker(Path.Combine(folder, "no such folder", StoreUpdateMarker.FileName), Now));

        string path = Write(StoreUpdateMarker.FileName, StoreUpdateMarker.Format(Now, StoreUpdateRestart.ArgumentsFor(Old, 1, 5)));
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Null(StoreUpdateFiles.TakeMarker(path, Now));
        }

        Assert.True(File.Exists(path));
        Assert.Throws<ArgumentNullException>(() => StoreUpdateFiles.TakeMarker(null!, Now));
    }

    /// <summary>The helper's log comes back line by line, with its levels, and is deleted.</summary>
    [Fact]
    public void HelperLog_IsTakenOnce()
    {
        string path = Write(StoreUpdateSwitch.LogFileName,
            "2026-12-21 12:00:01.000 INF Store update switch: helper started.\r\n"
            + "2026-12-21 12:00:02.500 WRN 1 other process(es) of the package still run after 60 s.\r\n"
            + "2026-12-21 12:00:03.000 ERR The helper failed: something.\r\n");

        var lines = StoreUpdateFiles.TakeHelperLog(path);
        Assert.Equal(
            [StoreUpdateLogLevel.Info, StoreUpdateLogLevel.Warning, StoreUpdateLogLevel.Error],
            lines.Select(line => line.Level));
        Assert.Equal("Store update switch: helper started.", lines[0].Text);
        Assert.False(File.Exists(path));
        Assert.Empty(StoreUpdateFiles.TakeHelperLog(path));
    }

    /// <summary>
    /// A log larger than the cap is read from its end: the newest lines, the first (likely cut) one dropped, so a helper
    /// that wrote for days never makes a start read megabytes.
    /// </summary>
    [Fact]
    public void LongHelperLog_IsReadFromItsEnd()
    {
        var text = new StringBuilder();
        int last = 0;
        while (text.Length <= StoreUpdateFiles.MaxLogBytes + 10_000)
        {
            last++;
            text.Append("2026-12-21 12:00:00.000 INF line ").Append(last).Append("\r\n");
        }

        string path = Write(StoreUpdateSwitch.LogFileName, text.ToString());
        var lines = StoreUpdateFiles.TakeHelperLog(path);

        Assert.Equal(StoreUpdateRestart.MaxLogLines, lines.Count);
        Assert.Equal($"line {last}", lines[^1].Text);
        Assert.All(lines, line => Assert.NotNull(line.Stamp));
        Assert.False(File.Exists(path));
    }

    /// <summary>No log, or one another process holds open without sharing, gives nothing; the held one stays for the next start.</summary>
    [Fact]
    public void MissingOrHeldHelperLog_GivesNothing()
    {
        Assert.Empty(StoreUpdateFiles.TakeHelperLog(Path.Combine(folder, StoreUpdateSwitch.LogFileName)));
        Assert.Empty(StoreUpdateFiles.TakeHelperLog(Path.Combine(folder, "no such folder", StoreUpdateSwitch.LogFileName)));

        string path = Write(StoreUpdateSwitch.LogFileName, "2026-12-21 12:00:01.000 INF held\r\n");
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Empty(StoreUpdateFiles.TakeHelperLog(path));
        }

        Assert.True(File.Exists(path));
        Assert.Throws<ArgumentNullException>(() => StoreUpdateFiles.TakeHelperLog(null!));
    }

    /// <summary>
    /// Only the helper's answers that every later attempt of the same process would give again stop the process's attempts:
    /// a helper PowerShell cannot compile (its constrained language mode), one that runs inside the package, and a setup the
    /// helper refuses. Every other answer is worth another try at the next quiet moment.
    /// </summary>
    [Fact]
    public void LastingHelperExits_AreTheOnesThatWouldRepeat()
    {
        var lasting = Enum.GetValues<StoreUpdateHelperExit>().Where(exit => StoreUpdateSwitch.IsLasting((int)exit)).ToArray();
        Assert.Equal([StoreUpdateHelperExit.SetupFailed, StoreUpdateHelperExit.InsidePackage, StoreUpdateHelperExit.InvalidSetup], lasting);
        Assert.False(StoreUpdateSwitch.IsLasting(-1));
        Assert.False(StoreUpdateSwitch.IsLasting(99));
    }

    /// <summary>Writes a file of the test's folder as UTF-8 without a byte order mark, as the helper writes.</summary>
    /// <param name="name">The file's name.</param>
    /// <param name="text">Its text.</param>
    /// <returns>Its path.</returns>
    private string Write(string name, string text)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }
}
