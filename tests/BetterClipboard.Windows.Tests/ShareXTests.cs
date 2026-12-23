using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using BetterClipboard.Core.Integrations;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.Services;
using BetterClipboard.Core.Storage;
using BetterClipboard.Windows.Imaging;
using BetterClipboard.Windows.Integrations;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace BetterClipboard.Windows.Tests;

/// <summary>
/// Tests for ShareX's folder patterns: the ShareX name tokens, the fixed root in front of a pattern, and
/// the minimal set of folders to watch.
/// </summary>
public sealed class ShareXFolderRuleTests
{
    /// <summary>
    /// A rule accepts exactly the folders its pattern can expand to: date tokens are digits, free-text
    /// tokens one folder name, arguments are skipped, and case-sensitive tokens (<c>%Y</c>) or a <c>%</c>
    /// that starts no token are literal.
    /// </summary>
    /// <param name="pattern">ShareX subfolder pattern.</param>
    /// <param name="folder">Folder of the file relative to the root ("" = directly in it).</param>
    /// <param name="expected">Whether ShareX could have saved there.</param>
    [Theory]
    [InlineData("%y-%mo", "2026-09", true)]
    [InlineData("%y-%mo", "Camera-Roll", false)]
    [InlineData("%y-%mo", "2026-09\\nested", false)]
    [InlineData("%y-%mo", "", false)]
    [InlineData("", "", true)]
    [InlineData("", "2026-09", false)]
    [InlineData("%pn\\%y", "Code\\2026", true)]
    [InlineData("%pn\\%y", "Code\\26", false)]
    [InlineData("Shots-%ra{10}", "Shots-AbC123xYz9", true)]
    [InlineData("Shots-%ra{10}", "Other-AbC123xYz9", false)]
    [InlineData("%mon2 %yy", "September 26", true)]
    [InlineData("%y\\%mo\\%d", "2026\\09\\25", true)]
    [InlineData("%Y", "%Y", true)]
    [InlineData("%Y", "2026", false)]
    [InlineData("100%", "100%", true)]
    [InlineData("%t", "", true)]
    public void Contains_FollowsTheShareXPattern(string pattern, string folder, bool expected)
    {
        var rule = new ShareXFolderRule(@"C:\Shots", pattern);
        var file = folder.Length == 0 ? @"C:\Shots\a.png" : $@"C:\Shots\{folder}\a.png";
        Assert.Equal(expected, rule.Contains(file));
    }

