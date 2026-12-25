using System.Text.RegularExpressions;
using BetterClipboard.Core.Localization;
using BetterClipboard.Core.Presentation;
using BetterClipboard.Core.Settings;
using BetterClipboard.Core.Startup;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// The copy of the interface language beside settings.json (CLAUDE.md §2.88): a start that cannot read its settings speaks the
/// language the user chose, not Windows', and goes on speaking it when the settings come back.
/// </summary>
public sealed class InterfaceLanguageCopyTests : IDisposable
{
    private readonly TempDirectory temp = TestData.NewTempDirectory();

    /// <summary>The data folder's paths under test.</summary>
    private AppPaths Paths => new(temp.Path);

    /// <summary>Deletes the temp directory.</summary>
    public void Dispose() => temp.Dispose();

    /// <summary>
    /// The finding: with settings.json held, the tray icon, its notification and after five minutes every window came in
    /// Windows' language, although the user had chosen another one; a restart had to follow once the file was free.
    /// </summary>
    [Fact]
    public void SettingsHeld_TheChosenLanguageStays()
    {
        const string Own = """{ "SchemaVersion": 2, "InterfaceLanguage": "zh-Hans", "LanguageChosen": true, "MaxItems": 77 }""";
        File.WriteAllText(Paths.SettingsPath, Own);
        InterfaceLanguageCopy.Keep(Paths.InterfaceLanguagePath, "zh-Hans");
        var store = new SettingsStore(Paths.SettingsPath);
        string before = UiText.Language;
        try
        {
            using (new FileStream(Paths.SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                // The wait's words, before anything is loaded; then the defaults a start goes on with.
                UiText.Language = InterfaceLanguageCopy.Read(Paths.InterfaceLanguagePath) ?? UiText.SystemSelection;
                Assert.Contains("正在等待", HistorySafetyText.WaitTooltip(new StartWait(StartWaitKind.Settings)), StringComparison.Ordinal);
                store.Load(() => InterfaceLanguageCopy.Read(Paths.InterfaceLanguagePath));
                Assert.True(store.HasUnreadFile);
                Assert.Equal("zh-Hans", store.Current.InterfaceLanguage);

                // Only the language: every other choice of the user's is unknown, and nothing here counts as a change.
                Assert.Equal(AppSettings.DefaultMaxItems, store.Current.MaxItems);
                Assert.True(store.Current.IsCapturePaused);
                Assert.False(store.HasUnsavedChanges);
            }

            Assert.True(store.TryAdoptUnreadFile());
            Assert.Equal(("zh-Hans", 77), (store.Current.InterfaceLanguage, store.Current.MaxItems));
            Assert.Equal(Own, File.ReadAllText(Paths.SettingsPath));
        }
        finally
        {
            UiText.Language = before;
        }
    }

    /// <summary>
    /// A language chosen in Settings while the file is held wins over the copy and over the file, like every change made
    /// meanwhile; one that was not touched comes from the file, whatever the copy said.
    /// </summary>
    /// <param name="chosen">What the user picks meanwhile; <see langword="null"/> for nothing.</param>
    /// <param name="expected">The language once the file is back.</param>
    [Theory]
    [InlineData("ru", "ru")]
    [InlineData(null, "es")]
    public void AfterTheFileIsBack_TheUsersChoiceDecides(string? chosen, string expected)
    {
        File.WriteAllText(Paths.SettingsPath, """{ "SchemaVersion": 2, "InterfaceLanguage": "es", "LanguageChosen": true }""");
        var store = new SettingsStore(Paths.SettingsPath);
        using (new FileStream(Paths.SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            store.Load(() => "zh-Hans");
            Assert.Equal("zh-Hans", store.Current.InterfaceLanguage);
            if (chosen is not null)
            {
                store.Update(s => s with { InterfaceLanguage = chosen, LanguageChosen = true });
            }
        }

        Assert.True(store.TryAdoptUnreadFile());
        Assert.Equal(expected, store.Current.InterfaceLanguage);
    }

    /// <summary>Settings that can be read decide alone: the copy is not even asked for.</summary>
    [Fact]
    public void SettingsReadable_TheCopyIsNotAsked()
    {
        int asked = 0;
        var store = new SettingsStore(Paths.SettingsPath);
        Assert.Equal(UiText.SystemSelection, store.Load(Remembered).InterfaceLanguage);
        File.WriteAllText(Paths.SettingsPath, """{ "SchemaVersion": 2, "InterfaceLanguage": "he" }""");
        Assert.Equal("he", store.Load(Remembered).InterfaceLanguage);
        Assert.Equal(0, asked);

        // Another language than either, so that an answer that was used would show as well.
        string? Remembered()
        {
            asked++;
            return "ru";
        }
    }

    /// <summary>Every selection the settings can hold comes back as it was kept, the last one winning; an unchanged one is not written again.</summary>
    [Fact]
    public void Keep_ThenRead_GivesTheLastSelection()
    {
        Assert.Null(InterfaceLanguageCopy.Read(Paths.InterfaceLanguagePath));
        foreach (string selection in UiText.AllShipped.Select(language => language.Tag).Append(UiText.SystemSelection))
        {
            InterfaceLanguageCopy.Keep(Paths.InterfaceLanguagePath, selection);
            Assert.Equal(selection, InterfaceLanguageCopy.Read(Paths.InterfaceLanguagePath));
        }

        var written = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(Paths.InterfaceLanguagePath, written);
        InterfaceLanguageCopy.Keep(Paths.InterfaceLanguagePath, UiText.SystemSelection);
        Assert.Equal(written, File.GetLastWriteTimeUtc(Paths.InterfaceLanguagePath));

        // Nothing but the copy: no temporary file stays beside it.
        Assert.Equal([Paths.InterfaceLanguagePath], Directory.GetFiles(temp.Path));
    }

    /// <summary>What is no language tag is no copy: it would end in Windows' language anyway, and is never shown or logged.</summary>
    /// <param name="content">What the file holds.</param>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("zh Hans")]
    [InlineData("../he")]
    [InlineData("{ \"InterfaceLanguage\": \"he\" }")]
    [InlineData("zh-Hans-and-very-much-more-than-any-language-tag-has")]
    public void Read_NoTag_IsNoCopy(string content)
    {
        File.WriteAllText(Paths.InterfaceLanguagePath, content);
        Assert.Null(InterfaceLanguageCopy.Read(Paths.InterfaceLanguagePath));
    }

    /// <summary>An editor's line break and byte order mark around the tag do not matter.</summary>
    [Fact]
    public void Read_TagFromAnEditor_IsTaken()
    {
        File.WriteAllText(Paths.InterfaceLanguagePath, "he\r\n", new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        Assert.Equal("he", InterfaceLanguageCopy.Read(Paths.InterfaceLanguagePath));
    }

    /// <summary>
    /// A copy another program holds is not there for this start, and one that cannot be written stays as it is: neither may
    /// stop a start or a changed setting.
    /// </summary>
    [Fact]
    public void CopyHeld_NeverThrows()
    {
        InterfaceLanguageCopy.Keep(Paths.InterfaceLanguagePath, "ru");
        using (new FileStream(Paths.InterfaceLanguagePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Null(InterfaceLanguageCopy.Read(Paths.InterfaceLanguagePath));
            InterfaceLanguageCopy.Keep(Paths.InterfaceLanguagePath, "es");
        }

        Assert.Equal("ru", InterfaceLanguageCopy.Read(Paths.InterfaceLanguagePath));
        InterfaceLanguageCopy.Keep(Path.Combine(temp.Path, "missing", "interface-language.txt"), "es");
    }

    /// <summary>
    /// The app uses it at each place that words something before, or without, the settings: the wait for them (before its
    /// first word), the defaults after it, the icon of a silent restart and the Store edition's setup; and it keeps the copy
    /// at the start and at every change.
    /// </summary>
    [Fact]
    public void TheApp_ReadsAndKeepsTheCopy()
    {
        string app = Path.Combine(RepoRoot(), "src", "BetterClipboard.App");
        string wait = Method(File.ReadAllText(Path.Combine(app, "AppController.StartWait.cs")), "StartOnceSettingsReadableAsync()");
        int spoken = wait.IndexOf("InterfaceLanguageCopy.Read(", StringComparison.Ordinal);
        Assert.InRange(spoken, 0, wait.IndexOf("ShowStartWait(", StringComparison.Ordinal));

        string controller = File.ReadAllText(Path.Combine(app, "AppController.cs"));
        Assert.Contains("InterfaceLanguageCopy.Read(", Method(controller, "SettingsStore LoadSettings()"), StringComparison.Ordinal);
        Assert.Equal(2, Regex.Count(controller, @"\bKeepLanguageCopyAsync\(\w+(\.\w+)*\)"));
        Assert.Contains("InterfaceLanguageCopy.Read(", File.ReadAllText(Path.Combine(app, "RestartBridge.cs")), StringComparison.Ordinal);
        Assert.Contains("InterfaceLanguageCopy.Read(", Method(File.ReadAllText(Path.Combine(app, "AppController.Store.cs")), "ApplySetupLook()"), StringComparison.Ordinal);

        // A method's text: from its name in its declaration to the next member at the same depth.
        static string Method(string code, string signature)
        {
            int start = Regex.Match(code, @"\n    (private|public|internal)[^\n]*" + Regex.Escape(signature)).Index;
            Assert.True(start > 0, $"{signature} is not declared any more.");
            int end = code.IndexOf("\n    }", start, StringComparison.Ordinal);
            return code[start..end];
        }
    }

    /// <summary>The repository's root: the folder above the test binaries that holds the solution.</summary>
    /// <returns>Its path.</returns>
    /// <exception cref="InvalidOperationException">No folder above the test binaries holds BetterClipboard.sln.</exception>
    private static string RepoRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "BetterClipboard.sln")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException($"BetterClipboard.sln was not found above {AppContext.BaseDirectory}.");
    }
}