    /// <summary>The root matches case-insensitively and only as a whole folder name.</summary>
    [Fact]
    public void Contains_ComparesTheRootLikeWindows()
    {
        var rule = new ShareXFolderRule(@"C:\Shots\", "%y-%mo");
        Assert.Equal(@"C:\Shots", rule.Root);
        Assert.True(rule.Contains(@"c:\SHOTS\2026-09\A.PNG"));
        Assert.False(rule.Contains(@"C:\ShotsX\2026-09\a.png"));
        Assert.False(rule.Contains(@"relative\2026-09\a.png"));
        Assert.Throws<ArgumentException>(() => new ShareXFolderRule(@"relative\root", "%y"));
    }

    /// <summary>The default pattern becomes two digit groups.</summary>
    [Fact]
    public void ToRegex_DefaultPattern() => Assert.Equal(@"^\d{4}-\d{2}$", ShareXFolderRule.ToRegex("%y-%mo"));

    /// <summary>Rules compare by root (any case) and pattern (exact), so a re-located installation can be diffed.</summary>
    [Fact]
    public void Equality_IgnoresRootCaseOnly()
    {
        Assert.Equal(new ShareXFolderRule(@"C:\Shots", "%y"), new ShareXFolderRule(@"c:\shots\", "%y"));
        Assert.NotEqual(new ShareXFolderRule(@"C:\Shots", "%y"), new ShareXFolderRule(@"C:\Shots", "%Y"));
        Assert.Single(new[] { new ShareXFolderRule(@"C:\A", ""), new ShareXFolderRule(@"C:\a", "") }.Distinct());
    }

    /// <summary>Each root is watched once, and never inside another watched root.</summary>
    [Fact]
    public void MinimalRoots_DropsDuplicatesAndNestedFolders()
    {
        var roots = ShareXFolderRule.MinimalRoots(
        [
            new ShareXFolderRule(@"C:\A", "%y"),
            new ShareXFolderRule(@"C:\A\B", ""),
            new ShareXFolderRule(@"C:\AB", ""),
            new ShareXFolderRule(@"c:\a", "%pn"),
        ]);
        Assert.Equal([@"C:\A", @"C:\AB"], roots);
    }

    /// <summary>
    /// The fixed root ends before the first real token — never at a literal <c>%</c>, which would widen the
    /// watch to a whole drive — and a pattern with nothing fixed and absolute is refused.
    /// </summary>
    /// <param name="pattern">Expanded override pattern.</param>
    /// <param name="root">Expected root, or <see langword="null"/> when refused.</param>
    /// <param name="relative">Expected subfolder pattern.</param>
    [Theory]
    [InlineData(@"D:\Shots\%y-%mo", @"D:\Shots", "%y-%mo")]
    [InlineData(@"D:\Shots\Game-%pn\%y", @"D:\Shots", @"Game-%pn\%y")]
    [InlineData(@"D:\100%\Shots\%y", @"D:\100%\Shots", "%y")]
    [InlineData(@"D:\Shots", @"D:\Shots", "")]
    [InlineData(@"D:\Shots\", @"D:\Shots", "")]
    [InlineData(@"D:\%y", @"D:\", "%y")]
    [InlineData(@"\\server\share\Shots\%y", @"\\server\share\Shots", "%y")]
    [InlineData(@"%y\Shots", null, null)]
    [InlineData(@"relative\%y", null, null)]
    [InlineData("  ", null, null)]
    public void SplitPattern_FindsTheFixedRoot(string pattern, string? root, string? relative)
    {
        var parts = ShareXLocator.SplitPattern(pattern);
        Assert.Equal(root, parts?.Root);
        Assert.Equal(relative, parts?.Relative);
        Assert.Equal(root, ShareXLocator.FixedPrefix(pattern));
    }

    /// <summary>
    /// Special folders (any case) and environment variables expand; name tokens stay. Uses
    /// LocalApplicationData because it exists for every profile — GetFolderPath returns "" for a known
    /// folder that does not exist (Pictures can be missing on a CI runner's profile).
    /// </summary>
    [Fact]
    public void ExpandFolderVariables_LikeShareX()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Assert.Equal(Path.Combine(local, "%y"), ShareXLocator.ExpandFolderVariables(@"%localapplicationdata%\%y"));
        Assert.Equal(Environment.GetEnvironmentVariable("USERPROFILE") + @"\Shots", ShareXLocator.ExpandFolderVariables(@"%USERPROFILE%\Shots"));
        Assert.Equal("", ShareXLocator.ExpandFolderVariables(""));
    }
}

/// <summary>
/// Tests for <see cref="ShareXLocator.Resolve"/> against fake ShareX layouts in a temp folder: the
/// personal-folder precedence, ApplicationConfig/HotkeysConfig settings, and robustness to bad files.
/// </summary>
public sealed class ShareXLocatorTests : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "BetterClipboard.Tests", Guid.NewGuid().ToString("N"));
    private readonly string documents;
    private readonly string localAppData;
    private readonly string install;

    /// <summary>Creates the fake Documents, LocalAppData and program folders (no ShareX files yet).</summary>
    public ShareXLocatorTests()
    {
        documents = Directory.CreateDirectory(Path.Combine(temp, "Documents")).FullName;
        localAppData = Directory.CreateDirectory(Path.Combine(temp, "LocalAppData")).FullName;
        install = Path.Combine(temp, "Program Files", "ShareX");
    }

    /// <summary>Deletes the fake layout.</summary>
    public void Dispose()
    {
        try
        {
            Directory.Delete(temp, recursive: true);
        }
        catch (IOException)
        {
            // Best effort.
        }
    }

    /// <summary>No program folder and no personal folder: ShareX is not there (no tab, nothing watched).</summary>
    [Fact]
    public void Resolve_NothingThere_IsNotFound()
    {
        var found = ShareXLocator.Resolve(Inputs());
        Assert.False(found.IsInstalled);
        Assert.Empty(found.Folders);
        Assert.Empty(found.WatchFolders);

        // Where it would be, so that somebody can wait for it: the usual place, or the one the registry names. Nobody knows
        // it when Windows does not say where the documents are.
        Assert.Equal(Path.Combine(documents, "ShareX"), found.PersonalFolder);
        Assert.Equal(ShareXInstallation.NotFoundReason, found.DetectedBy);
        var elsewhere = Path.Combine(documents, "elsewhere");
        Assert.Equal(elsewhere, ShareXLocator.Resolve(Inputs(registryPersonalPath: elsewhere)).PersonalFolder);
        Assert.Equal(string.Empty, ShareXLocator.Resolve(new ShareXLocatorInputs(null, null, string.Empty, localAppData, "test")).PersonalFolder);
        Assert.Equal(string.Empty, ShareXInstallation.NotFound.PersonalFolder);
    }

    /// <summary>A personal folder with no settings means ShareX's defaults: Screenshots\yyyy-MM.</summary>
    [Fact]
    public void Resolve_PersonalFolderOnly_UsesDefaults()
    {
        var personal = Directory.CreateDirectory(Path.Combine(documents, "ShareX")).FullName;
        var found = ShareXLocator.Resolve(Inputs());
        Assert.True(found.IsInstalled);
        Assert.Null(found.ExecutablePath);
        Assert.Equal(personal, found.PersonalFolder);
        Assert.Equal([new ShareXFolderRule(Path.Combine(personal, "Screenshots"), "%y-%mo")], found.Folders);
        Assert.Equal("-thumbnail", found.ThumbnailSuffix);
        Assert.Equal("test", found.DetectedBy);
    }

    /// <summary>Installed but never started (no personal folder yet): installed, with the default folder to wait for.</summary>
    [Fact]
    public void Resolve_InstalledNeverStarted()
    {
        CreateInstall();
        var found = ShareXLocator.Resolve(Inputs(install));
        Assert.True(found.IsInstalled);
        Assert.Equal(Path.Combine(install, "ShareX.exe"), found.ExecutablePath);
        Assert.Equal(Path.Combine(documents, "ShareX", "Screenshots"), found.Folders.Single().Root);
    }

    /// <summary>Portable beats the registry value, which beats PersonalPath.cfg, which beats the default.</summary>
    [Fact]
    public void Resolve_PersonalFolderPrecedence()
    {
        CreateInstall();
        var configured = Directory.CreateDirectory(Path.Combine(temp, "FromCfg")).FullName;
        Directory.CreateDirectory(Path.Combine(documents, "ShareX"));
        File.WriteAllText(Path.Combine(documents, "ShareX", "PersonalPath.cfg"), configured + Environment.NewLine);
        Assert.Equal(configured, ShareXLocator.Resolve(Inputs(install)).PersonalFolder);

        var registry = Directory.CreateDirectory(Path.Combine(temp, "FromRegistry")).FullName;
        Assert.Equal(registry, ShareXLocator.Resolve(Inputs(install, registry)).PersonalFolder);

        File.WriteAllText(Path.Combine(install, "Portable"), string.Empty);
        Assert.Equal(Path.Combine(install, "ShareX"), ShareXLocator.Resolve(Inputs(install, registry)).PersonalFolder);
    }

    /// <summary>PersonalPath.cfg next to the exe wins over the one in Documents, and relative entries are relative to the exe.</summary>
    [Fact]
    public void Resolve_CfgNextToExe_RelativeToProgramFolder()
    {
        CreateInstall();
        File.WriteAllText(Path.Combine(install, "PersonalPath.cfg"), "Data");
        Directory.CreateDirectory(Path.Combine(documents, "ShareX"));
        File.WriteAllText(Path.Combine(documents, "ShareX", "PersonalPath.cfg"), Path.Combine(temp, "Loser"));
        Assert.Equal(Path.Combine(install, "Data"), ShareXLocator.Resolve(Inputs(install)).PersonalFolder);
    }

    /// <summary>The pre-migration PersonalPath.cfg in %LOCALAPPDATA%\ShareX is still honored.</summary>
    [Fact]
    public void Resolve_LegacyCfgInLocalAppData()
    {
        var legacy = Directory.CreateDirectory(Path.Combine(temp, "Legacy")).FullName;
        Directory.CreateDirectory(Path.Combine(localAppData, "ShareX"));
        File.WriteAllText(Path.Combine(localAppData, "ShareX", "PersonalPath.cfg"), legacy);
        CreateInstall();
        Assert.Equal(legacy, ShareXLocator.Resolve(Inputs(install)).PersonalFolder);
    }

    /// <summary>
    /// ApplicationConfig.json: a missing custom folder falls back to CustomScreenshotsPath2, the subfolder
    /// patterns (incl. an explicitly empty one and the window-title one) become rules, and the default task
    /// settings add an override folder and a thumbnail name. Comments and trailing commas are tolerated.
    /// </summary>
    [Fact]
    public void Resolve_ReadsApplicationConfig()
    {
        var personal = Directory.CreateDirectory(Path.Combine(documents, "ShareX")).FullName;
        var fallback = Directory.CreateDirectory(Path.Combine(temp, "Fallback")).FullName;
        var overrideRoot = Path.Combine(temp, "Override");
        WriteJson(Path.Combine(personal, "ApplicationConfig.json"), $$"""
            {
              // a hand edit may leave comments
              "UseCustomScreenshotsPath": true,
              "CustomScreenshotsPath": {{Json(Path.Combine(temp, "Missing"))}},
              "CustomScreenshotsPath2": {{Json(fallback)}},
              "SaveImageSubFolderPattern": "",
              "SaveImageSubFolderPatternWindow": "%pn",
              "DefaultTaskSettings": {
                "OverrideScreenshotsFolder": true,
                "ScreenshotsFolder": {{Json(overrideRoot + @"\%y")}},
                "ImageSettings": { "ThumbnailName": "_thumb", },
              },
            }
            """);

        var found = ShareXLocator.Resolve(Inputs());
        Assert.Equal(
            [new ShareXFolderRule(fallback, ""), new ShareXFolderRule(fallback, "%pn"), new ShareXFolderRule(overrideRoot, "%y")],
            found.Folders);
        Assert.Equal("_thumb", found.ThumbnailSuffix);
        Assert.Equal([fallback, overrideRoot], found.WatchFolders);
    }

    /// <summary>An existing custom primary folder wins over the fallback; a disabled custom path is ignored.</summary>
    [Fact]
    public void Resolve_CustomPathPrimaryAndDisabled()
    {
        var personal = Directory.CreateDirectory(Path.Combine(documents, "ShareX")).FullName;
        var primary = Directory.CreateDirectory(Path.Combine(temp, "Primary")).FullName;
        var fallback = Directory.CreateDirectory(Path.Combine(temp, "Fallback")).FullName;
        var config = Path.Combine(personal, "ApplicationConfig.json");
        WriteJson(config, $$"""{ "UseCustomScreenshotsPath": true, "CustomScreenshotsPath": {{Json(primary)}}, "CustomScreenshotsPath2": {{Json(fallback)}} }""");
        Assert.Equal(primary, ShareXLocator.Resolve(Inputs()).Folders.Single().Root);

        WriteJson(config, $$"""{ "UseCustomScreenshotsPath": false, "CustomScreenshotsPath": {{Json(primary)}} }""");
        Assert.Equal(Path.Combine(personal, "Screenshots"), ShareXLocator.Resolve(Inputs()).Folders.Single().Root);
    }

    /// <summary>Hotkeys that override the folder add rules (from HotkeysConfig.json, or the custom path ApplicationConfig names).</summary>
    [Fact]
    public void Resolve_HotkeyOverrides()
    {
        var personal = Directory.CreateDirectory(Path.Combine(documents, "ShareX")).FullName;
        var hotkeyRoot = Path.Combine(temp, "Hotkey");
        WriteJson(Path.Combine(personal, "HotkeysConfig.json"), $$"""
            {
              "Hotkeys": [
                { "TaskSettings": { "OverrideScreenshotsFolder": true, "ScreenshotsFolder": {{Json(hotkeyRoot + @"\%y-%mo")}} } },
                { "TaskSettings": { "OverrideScreenshotsFolder": false, "ScreenshotsFolder": {{Json(Path.Combine(temp, "NotUsed"))}} } },
                { "TaskSettings": { "OverrideScreenshotsFolder": true, "ScreenshotsFolder": "%y\\relative" } },
                "not an object"
              ]
            }
            """);
        var found = ShareXLocator.Resolve(Inputs());
        Assert.Equal([new ShareXFolderRule(Path.Combine(personal, "Screenshots"), "%y-%mo"), new ShareXFolderRule(hotkeyRoot, "%y-%mo")], found.Folders);

        var custom = Path.Combine(temp, "custom-hotkeys.json");
        WriteJson(custom, $$"""{ "Hotkeys": [ { "TaskSettings": { "OverrideScreenshotsFolder": true, "ScreenshotsFolder": {{Json(Path.Combine(temp, "Custom"))}} } } ] }""");
        WriteJson(Path.Combine(personal, "ApplicationConfig.json"), $$"""{ "CustomHotkeysConfigPath": {{Json(custom)}} }""");
        Assert.Equal(Path.Combine(temp, "Custom"), ShareXLocator.Resolve(Inputs()).Folders[^1].Root);
    }

    /// <summary>Unreadable settings degrade to ShareX's defaults instead of hiding ShareX.</summary>
    [Fact]
    public void Resolve_BrokenJson_FallsBackToDefaults()
    {
        var personal = Directory.CreateDirectory(Path.Combine(documents, "ShareX")).FullName;
        File.WriteAllText(Path.Combine(personal, "ApplicationConfig.json"), "{ not json");
        File.WriteAllText(Path.Combine(personal, "HotkeysConfig.json"), "[1, 2");
        var found = ShareXLocator.Resolve(Inputs());
        Assert.True(found.IsInstalled);
        Assert.Equal([new ShareXFolderRule(Path.Combine(personal, "Screenshots"), "%y-%mo")], found.Folders);
    }

    /// <summary>
    /// Another program holds one of ShareX's settings files for a moment (a scanner that looks at what ShareX just wrote):
    /// the folders in it are found all the same. They used to be taken for ShareX's defaults, and for up to five minutes
    /// nobody watched the folder in which ShareX really saves.
    /// </summary>
    /// <param name="file">The file that is held.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData("ApplicationConfig.json")]
    [InlineData("HotkeysConfig.json")]
    [InlineData("PersonalPath.cfg")]
    public async Task Resolve_SettingsHeldForAMoment_AreReadAllTheSame(string file)
    {
        // The settings may be elsewhere, which a file in the default folder says; that one is read first.
        var home = Directory.CreateDirectory(Path.Combine(documents, "ShareX")).FullName;
        var personal = Directory.CreateDirectory(Path.Combine(temp, "Personal")).FullName;
        File.WriteAllText(Path.Combine(home, "PersonalPath.cfg"), personal);
        var primary = Directory.CreateDirectory(Path.Combine(temp, "Primary")).FullName;
        var hotkeyRoot = Path.Combine(temp, "Hotkey");
        WriteJson(Path.Combine(personal, "ApplicationConfig.json"), $$"""{ "UseCustomScreenshotsPath": true, "CustomScreenshotsPath": {{Json(primary)}} }""");
        WriteJson(Path.Combine(personal, "HotkeysConfig.json"), $$"""{ "Hotkeys": [ { "TaskSettings": { "OverrideScreenshotsFolder": true, "ScreenshotsFolder": {{Json(hotkeyRoot)}} } } ] }""");
        string held = Path.Combine(file == "PersonalPath.cfg" ? home : personal, file);
        var holder = new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None);
        var letsGo = Task.Run(async () =>
        {
            await Task.Delay(400);
            await holder.DisposeAsync();
        }, TestContext.Current.CancellationToken);
        var found = ShareXLocator.Resolve(Inputs());
        await letsGo;
        Assert.Equal([primary, hotkeyRoot], found.WatchFolders);
    }

    /// <summary>A settings file that somebody holds for long is not waited for: ShareX's defaults have to do until it is free.</summary>
    [Fact]
    public void Resolve_SettingsHeldForLong_FallBackToDefaultsSoon()
    {
        var personal = Directory.CreateDirectory(Path.Combine(documents, "ShareX")).FullName;
        var config = Path.Combine(personal, "ApplicationConfig.json");
        WriteJson(config, $$"""{ "UseCustomScreenshotsPath": true, "CustomScreenshotsPath": {{Json(temp)}} }""");
        using var holder = new FileStream(config, FileMode.Open, FileAccess.Read, FileShare.None);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(Path.Combine(personal, "Screenshots"), ShareXLocator.Resolve(Inputs()).Folders.Single().Root);
        Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(3));
    }

    /// <summary>
    /// Special folders in a custom path expand (the folder need not exist without a fallback). Only the
    /// path is computed — nothing is created or watched in the real profile.
    /// </summary>
    [Fact]
    public void Resolve_ExpandsSpecialFolders()
    {
        var personal = Directory.CreateDirectory(Path.Combine(documents, "ShareX")).FullName;
        WriteJson(Path.Combine(personal, "ApplicationConfig.json"), """{ "UseCustomScreenshotsPath": true, "CustomScreenshotsPath": "%LocalApplicationData%\\BC-TEST-ShareX" }""");
        Assert.Equal(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BC-TEST-ShareX"),
            ShareXLocator.Resolve(Inputs()).Folders.Single().Root);
    }

    /// <summary>
    /// The override variable points the integration at a fake personal folder and ignores the machine's
    /// real ShareX — what isolated dev runs rely on.
    /// </summary>
    [Fact]
    public void Locate_OverrideVariable_ReplacesTheRealInstall()
    {
        var personal = Directory.CreateDirectory(Path.Combine(temp, "FakeShareX")).FullName;
        var previous = Environment.GetEnvironmentVariable(ShareXLocator.PersonalFolderOverrideVariable);
        Environment.SetEnvironmentVariable(ShareXLocator.PersonalFolderOverrideVariable, personal);
        try
        {
            var found = ShareXLocator.Locate();
            Assert.True(found.IsInstalled);
            Assert.Null(found.ExecutablePath);
            Assert.Equal(personal, found.PersonalFolder);
            Assert.Contains(ShareXLocator.PersonalFolderOverrideVariable, found.DetectedBy, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(ShareXLocator.PersonalFolderOverrideVariable, previous);
        }
    }

    /// <summary>Candidates: image extensions (any case), not thumbnails, only in the rules' folders.</summary>
    [Fact]
    public void IsScreenshotFile_FiltersByExtensionThumbnailAndFolder()
    {
        var shareX = new ShareXInstallation(true, null, temp, [new ShareXFolderRule(@"C:\Shots", "%y-%mo")], "-thumbnail", "test");
        Assert.True(shareX.IsScreenshotFile(@"C:\Shots\2026-09\Code_x1.PNG"));
        Assert.True(shareX.IsScreenshotFile(@"C:\Shots\2026-09\Code_x1.webp"));
        Assert.False(shareX.IsScreenshotFile(@"C:\Shots\2026-09\Code_x1-thumbnail.jpg"));
        Assert.False(shareX.IsScreenshotFile(@"C:\Shots\2026-09\Recording.mp4"));
        Assert.False(shareX.IsScreenshotFile(@"C:\Shots\Other\Code_x1.png"));
        Assert.False(ShareXInstallation.NotFound.IsScreenshotFile(@"C:\Shots\2026-09\Code_x1.png"));
    }

    /// <summary>Creates the fake program folder with an (empty) ShareX.exe.</summary>
    private void CreateInstall()
    {
        Directory.CreateDirectory(install);
        File.WriteAllBytes(Path.Combine(install, "ShareX.exe"), []);
    }

    /// <summary>Locator inputs over the fake layout.</summary>
    /// <param name="installDirectory">Program folder, if "installed".</param>
    /// <param name="registryPersonalPath">The registry value, if set.</param>
    /// <returns>The inputs.</returns>
    private ShareXLocatorInputs Inputs(string? installDirectory = null, string? registryPersonalPath = null) =>
        new(installDirectory, registryPersonalPath, documents, localAppData, "test");

    /// <summary>A JSON string literal for a path (escapes backslashes).</summary>
    /// <param name="value">Value.</param>
    /// <returns>The literal with quotes.</returns>
    private static string Json(string value) => System.Text.Json.JsonSerializer.Serialize(value);

    /// <summary>Writes a settings file (UTF-8 with BOM, like ShareX).</summary>
    /// <param name="path">File.</param>
    /// <param name="json">Content.</param>
    private static void WriteJson(string path, string json) => File.WriteAllText(path, json, new System.Text.UTF8Encoding(true));
}

/// <summary>
/// Tests for <see cref="ShareXScreenshotWatcher"/> on a temp folder laid out like ShareX's: one import per
/// save, no half-written files, the skip rules, the "handled" signal, catch-up, and folders created later.
/// </summary>
public sealed class ShareXScreenshotWatcherTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "BetterClipboard.Tests", Guid.NewGuid().ToString("N"), "Screenshots");
    private readonly string month;
    private readonly ShareXInstallation installation;
    private readonly ConcurrentQueue<ClipCapture> delivered = new();
    private readonly ConcurrentQueue<DateTimeOffset> handled = new();

    /// <summary>Creates the screenshots root with a month folder.</summary>
    public ShareXScreenshotWatcherTests()
    {
        month = Directory.CreateDirectory(Path.Combine(root, "2026-09")).FullName;
        installation = new ShareXInstallation(true, @"C:\Program Files\ShareX\ShareX.exe", Path.GetDirectoryName(root)!, [new ShareXFolderRule(root, "%y-%mo")], "-thumbnail", "test");
    }

    /// <summary>Deletes the temp tree.</summary>
    public void Dispose()
    {
        try
        {
            Directory.Delete(Path.GetDirectoryName(root)!, recursive: true);
        }
        catch (IOException)
        {
            // Best effort.
        }
    }

    /// <summary>A saved screenshot becomes exactly one ShareX capture: original PNG bytes plus a DIBV5, attributed to ShareX.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Watch_ImportsASavedScreenshotOnce()
    {
        using var watcher = CreateWatcher();
        watcher.Start();
        Assert.Equal([root], watcher.WatchedFolders);

        var png = await PngAsync(40, 30, 1);
        await File.WriteAllBytesAsync(Path.Combine(month, "Code_AbCdEf1234.png"), png, TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => delivered.Count == 1);
        await Task.Delay(600, TestContext.Current.CancellationToken); // late events of the same save must not import it again

        var capture = Assert.Single(delivered);
        Assert.Equal(ClipOrigin.ShareX, capture.Origin);
        Assert.Equal("ShareX", capture.Source!.ProcessName);
        Assert.Equal(installation.ExecutablePath, capture.Source.ExecutablePath);
        Assert.Equal([ClipFormatNames.Png, ClipFormatNames.DibV5], capture.Formats.Select(f => f.Name));
        Assert.Equal(png, capture.Formats[0].Data);
        Assert.Equal(capture.CapturedAtUtc, Assert.Single(handled));

        // The file and its details as read (CLAUDE.md §2.49): the card's menu acts on it, its details outlive it.
        var file = capture.File!;
        Assert.Equal(Path.Combine(month, "Code_AbCdEf1234.png"), file.Path);
        Assert.Equal(png.Length, file.SizeBytes);
        Assert.Equal("PNG", file.Format);
        Assert.Equal(capture.CapturedAtUtc, file.ModifiedUtc);
        Assert.NotNull(file.CreatedUtc);
    }

    /// <summary>
    /// A program that ShareX runs on a new screenshot (an "action", an optimizer) can open it for writing at any moment, also
    /// while BetterClipboard reads it, and can rename and delete it. The reading used to keep it out: that program failed. And
    /// nothing is imported before the file is whole.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Watch_NeverKeepsAnotherProgramOut_AndWaitsForTheEnd()
    {
        using var watcher = CreateWatcher();
        watcher.Start();

        // Large, so that reading it takes a while: whoever keeps others out meanwhile is caught.
        var png = await PngAsync(1800, 1400, 4);
        var path = Path.Combine(month, "optimized.png");
        await using (var first = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
        {
            first.Write(png, 0, png.Length / 2);
        }

        // Well past the settle delay, while the watcher tries the half file again and again: every open must succeed.
        var start = DateTime.UtcNow;
        int opened = 0;
        while (DateTime.UtcNow - start < TimeSpan.FromMilliseconds(1_500) || opened <= 100)
        {
            Assert.True(DateTime.UtcNow - start < TimeSpan.FromSeconds(5), $"Only {opened} opens within 5 s.");
            await using (new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read))
            {
                opened++;
            }

            // Room for the watcher, or it would only ever meet the writer.
            Thread.SpinWait(20_000);
        }

        Assert.Empty(delivered);
        await using (var rest = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read))
        {
            rest.Write(png, png.Length / 2, png.Length - (png.Length / 2));
        }

        await WaitUntilAsync(() => delivered.Count == 1);
        await Task.Delay(400, TestContext.Current.CancellationToken);
        Assert.Equal(png, Assert.Single(delivered).Formats[0].Data);
    }

    /// <summary>While ShareX still holds the file open for writing, nothing is read; the complete file is imported once it closes.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Watch_WaitsForTheWriterToFinish()
    {
        using var watcher = CreateWatcher();
        watcher.Start();
        var png = await PngAsync(64, 48, 2);
        using (var writer = new FileStream(Path.Combine(month, "partial.png"), FileMode.CreateNew, FileAccess.Write, FileShare.Read))
        {
            writer.Write(png, 0, png.Length / 2);
            writer.Flush();
            await Task.Delay(700, TestContext.Current.CancellationToken); // well past the settle delay
            Assert.Empty(delivered);
            writer.Write(png, png.Length / 2, png.Length - (png.Length / 2));
        }

        await WaitUntilAsync(() => delivered.Count == 1);
        await Task.Delay(400, TestContext.Current.CancellationToken);
        Assert.Equal(png, Assert.Single(delivered).Formats[0].Data);
    }

    /// <summary>
    /// Thumbnails, non-images, images outside ShareX's folder pattern and animated GIFs (recordings) are
    /// skipped; the recording still counts as handled so the catch-up never retries it.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Watch_SkipsThumbnailsOtherFilesAndRecordings()
    {
        using var watcher = CreateWatcher();
        watcher.Start();
        var png = await PngAsync(16, 16, 3);
        await File.WriteAllBytesAsync(Path.Combine(month, "shot-thumbnail.png"), png, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(month, "notes.txt"), "BC-TEST", TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(Path.Combine(month, "recording.mp4"), [0, 0, 0, 24], TestContext.Current.CancellationToken);
        Directory.CreateDirectory(Path.Combine(root, "Camera-Roll"));
        await File.WriteAllBytesAsync(Path.Combine(root, "Camera-Roll", "photo.png"), png, TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(Path.Combine(month, "recording.gif"), await AnimatedGifAsync(), TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => handled.Count == 1); // the GIF was read and skipped

        var sentinel = await PngAsync(20, 10, 4);
        await File.WriteAllBytesAsync(Path.Combine(month, "real.png"), sentinel, TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => delivered.Count == 1);
        await Task.Delay(300, TestContext.Current.CancellationToken);

        Assert.Equal(sentinel, Assert.Single(delivered).Formats[0].Data);
        Assert.Equal(2, handled.Count);
    }

    /// <summary>A screenshot the history refused (capture paused) is still reported as handled, with its write time.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Watch_RefusedScreenshot_IsStillHandled()
    {
        using var watcher = CreateWatcher(accept: false);
        watcher.Start();
        var path = Path.Combine(month, "paused.png");
        await File.WriteAllBytesAsync(path, await PngAsync(8, 8, 5), TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => !handled.IsEmpty);
        Assert.Equal(new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero), Assert.Single(handled));
    }

    /// <summary>
    /// A look for missed files imports only those written after the marker, oldest first, capped to the newest N; what the cap
    /// left out stays out, and nothing comes twice, however often it looks.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task CatchUp_NewerThanMarker_OldestFirst_Capped()
    {
        var now = DateTime.UtcNow;
        for (int hours = 4; hours >= 1; hours--)
        {
            var path = Path.Combine(month, $"shot{hours}.png");
            await File.WriteAllBytesAsync(path, await PngAsync(8, 8, (byte)(10 + hours)), TestContext.Current.CancellationToken);
            File.SetLastWriteTimeUtc(path, now.AddHours(-hours));
        }

        await File.WriteAllBytesAsync(Path.Combine(month, "shot-thumbnail.png"), await PngAsync(8, 8, 99), TestContext.Current.CancellationToken);

        int limit = 2;
        var since = new DateTimeOffset(now.AddHours(-3.5), TimeSpan.Zero);
        var ledger = new FileLedger(since);
        using var watcher = CreateWatcher(ledger: ledger, limit: () => limit);
        watcher.LookFrom(since);
        await WaitUntilAsync(() => ledger.Read().Mark.UtcDateTime == now.AddHours(-1));
        Assert.Equal([now.AddHours(-2), now.AddHours(-1)], delivered.Select(c => c.CapturedAtUtc.UtcDateTime));

        // Again without a cap: the two are known, and so is the one the cap left out. Only the one that is new arrives.
        limit = 0;
        var path4 = Path.Combine(month, "shot0.png");
        await File.WriteAllBytesAsync(path4, await PngAsync(8, 8, 20), TestContext.Current.CancellationToken);
        File.SetLastWriteTimeUtc(path4, now.AddMinutes(-1));
        watcher.LookFrom(since);
        await WaitUntilAsync(() => ledger.Read().Mark.UtcDateTime == now.AddMinutes(-1));
        Assert.Equal([now.AddHours(-2), now.AddHours(-1), now.AddMinutes(-1)], delivered.Select(c => c.CapturedAtUtc.UtcDateTime));
        Assert.Equal(0, ledger.HoldCount);
    }

    /// <summary>
    /// A file that another program holds costs the others nothing: the next one is in at once, where it used to wait for ten
    /// seconds. The held one comes as soon as it is let go, though nothing tells of that, and is not reported before; also when
    /// that takes longer than an incomplete file is tried, after which it used to be forgotten.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Watch_AHeldFile_HoldsUpNobody_AndComesOnceItIsFree()
    {
        var ledger = new FileLedger(DateTimeOffset.UtcNow.AddMinutes(-1));
        var patience = TimeSpan.FromMilliseconds(500);
        using var watcher = CreateWatcher(ledger: ledger, readTimeout: patience);
        watcher.Start();
        var path = Path.Combine(month, "held.png");
        using (SaveHeld(path, await PngAsync(12, 12, 30)))
        {
            await Task.Delay(300, TestContext.Current.CancellationToken);
            var saved = DateTime.UtcNow;
            await File.WriteAllBytesAsync(Path.Combine(month, "next.png"), await PngAsync(12, 12, 31), TestContext.Current.CancellationToken);
            await WaitUntilAsync(() => delivered.Count == 1);
            Assert.InRange(DateTime.UtcNow - saved, TimeSpan.Zero, TimeSpan.FromSeconds(5));
            Assert.EndsWith("next.png", delivered.Single().File!.Path, StringComparison.Ordinal);
            Assert.Single(handled);

            // An end right now: the mark is still before the held one, and the next one is known.
            var page = ledger.Read();
            Assert.True(page.Mark < new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero));
            Assert.Single(page.Beyond);
            await Task.Delay(patience * 3, TestContext.Current.CancellationToken);
            Assert.Single(handled);
        }

        await WaitUntilAsync(() => delivered.Count == 2 && handled.Count == 2);
        Assert.EndsWith("held.png", delivered.Last().File!.Path, StringComparison.Ordinal);
        await WaitUntilAsync(() => ledger.HoldCount == 0);
        Assert.Empty(ledger.Read().Beyond);
    }

    /// <summary>
    /// A file that never becomes a picture is given up after its time and counts as dealt with, so it does not hold the mark
    /// back for good; written once more, it is a new one.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Watch_AFileThatStaysBroken_IsGivenUp()
    {
        var ledger = new FileLedger(DateTimeOffset.UtcNow.AddMinutes(-1));
        using var watcher = CreateWatcher(ledger: ledger, readTimeout: TimeSpan.FromMilliseconds(600));
        watcher.Start();
        var png = await PngAsync(12, 12, 32);
        var path = Path.Combine(month, "broken.png");
        await File.WriteAllBytesAsync(path, png[..20], TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => handled.Count == 1 && ledger.HoldCount == 0);
        Assert.Empty(delivered);
        Assert.Equal(new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero), ledger.Read().Mark);
        await File.WriteAllBytesAsync(path, png, TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => delivered.Count == 1);
    }

    /// <summary>
    /// When the history cannot store anything, a hundred waiting files do not keep a processor busy: they pause together,
    /// longer each time. A screenshot taken then is still tried at once, and with the first success all of them come in.
    /// </summary>
    /// <returns>A task.</returns>
    /// <exception cref="IOException">Never out of the test: the history's failure.</exception>
    [Fact]
    public async Task Watch_WhenNothingCanBeStored_EveryFileWaits_AndNoneIsLost()
    {
        const int files = 40;
        bool full = true;
        int tries = 0;
        var ledger = new FileLedger(DateTimeOffset.UtcNow.AddMinutes(-1));
        var stored = new ConcurrentQueue<string>();
        using var watcher = new ShareXScreenshotWatcher(installation, capture =>
        {
            Interlocked.Increment(ref tries);
            if (Volatile.Read(ref full))
            {
                throw new IOException("BC-TEST");
            }

            stored.Enqueue(Path.GetFileName(capture.File!.Path));
            return Task.FromResult(true);
        }, () => long.MaxValue, ledger) { SettleDelay = TimeSpan.FromMilliseconds(50) };
        for (int i = 0; i < files; i++)
        {
            await File.WriteAllBytesAsync(Path.Combine(month, $"{i:00}.png"), await PngAsync(10, 10, (byte)i), TestContext.Current.CancellationToken);
        }

        watcher.Start();
        watcher.LookFrom(ledger.Since);
        await WaitUntilAsync(() => Volatile.Read(ref tries) >= 4);
        await Task.Delay(1_500, TestContext.Current.CancellationToken);
        Assert.InRange(Volatile.Read(ref tries), 4, 8);
        Assert.Empty(ledger.Read().Beyond);

        // Each of these is tried at once, and with each the pause of all doubles: by the last it is minutes long.
        const int live = 9;
        for (int i = 0; i < live; i++)
        {
            int before = Volatile.Read(ref tries);
            await File.WriteAllBytesAsync(Path.Combine(month, $"live{i}.png"), await PngAsync(10, 10, (byte)(90 + i)), TestContext.Current.CancellationToken);
            await WaitUntilAsync(() => Volatile.Read(ref tries) > before);
        }

        Assert.True(ScreenshotIntake.RestAfter(Volatile.Read(ref tries)) > TimeSpan.FromMinutes(1));
        Volatile.Write(ref full, false);
        await File.WriteAllBytesAsync(Path.Combine(month, "last.png"), await PngAsync(10, 10, 80), TestContext.Current.CancellationToken);
        for (var end = DateTime.UtcNow.AddSeconds(20); stored.Count < files + live + 1 || ledger.HoldCount > 0;)
        {
            Assert.True(DateTime.UtcNow < end, $"{stored.Count} stored, {ledger.HoldCount} held, {tries} tries.");
            await Task.Delay(25, TestContext.Current.CancellationToken);
        }

        Assert.Equal(files + live + 1, stored.Distinct().Count());
        Assert.Equal(files + live + 1, stored.Count);
        Assert.Empty(ledger.Read().Beyond);
    }

    /// <summary>
    /// What the ledger says is true at every single step, not only when somebody happens to look: at each of its changes, on
    /// the very thread that makes it, whatever it counts as dealt with was stored before. Through a look for missed files, new
    /// ones in between, and one that cannot be stored at first.
    /// </summary>
    /// <returns>A task.</returns>
    /// <exception cref="IOException">Never out of the test: the history's failure.</exception>
    [Fact]
    public async Task EveryStepOfTheLedger_IsTrue()
    {
        var began = DateTime.UtcNow.AddMinutes(-10);
        var ledger = new FileLedger(new DateTimeOffset(began, TimeSpan.Zero));
        var times = new ConcurrentDictionary<string, DateTimeOffset>();
        var stored = new ConcurrentDictionary<string, bool>();
        var wrong = new ConcurrentQueue<string>();
        int steps = 0, refused = 0;
        ledger.Changed += () =>
        {
            Interlocked.Increment(ref steps);
            var page = ledger.Read();
            foreach (var (name, written) in times)
            {
                if ((written <= page.Mark || page.Beyond.Any(stamp => stamp.WrittenUtc == written)) && !stored.ContainsKey(name))
                {
                    wrong.Enqueue(name);
                }
            }
        };
        for (int i = 0; i < 25; i++)
        {
            await SaveAsync($"missed{i}.png", began.AddSeconds(1 + i), (byte)i);
        }

        using var watcher = new ShareXScreenshotWatcher(installation, capture =>
        {
            string name = Path.GetFileName(capture.File!.Path);
            if (name == "missed7.png" && Interlocked.Increment(ref refused) < 3)
            {
                throw new IOException("BC-TEST");
            }

            stored[name] = true;
            return Task.FromResult(true);
        }, () => long.MaxValue, ledger) { SettleDelay = TimeSpan.FromMilliseconds(30) };
        watcher.Start();
        watcher.LookFrom(ledger.Since);
        for (int i = 0; i < 6; i++)
        {
            await SaveAsync($"live{i}.png", began.AddMinutes(1).AddSeconds(i), (byte)(100 + i));
            await Task.Delay(40, TestContext.Current.CancellationToken);
        }

        await WaitUntilAsync(() => stored.Count == 31 && ledger.HoldCount == 0);
        Assert.Empty(wrong);
        Assert.InRange(steps, 31 * 3, int.MaxValue);
        Assert.Equal(new DateTimeOffset(began.AddMinutes(1).AddSeconds(5), TimeSpan.Zero), ledger.Read().Mark);

        // Its time first, so that the ledger's word on it is judged from its first event on.
        async Task SaveAsync(string name, DateTime written, byte seed)
        {
            var made = Path.Combine(month, name + ".being-made");
            await File.WriteAllBytesAsync(made, await PngAsync(10 + (seed % 7), 10, seed), TestContext.Current.CancellationToken);
            File.SetLastWriteTimeUtc(made, written);
            times[name] = new DateTimeOffset(written, TimeSpan.Zero);
            File.Move(made, Path.Combine(month, name));
        }
    }

    /// <summary>
    /// The rule for giving a held file up: one of today is tried all day, one from before only for a while, and nothing at once.
    /// The pauses after the history failed: short at first, five minutes at most.
    /// </summary>
    [Fact]
    public void Patience_AndPauses()
    {
        TimeSpan minute = TimeSpan.FromMinutes(1), day = TimeSpan.FromDays(1);
        Assert.False(ScreenshotIntake.IsHopeless(9 * minute, 30 * day));
        Assert.True(ScreenshotIntake.IsHopeless(10 * minute, 30 * day));
        Assert.False(ScreenshotIntake.IsHopeless(23 * 60 * minute, 23 * 60 * minute));
        Assert.True(ScreenshotIntake.IsHopeless(day, day));
        Assert.True(ScreenshotIntake.IsHopeless(day, -day)); // written tomorrow, says its drive
        Assert.Equal([100, 200, 400, 300_000, 300_000], ((int[])[1, 2, 3, 13, 1_000]).Select(n => ScreenshotIntake.RestAfter(n).TotalMilliseconds));
    }

    /// <summary>
    /// A folder that does not exist yet is not watched; once it exists it is, by itself. <see cref="ShareXScreenshotWatcher.Update"/>
    /// says whether ShareX's folders are other ones, and the ones that stay are watched on meanwhile.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Update_PicksUpAFolderCreatedLater()
    {
        var later = Path.Combine(Path.GetDirectoryName(root)!, "Later");
        var withLater = installation with { Folders = [.. installation.Folders, new ShareXFolderRule(later, "")] };
        using var watcher = CreateWatcher(withLater);
        watcher.Start();
        Assert.Equal([root], watcher.WatchedFolders);
        Assert.False(watcher.Update(withLater));

        // By itself, as soon as it is there (its parent folder is watched for it).
        Directory.CreateDirectory(later);
        await WaitUntilAsync(() => watcher.WatchedFolders.SequenceEqual([root, later]));
        Assert.False(watcher.Update(withLater));

        await File.WriteAllBytesAsync(Path.Combine(later, "direct.png"), await PngAsync(8, 8, 6), TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => delivered.Count == 1);

        // ShareX saves elsewhere from now on; what it saved there before anybody watched is found.
        var other = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(root)!, "Other")).FullName;
        await File.WriteAllBytesAsync(Path.Combine(other, "first.png"), await PngAsync(8, 8, 7), TestContext.Current.CancellationToken);
        var withOther = installation with { Folders = [new ShareXFolderRule(other, ""), new ShareXFolderRule(later, "")] };
        Assert.True(watcher.Update(withOther));
        Assert.Equal([other, later], watcher.WatchedFolders);
        await WaitUntilAsync(() => delivered.Count == 2);
        await File.WriteAllBytesAsync(Path.Combine(later, "second.png"), await PngAsync(8, 8, 8), TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(Path.Combine(month, "nobody's.png"), await PngAsync(8, 8, 9), TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => delivered.Count == 3);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.Equal(["direct.png", "first.png", "second.png"], delivered.Select(c => Path.GetFileName(c.File!.Path)).Order());
    }

    /// <summary>
    /// For some minutes BetterClipboard did not know one of ShareX's folders (its settings were read too late), and saw a newer
    /// screenshot in another one meanwhile: what was saved in the unknown one is found once it is known, although it is older.
    /// The look for it used to begin at the newest screenshot.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Update_FindsWhatWasSavedWhileAFolderWasUnknown()
    {
        var clock = new ManualClock(DateTimeOffset.UtcNow.AddMinutes(-20));
        var other = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(root)!, "Other")).FullName;
        using var watcher = CreateWatcher(ledger: new FileLedger(clock.GetUtcNow(), null, clock), time: clock);
        watcher.Start();
        clock.Advance(TimeSpan.FromMinutes(10));
        var now = clock.GetUtcNow();
        await SaveAsAsync(Path.Combine(other, "unknown.png"), 1, now.AddMinutes(-4));
        await SaveAsAsync(Path.Combine(other, "from before.png"), 2, now.AddMinutes(-30));
        await SaveAsAsync(Path.Combine(month, "known.png"), 3, now.AddSeconds(-10));
        await WaitUntilAsync(() => delivered.Count == 1);

        var both = installation with { Folders = [.. installation.Folders, new ShareXFolderRule(other, "")] };
        Assert.True(watcher.Update(both));
        await WaitUntilAsync(() => delivered.Count == 2);

        // From here on the folder is known: an older file that is copied in is nobody's.
        Assert.False(watcher.Update(both));
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.Equal(["known.png", "unknown.png"], delivered.Select(c => Path.GetFileName(c.File!.Path)).Order());
    }

    /// <summary>Puts a complete screenshot in its place at once, with the write time it would have.</summary>
    /// <param name="path">The file.</param>
    /// <param name="seed">Varies the pixels.</param>
    /// <param name="written">When it was written.</param>
    /// <returns>A task.</returns>
    internal static async Task SaveAsAsync(string path, byte seed, DateTimeOffset written)
    {
        var aside = Path.Combine(Path.GetTempPath(), $"BC-TEST {Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(aside, await PngAsync(8, 8, seed), TestContext.Current.CancellationToken);
        File.SetLastWriteTimeUtc(aside, written.UtcDateTime);
        File.Move(aside, path);
    }

    /// <summary>
    /// ShareX's folder is deleted, renamed away or replaced while it is watched (see the Screenshots folder's test of the same
    /// name): the new one is watched by itself, and a second folder of ShareX's never stops being watched.
    /// </summary>
    /// <param name="how">What happens to the folder.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData("deleted")]
    [InlineData("renamed away")]
    [InlineData("replaced")]
    public async Task Watch_FollowsThePath_WhateverHappensToTheFolder(string how)
    {
        var personal = Path.GetDirectoryName(root)!;
        var other = Directory.CreateDirectory(Path.Combine(personal, "Other")).FullName;
        var outside = Directory.CreateDirectory(Path.Combine(personal, "Elsewhere")).FullName;
        int lost = 0;
        using var watcher = CreateWatcher(installation with { Folders = [.. installation.Folders, new ShareXFolderRule(other, "")] });
        watcher.EventsLost += (_, _) => Interlocked.Increment(ref lost);
        watcher.Start();
        Assert.Equal([root, other], watcher.WatchedFolders);

        await ChangeFolderAsync(root, outside, how);
        await WaitUntilAsync(() => Volatile.Read(ref lost) > 0 && watcher.WatchedFolders.Count == 2);
        Directory.CreateDirectory(month);
        await File.WriteAllBytesAsync(Path.Combine(month, "one.png"), await PngAsync(12, 12, 1), TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => delivered.Count == 1);
        await File.WriteAllBytesAsync(Path.Combine(other, "two.png"), await PngAsync(12, 12, 2), TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => delivered.Count == 2);
    }

    /// <summary>
    /// Changes a watched folder under its watcher, and leaves an empty folder of its name there. Retried while Windows still
    /// lets go of the old one.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <param name="outside">Another folder, for the old one to go to (as "Old").</param>
    /// <param name="how">"deleted", "renamed away", or "replaced" (by a folder that was made elsewhere).</param>
    /// <returns>A task.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="how"/> is none of the three.</exception>
    internal static async Task ChangeFolderAsync(string folder, string outside, string how)
    {
        switch (how)
        {
            case "deleted":
                DeleteFolder(folder);
                await Task.Delay(100, TestContext.Current.CancellationToken);
                Directory.CreateDirectory(folder);
                break;
            case "renamed away":
                Directory.Move(folder, Path.Combine(outside, "Old"));
                await Task.Delay(100, TestContext.Current.CancellationToken);
                Directory.CreateDirectory(folder);
                break;
            case "replaced":
                var made = Directory.CreateDirectory(Path.Combine(outside, "New")).FullName;
                Directory.Move(folder, Path.Combine(outside, "Old"));
                Directory.Move(made, folder);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(how), how, "Unknown change.");
        }
    }

    /// <summary>Deletes a folder with everything in it, trying again while another handle still has something of it.</summary>
    /// <param name="folder">The folder; nothing happens when it is gone already.</param>
    /// <exception cref="IOException">It could not be deleted for two seconds.</exception>
    internal static void DeleteFolder(string folder)
    {
        for (int attempt = 0; Directory.Exists(folder); attempt++)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 100)
            {
                Thread.Sleep(20);
            }
        }
    }

    /// <summary>
    /// Saves a file that another program holds from its first event on: it gets its name while it is held, so no watcher is
    /// ever quick enough to read it before.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="bytes">Its content.</param>
    /// <param name="written">Its write time; <see langword="null"/> for now.</param>
    /// <returns>What holds it: nobody can read it until this is disposed, which raises no event.</returns>
    internal static FileStream SaveHeld(string path, byte[] bytes, DateTime? written = null)
    {
        var made = path + ".being-made";
        File.WriteAllBytes(made, bytes);
        if (written is { } time)
        {
            File.SetLastWriteTimeUtc(made, time);
        }

        var held = new FileStream(made, FileMode.Open, FileAccess.Read, FileShare.Delete);
        File.Move(made, path);
        return held;
    }

    /// <summary>Creates a watcher that records deliveries and handled times.</summary>
    /// <param name="target">Installation (default: the test layout).</param>
    /// <param name="accept">What the fake history answers.</param>
    /// <param name="ledger">Which files are dealt with (default: everything up to now).</param>
    /// <param name="limit">The catch-up limit (default: none).</param>
    /// <param name="readTimeout">How long an incomplete file is tried (default: 10 s).</param>
    /// <param name="time">The clock (default: the system's).</param>
    /// <returns>The watcher (not started).</returns>
    private ShareXScreenshotWatcher CreateWatcher(ShareXInstallation? target = null, bool accept = true, FileLedger? ledger = null, Func<int>? limit = null, TimeSpan? readTimeout = null, TimeProvider? time = null)
    {
        var watcher = new ShareXScreenshotWatcher(
            target ?? installation,
            capture =>
            {
                if (accept)
                {
                    delivered.Enqueue(capture);
                }

                return Task.FromResult(accept);
            },
            () => 64L * 1024 * 1024,
            ledger)
        {
            SettleDelay = TimeSpan.FromMilliseconds(50),
            ReadTimeout = readTimeout ?? TimeSpan.FromSeconds(10),
            CatchUpLimit = limit ?? (() => 0),
            Time = time ?? TimeProvider.System,
        };
        watcher.Handled += (_, when) => handled.Enqueue(when);
        return watcher;
    }

    /// <summary>Encodes a small opaque image as a real PNG.</summary>
    /// <param name="width">Width.</param>
    /// <param name="height">Height.</param>
    /// <param name="seed">Varies the pixels.</param>
    /// <returns>PNG bytes.</returns>
    internal static Task<byte[]> PngAsync(int width, int height, byte seed) =>
        ImageCodec.ToPngAsync(DibImage.ToBmpFile(DibImage.CreateDibV5(Pixels(width, height, seed), width, height)), TestContext.Current.CancellationToken);

    /// <summary>Encodes a two-frame GIF (what a ShareX GIF screen recording is; the Snipping tab's tests reuse it).</summary>
    /// <returns>GIF bytes.</returns>
    internal static async Task<byte[]> AnimatedGifAsync()
    {
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.GifEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, 8, 8, 96, 96, Pixels(8, 8, 1));
        await encoder.GoToNextFrameAsync();
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, 8, 8, 96, 96, Pixels(8, 8, 200));
        await encoder.FlushAsync();
        stream.Seek(0);
        var buffer = await stream.ReadAsync(new global::Windows.Storage.Streams.Buffer((uint)stream.Size), (uint)stream.Size, InputStreamOptions.None);
        return buffer.ToArray();
    }

    /// <summary>Opaque BGRA pixels varied by <paramref name="seed"/>.</summary>
    /// <param name="width">Width.</param>
    /// <param name="height">Height.</param>
    /// <param name="seed">Seed.</param>
    /// <returns>Top-down BGRA8.</returns>
    private static byte[] Pixels(int width, int height, byte seed)
    {
        var pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = (byte)(seed + i);
            pixels[i + 1] = seed;
            pixels[i + 2] = (byte)(i / 4);
            pixels[i + 3] = 255;
        }

        return pixels;
    }

    /// <summary>Polls until <paramref name="condition"/> holds (10 s cap).</summary>
    /// <param name="condition">Condition.</param>
    /// <returns>A task.</returns>
    /// <exception cref="TimeoutException">It never held.</exception>
    internal static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("The condition did not become true within 10 s.");
            }

            await Task.Delay(25, TestContext.Current.CancellationToken);
        }
    }
}

/// <summary>
/// Tests for <see cref="ShareXIntegration"/> over a real history service: the catch-up marker's life cycle
/// (first activation, restart catch-up, off clears it) and the not-installed case.
/// </summary>
public sealed class ShareXIntegrationTests : IAsyncLifetime
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "BetterClipboard.Tests", Guid.NewGuid().ToString("N"));
    private string month = null!;
    private ShareXInstallation installation = null!;
    private ClipHistoryService history = null!;

    /// <summary>Creates the fake ShareX folders and a history over a temp store.</summary>
    /// <returns>A completed task.</returns>
    public ValueTask InitializeAsync()
    {
        var root = Path.Combine(temp, "Screenshots");
        month = Directory.CreateDirectory(Path.Combine(root, "2026-09")).FullName;
        installation = new ShareXInstallation(true, null, temp, [new ShareXFolderRule(root, "%y-%mo")], "-thumbnail", "test");
        var store = new ClipStore(Path.Combine(temp, "history.db"));
        store.Initialize();
        history = new ClipHistoryService(store, new WinRtImageAnalyzer(), () => new CaptureRules { Retention = RetentionPolicy.Unlimited });
        history.Start();
        return ValueTask.CompletedTask;
    }

    /// <summary>Stops the history and deletes the temp tree.</summary>
    /// <returns>A task.</returns>
    public async ValueTask DisposeAsync()
    {
        await history.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(temp, recursive: true);
        }
        catch (IOException)
        {
            // Best effort.
        }
    }

    /// <summary>
    /// First activation: the marker becomes "now" and the existing archive is not imported, while a
    /// screenshot saved afterwards arrives live and advances the marker.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task FirstActivation_NoBackfill_ThenLive()
    {
        var old = Path.Combine(month, "archive.png");
        await File.WriteAllBytesAsync(old, await ShareXScreenshotWatcherTests.PngAsync(8, 8, 1), TestContext.Current.CancellationToken);
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddHours(-1));

        var now = DateTimeOffset.UtcNow;
        await using var integration = new ShareXIntegration(history, () => long.MaxValue, () => installation, new FixedTime(now));
        await integration.StartAsync(enable: true);
        Assert.True(integration.IsWatching);
        Assert.Equal(now, Marker(await history.GetStateValueAsync(ShareXIntegration.LastSeenStateName)));

        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.Empty(await ShareXItemsAsync());

        await File.WriteAllBytesAsync(Path.Combine(month, "new.png"), await ShareXScreenshotWatcherTests.PngAsync(8, 8, 2), TestContext.Current.CancellationToken);
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => ShareXItemsAsync().Result.Count == 1);

        // The history lists the entry once its worker stored it, a moment before the integration counts it (after
        // AddAsync returns), so the count is waited for too; the Snipping tab's twin of this test failed on a GitHub
        // runner (2026-10-26) by reading it at once.
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => integration.ImportedThisSession >= 1);
        Assert.Equal(1, integration.ImportedThisSession);
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => Marker(history.GetStateValueAsync(ShareXIntegration.LastSeenStateName).Result) > now);
    }

    /// <summary>After a restart, screenshots written after the stored marker are imported; older ones are not.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Restart_CatchesUpSinceTheMarker()
    {
        // Whole seconds: the history keeps milliseconds, file times keep 100 ns ticks.
        var marker = DateTime.UtcNow.AddMinutes(-10);
        marker = new DateTime(marker.Ticks - (marker.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc);
        await history.SetStateValueAsync(ShareXIntegration.LastSeenStateName, marker.ToString("o", CultureInfo.InvariantCulture));
        var before = Path.Combine(month, "before.png");
        var after = Path.Combine(month, "after.png");
        await File.WriteAllBytesAsync(before, await ShareXScreenshotWatcherTests.PngAsync(8, 8, 3), TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(after, await ShareXScreenshotWatcherTests.PngAsync(8, 8, 4), TestContext.Current.CancellationToken);
        File.SetLastWriteTimeUtc(before, marker.AddMinutes(-1));
        File.SetLastWriteTimeUtc(after, marker.AddMinutes(1));

        await using var integration = new ShareXIntegration(history, () => long.MaxValue, () => installation);
        await integration.StartAsync(enable: true);
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => ShareXItemsAsync().Result.Count == 1);
        Assert.Equal(new DateTimeOffset(marker.AddMinutes(1), TimeSpan.Zero), (await ShareXItemsAsync()).Single().LastUsedUtc);
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => Marker(history.GetStateValueAsync(ShareXIntegration.LastSeenStateName).Result) == new DateTimeOffset(marker.AddMinutes(1), TimeSpan.Zero));
    }

    /// <summary>
    /// After a restart every screenshot saved since the marker is imported by default — until 2026-11-21 at most the 100
    /// newest (CLAUDE.md §2.62) — and under Settings' limit only the newest that many; the marker reaches the newest either way.
    /// </summary>
    /// <param name="limit">The catch-up limit (<see cref="Core.Settings.AppSettings.MaxShareXCatchUp"/>; 0 = none).</param>
    /// <param name="expected">How many of the three screenshots are imported.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(0, 3)]
    [InlineData(2, 2)]
    public async Task Restart_CatchesUpEveryScreenshot_OrTheNewestUnderALimit(int limit, int expected)
    {
        // Whole seconds: the history keeps milliseconds, file times keep 100 ns ticks.
        var marker = DateTime.UtcNow.AddMinutes(-10);
        marker = new DateTime(marker.Ticks - (marker.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc);
        await history.SetStateValueAsync(ShareXIntegration.LastSeenStateName, marker.ToString("o", CultureInfo.InvariantCulture));
        for (int i = 1; i <= 3; i++)
        {
            var path = Path.Combine(month, $"after-{i}.png");
            await File.WriteAllBytesAsync(path, await ShareXScreenshotWatcherTests.PngAsync(8, 8, (byte)(40 + i)), TestContext.Current.CancellationToken);
            File.SetLastWriteTimeUtc(path, marker.AddMinutes(i));
        }

        await using var integration = new ShareXIntegration(history, () => long.MaxValue, () => installation) { CatchUpLimit = () => limit };
        await integration.StartAsync(enable: true);
        var newest = new DateTimeOffset(marker.AddMinutes(3), TimeSpan.Zero);
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => Marker(history.GetStateValueAsync(ShareXIntegration.LastSeenStateName).Result) == newest);
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => ShareXItemsAsync().Result.Count == expected);

        // The newest ones: one minute apart, ending at the newest file's time.
        var times = (await ShareXItemsAsync()).Select(e => e.LastUsedUtc).OrderByDescending(t => t).ToList();
        Assert.Equal(Enumerable.Range(0, expected).Select(i => newest.AddMinutes(-i)), times);
    }

    /// <summary>Off stops watching and clears the marker; on again starts fresh (nothing taken while off is imported).</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Off_ClearsTheMarker_OnStartsFresh()
    {
        await using var integration = new ShareXIntegration(history, () => long.MaxValue, () => installation);
        await integration.StartAsync(enable: true);
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => !string.IsNullOrEmpty(history.GetStateValueAsync(ShareXIntegration.LastSeenStateName).Result));

        await integration.SetEnabledAsync(false);
        Assert.False(integration.IsWatching);
        Assert.Equal(string.Empty, await history.GetStateValueAsync(ShareXIntegration.LastSeenStateName));

        await File.WriteAllBytesAsync(Path.Combine(month, "while-off.png"), await ShareXScreenshotWatcherTests.PngAsync(8, 8, 5), TestContext.Current.CancellationToken);
        File.SetLastWriteTimeUtc(Path.Combine(month, "while-off.png"), DateTime.UtcNow.AddSeconds(-5));
        await integration.SetEnabledAsync(true);
        Assert.True(integration.IsWatching);
        await Task.Delay(500, TestContext.Current.CancellationToken);
        Assert.Empty(await ShareXItemsAsync());
    }

    /// <summary>
    /// The one-time search (CLAUDE.md §2.49): a ShareX picture stored before files were kept gets the file saved a few seconds
    /// from it with the same pixels, and the store marks the search done; the next start searches no more, even for a new
    /// candidate.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task EarlierScreenshot_GetsItsFileOnce()
    {
        var shareX = new SourceAppInfo("ShareX", @"C:\Program Files\ShareX\ShareX.exe", "ShareX");
        var saved = DateTime.UtcNow.AddDays(-2);
        saved = new DateTime(saved.Ticks - (saved.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc);
        var png = await ShareXScreenshotWatcherTests.PngAsync(12, 9, 21);
        var path = Path.Combine(month, "earlier.png");
        await File.WriteAllBytesAsync(path, png, TestContext.Current.CancellationToken);
        File.SetLastWriteTimeUtc(path, saved);

        // ShareX's clipboard copy of it, three seconds after the save, stored before BetterClipboard kept files.
        var copy = (await history.AddAsync(new ClipCapture
        {
            Formats = [new ClipFormatData(ClipFormatNames.Png, png)],
            CapturedAtUtc = new DateTimeOffset(saved.AddSeconds(3), TimeSpan.Zero),
            Source = shareX,
        }))!;
        Assert.Null(copy.File);

        await using (var integration = new ShareXIntegration(history, () => long.MaxValue, () => installation) { FileSearchDelay = TimeSpan.Zero })
        {
            await integration.StartAsync(enable: true);
            await ShareXScreenshotWatcherTests.WaitUntilAsync(() => !string.IsNullOrEmpty(history.GetStateValueAsync(ShareXIntegration.FilesSearchedStateName).Result));
        }

        var found = (await ShareXItemsAsync()).Single(e => e.Id == copy.Id).File!;
        Assert.Equal(path, found.Path);
        Assert.Equal(png.Length, found.SizeBytes);
        Assert.Equal(new DateTimeOffset(saved, TimeSpan.Zero), found.ModifiedUtc);
        Assert.Equal("PNG", found.Format);

        // A start after the search: a new candidate with its file next to it is left alone.
        var laterPng = await ShareXScreenshotWatcherTests.PngAsync(12, 9, 22);
        var laterPath = Path.Combine(month, "later.png");
        await File.WriteAllBytesAsync(laterPath, laterPng, TestContext.Current.CancellationToken);
        File.SetLastWriteTimeUtc(laterPath, saved.AddHours(1));
        var later = (await history.AddAsync(new ClipCapture
        {
            Formats = [new ClipFormatData(ClipFormatNames.Png, laterPng)],
            CapturedAtUtc = new DateTimeOffset(saved.AddHours(1), TimeSpan.Zero),
            Source = shareX,
        }))!;
        await using (var integration = new ShareXIntegration(history, () => long.MaxValue, () => installation) { FileSearchDelay = TimeSpan.Zero })
        {
            await integration.StartAsync(enable: true);
            await Task.Delay(800, TestContext.Current.CancellationToken);
        }

        Assert.Null((await ShareXItemsAsync()).Single(e => e.Id == later.Id).File);
    }

    /// <summary>Without ShareX nothing is watched, whatever the setting.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task NotInstalled_WatchesNothing()
    {
        await using var integration = new ShareXIntegration(history, () => long.MaxValue, () => ShareXInstallation.NotFound);
        await integration.StartAsync(enable: true);
        Assert.False(integration.Installation.IsInstalled);
        Assert.False(integration.IsWatching);
        Assert.Empty(integration.WatchedFolders);
    }

    /// <summary>
    /// A ShareX that only its own folder tells of (a portable one): when the folder goes, with all the folders above it, it is
    /// not there any more, and when it comes back it is found again at once, with what was saved in it before anybody looked.
    /// It used to be noticed by the look every five minutes.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ItsOwnFolder_GoesAndComesBack_AndIsFollowedAtOnce()
    {
        string documents = Path.Combine(temp, "Above", "Documents"), shots = Path.Combine(documents, "ShareX", "Screenshots", $"{DateTime.Now:yyyy-MM}");
        Directory.CreateDirectory(shots);
        await using var integration = new ShareXIntegration(history, () => long.MaxValue, () => ShareXLocator.Resolve(new ShareXLocatorInputs(null, null, documents, temp, "test")));
        await integration.StartAsync(enable: true);
        await SaveAsync(1);
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => ShareXItemsAsync().Result.Count == 1);

        for (int round = 0; round < 2; round++)
        {
            ShareXScreenshotWatcherTests.DeleteFolder(Path.Combine(temp, "Above"));
            await ShareXScreenshotWatcherTests.WaitUntilAsync(() => !integration.Installation.IsInstalled && !integration.IsWatching);
            Directory.CreateDirectory(shots);
            await SaveAsync(2 + (round * 2));
            await ShareXScreenshotWatcherTests.WaitUntilAsync(() => integration.IsWatching && ShareXItemsAsync().Result.Count == 2 + (round * 2));
            await SaveAsync(3 + (round * 2));
            await ShareXScreenshotWatcherTests.WaitUntilAsync(() => ShareXItemsAsync().Result.Count == 3 + (round * 2));
        }

        Assert.All(await ShareXItemsAsync(), entry => Assert.Equal(1, entry.UseCount));

        async Task SaveAsync(int number) =>
            await File.WriteAllBytesAsync(Path.Combine(shots, $"{number}.png"), await ShareXScreenshotWatcherTests.PngAsync(8, 8 + number, (byte)number), TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// ShareX is not there when BetterClipboard starts, and is started for the first time later: its folder tells of it at
    /// once, and the screenshots from then on arrive. The tab shows as soon as it is there.
    /// </summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task ANewShareX_IsFoundAtOnce()
    {
        string documents = Directory.CreateDirectory(Path.Combine(temp, "Documents")).FullName, personal = Path.Combine(documents, "ShareX");
        await using var integration = new ShareXIntegration(history, () => long.MaxValue, () => ShareXLocator.Resolve(new ShareXLocatorInputs(null, null, documents, temp, "test")));
        int told = 0;
        integration.StatusChanged += (_, _) => Interlocked.Increment(ref told);
        await integration.StartAsync(enable: true);
        Assert.False(integration.Installation.IsInstalled);
        Assert.False(integration.IsWatching);

        // As it does at its first start: the folder, then its settings.
        Directory.CreateDirectory(personal);
        await File.WriteAllTextAsync(Path.Combine(personal, "ApplicationConfig.json"), "{ }", TestContext.Current.CancellationToken);
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => integration.Installation.IsInstalled && integration.IsWatching && Volatile.Read(ref told) > 0);
        string shots = Directory.CreateDirectory(Path.Combine(personal, "Screenshots", $"{DateTime.Now:yyyy-MM}")).FullName;
        await File.WriteAllBytesAsync(Path.Combine(shots, "first.png"), await ShareXScreenshotWatcherTests.PngAsync(8, 8, 1), TestContext.Current.CancellationToken);
        await ShareXScreenshotWatcherTests.WaitUntilAsync(() => ShareXItemsAsync().Result.Count == 1);
    }

    /// <summary>The ShareX tab's items.</summary>
    /// <returns>The entries.</returns>
    private Task<IReadOnlyList<ClipEntry>> ShareXItemsAsync() =>
        history.QueryAsync(new ClipQuery { Filter = ClipFilter.ShareX }, TestContext.Current.CancellationToken);

    /// <summary>Parses a stored marker.</summary>
    /// <param name="raw">Stored value.</param>
    /// <returns>The instant, or <see cref="DateTimeOffset.MinValue"/> when absent.</returns>
    private static DateTimeOffset Marker(string? raw) =>
        DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var value) ? value : DateTimeOffset.MinValue;

    /// <summary>A clock stopped at one instant.</summary>
    /// <param name="now">The instant.</param>
    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => now;
    }
}
