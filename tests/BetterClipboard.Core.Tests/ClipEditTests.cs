using System.Collections.Concurrent;
using BetterClipboard.Core.Content;
using BetterClipboard.Core.Documents;
using BetterClipboard.Core.Editing;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.NotepadPlusPlus;
using BetterClipboard.Core.Prompts;
using BetterClipboard.Core.Services;
using BetterClipboard.Core.Shells;
using BetterClipboard.Core.Storage;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Tests for the panel's editor (CLAUDE.md §2.71): which cards can be edited, which edits must become a new card, line
/// breaks, file lists read back from lines, drafts kept in the store, and the history service's saves — in place (place, pin
/// and groups kept, the replaced text tombstoned), merged into the card that held the text already, or stored as a new card
/// that keeps the original's source, pin and groups — with the owner's rule that an item another app keeps (a Notepad++ tab)
/// is never changed in place, so that app's later changes keep landing on the original.
/// </summary>
public sealed class ClipEditTests : IAsyncLifetime
{
    /// <summary>Notepad++'s executable as installed.</summary>
    private const string NotepadPlusPlusExe = @"C:\Program Files\Notepad++\notepad++.exe";

    /// <summary>The backup key of the test's Notepad++ tab.</summary>
    private const string TabKey = @"C:\Users\BC-TEST\AppData\Roaming\Notepad++\backup\new 3@2026-11-27_101530";

    /// <summary>When the test's edits are saved: an hour after <see cref="TestData.Now"/>, later than every capture.</summary>
    private static readonly DateTimeOffset EditTime = TestData.Now.AddHours(1);

    private readonly TempDirectory temp = TestData.NewTempDirectory();
    private readonly ConcurrentQueue<ClipChangedEventArgs> events = new();
    private CaptureRules rules = new() { Retention = RetentionPolicy.Unlimited };
    private ClipStore store = null!;
    private ClipHistoryService service = null!;

    /// <summary>Creates a store over a temp database and starts the history service on it.</summary>
    /// <returns>A completed task.</returns>
    public ValueTask InitializeAsync()
    {
        store = new ClipStore(temp.DatabasePath);
        store.Initialize();
        service = new ClipHistoryService(store, null, () => rules);
        service.Changed += (_, e) => events.Enqueue(e);
        service.Start();
        return ValueTask.CompletedTask;
    }

    /// <summary>Stops the service and deletes the temp store.</summary>
    /// <returns>A task completing after shutdown.</returns>
    public async ValueTask DisposeAsync()
    {
        await service.DisposeAsync();
        temp.Dispose();
    }

    // ---- Which cards, and in place or not ----

    /// <summary>
    /// Text, links, colors and file lists can be edited, formatted text through its plain text; not a formatted copy
    /// without plain text, and not pictures (the owner's choice: no images).
    /// </summary>
    [Fact]
    public void CanEdit_FollowsTheKinds()
    {
        Assert.True(ClipEdits.CanEdit(Entry(ClipKind.Text)));
        Assert.True(ClipEdits.CanEdit(Entry(ClipKind.Link)));
        Assert.True(ClipEdits.CanEdit(Entry(ClipKind.Color)));
        Assert.True(ClipEdits.CanEdit(Entry(ClipKind.Files)));
        Assert.True(ClipEdits.CanEdit(Entry(ClipKind.RichText, ClipFormatNames.UnicodeText, ClipFormatNames.Html)));
        Assert.False(ClipEdits.CanEdit(Entry(ClipKind.RichText, ClipFormatNames.Html)));
        Assert.False(ClipEdits.CanEdit(Entry(ClipKind.Image, ClipFormatNames.Png)));
        Assert.Throws<ArgumentNullException>(() => ClipEdits.CanEdit(null!));
    }

    /// <summary>
    /// A card the clipboard alone gave may change in place; every integration's card, a card with a Win+R run time and a card a
    /// tracked document maps to must become a new card.
    /// </summary>
    /// <param name="origin">The card's origin.</param>
    /// <param name="mustCopy">Whether it must be saved as a new card.</param>
    [Theory]
    [InlineData(ClipOrigin.Captured, false)]
    [InlineData(ClipOrigin.WindowsHistory, false)]
    [InlineData(ClipOrigin.WindowsPinned, false)]
    [InlineData(ClipOrigin.Edited, false)]
    [InlineData(ClipOrigin.ShareX, true)]
    [InlineData(ClipOrigin.RunDialog, true)]
    [InlineData(ClipOrigin.RunDialogHistory, true)]
    [InlineData(ClipOrigin.Everything, true)]
    [InlineData(ClipOrigin.PowerShell, true)]
    [InlineData(ClipOrigin.Cmd, true)]
    [InlineData(ClipOrigin.ClaudeCode, true)]
    [InlineData(ClipOrigin.Codex, true)]
    [InlineData(ClipOrigin.WindowsScreenshot, true)]
    [InlineData(ClipOrigin.NotepadPlusPlusTab, true)]
    [InlineData(ClipOrigin.NotepadPlusPlusFile, true)]
    public void MustSaveAsCopy_ByOrigin(ClipOrigin origin, bool mustCopy)
    {
        Assert.Equal(mustCopy, ClipEdits.MustSaveAsCopy(Entry(ClipKind.Text, origin: origin), tracked: false));

        // Whatever the origin, a tracked card or one with a run time is never changed in place.
        Assert.True(ClipEdits.MustSaveAsCopy(Entry(ClipKind.Text, origin: origin), tracked: true));
        Assert.True(ClipEdits.MustSaveAsCopy(Entry(ClipKind.Text, origin: origin, run: TestData.Now), tracked: false));
    }

    /// <summary>The most used line break wins; a text without one, and a tie with CRLF, take Windows' CRLF.</summary>
    /// <param name="text">The text.</param>
    /// <param name="expected">The line break expected.</param>
    [Theory]
    [InlineData("one line", "\r\n")]
    [InlineData("a\nb\nc", "\n")]
    [InlineData("a\r\nb\r\nc", "\r\n")]
    [InlineData("a\rb", "\r")]
    [InlineData("a\r\nb\nc", "\r\n")]
    [InlineData("a\r\nb\nc\nd", "\n")]
    [InlineData("a\rb\nc", "\n")]
    [InlineData("", "\r\n")]
    public void LineEndingOf_TakesTheMostUsed(string text, string expected) => Assert.Equal(expected, ClipEdits.LineEndingOf(text));

    /// <summary>Every kind of line break becomes the one asked for; text without one comes back as it is.</summary>
    [Fact]
    public void WithLineEnding_ReplacesEveryKind()
    {
        const string mixed = "a\r\nb\nc\rd\r\n\r\ne";
        Assert.Equal("a\r\nb\r\nc\r\nd\r\n\r\ne", ClipEdits.WithLineEnding(mixed, "\r\n"));
        Assert.Equal("a\nb\nc\nd\n\ne", ClipEdits.WithLineEnding(mixed, "\n"));
        Assert.Equal("a\rb\rc\rd\r\re", ClipEdits.WithLineEnding(mixed, "\r"));
        Assert.Equal("no break", ClipEdits.WithLineEnding("no break", "\n"));
        Assert.Equal("ends\r\n", ClipEdits.WithLineEnding("ends\r", "\r\n"));
        Assert.Throws<ArgumentException>(() => ClipEdits.WithLineEnding("x", "\t"));

        // A text box reports its lines with CR: the original's line breaks come back.
        string original = "first\nsecond\nthird";
        string fromTextBox = "first\rsecond edited\rthird";
        Assert.Equal("first\nsecond edited\nthird", ClipEdits.WithLineEnding(fromTextBox, ClipEdits.LineEndingOf(original)));
    }

    /// <summary>Line breaks alone are no change; any other character is.</summary>
    [Fact]
    public void SameText_IgnoresOnlyLineBreaks()
    {
        Assert.True(ClipEdits.SameText("a\r\nb", "a\rb"));
        Assert.True(ClipEdits.SameText("a\nb", "a\r\nb"));
        Assert.False(ClipEdits.SameText("a b", "a  b"));
        Assert.False(ClipEdits.SameText("a\nb", "a\n\nb"));
        Assert.False(ClipEdits.SameText("Case", "case"));
    }

    /// <summary>
    /// A file list comes back from its lines: blanks skipped, quotes and white space taken off, slashes turned, repeats in any
    /// case kept once; drives, shares and device paths count, anything else names its line.
    /// </summary>
    [Fact]
    public void ParsePaths_ReadsALineEach()
    {
        var good = ClipEdits.ParsePaths("C:\\BC-TEST\\a.txt\r\n\r\n  \"C:\\BC-TEST\\b c.txt\"  \r\nc:/BC-TEST/d/e.txt\r\nC:\\bc-test\\A.TXT\r\n\\\\server\\share\\f.txt\r\n\\\\?\\C:\\BC-TEST\\g.txt\r\n");
        Assert.Null(good.BadLine);
        Assert.Equal(
            ["C:\\BC-TEST\\a.txt", "C:\\BC-TEST\\b c.txt", "c:\\BC-TEST\\d\\e.txt", "\\\\server\\share\\f.txt", "\\\\?\\C:\\BC-TEST\\g.txt"],
            good.Paths);

        Assert.Equal(2, ClipEdits.ParsePaths("C:\\BC-TEST\\a.txt\nrelative\\b.txt").BadLine);
        Assert.Equal(1, ClipEdits.ParsePaths("C:").BadLine);
        Assert.Equal(1, ClipEdits.ParsePaths("C:relative.txt").BadLine);
        Assert.Equal(1, ClipEdits.ParsePaths("\\\\server").BadLine);
        Assert.Equal(1, ClipEdits.ParsePaths("\\\\server\\").BadLine);
        Assert.Equal(1, ClipEdits.ParsePaths("\\BC-TEST\\rooted.txt").BadLine);
        Assert.Equal(3, ClipEdits.ParsePaths("\n\nhttps://example.com/x").BadLine);

        var none = ClipEdits.ParsePaths("\r\n  \r\n");
        Assert.Null(none.BadLine);
        Assert.Empty(none.Paths);
    }

    /// <summary>The formats an edit is stored with: its text; or the files with the drop effect "copy", as Explorer writes them.</summary>
    [Fact]
    public void Formats_AreTextOrFiles()
    {
        var text = ClipEdits.TextFormats("BC-TEST a\r\nb");
        Assert.Equal(ClipFormatNames.UnicodeText, Assert.Single(text).Name);
        Assert.Equal("BC-TEST a\r\nb", UnicodeTextCodec.Decode(text[0].Data));

        var files = ClipEdits.FileFormats(["C:\\BC-TEST\\a.txt", "C:\\BC-TEST\\b.txt"]);
        Assert.Equal([ClipFormatNames.HDrop, ClipFormatNames.PreferredDropEffect], files.Select(f => f.Name));
        Assert.Equal(["C:\\BC-TEST\\a.txt", "C:\\BC-TEST\\b.txt"], DropFilesCodec.Decode(files[0].Data));
        Assert.Throws<ArgumentException>(() => ClipEdits.FileFormats([]));
    }

    // ---- Drafts ----

    /// <summary>Drafts round-trip through the state value, newest first, each key once (its newest), at most the cap.</summary>
    [Fact]
    public void Drafts_RoundTrip_NewestFirst_OncePerKey_Capped()
    {
        var older = new EditDraft("e:1", "BC-TEST old text", "hash1", TestData.Now);
        var newer = new EditDraft("e:1", "BC-TEST newer text\r\nline two \u05E9\u05DC\u05D5\u05DD 🙂", "hash1", TestData.Now.AddMinutes(5), Caret: 12);
        var other = new EditDraft(EditDrafts.PromptKey(PromptAgent.Codex, "abc"), "BC-TEST prompt", "hash2", TestData.Now.AddMinutes(1));
        var read = EditDrafts.Parse(EditDrafts.Format([older, other, newer]));

        // The caret comes back where it was kept; a draft kept without one comes back without one (the text's end).
        Assert.Equal([newer, other], read);
        Assert.Equal(12, read[0].Caret);
        Assert.Null(read[1].Caret);

        var many = Enumerable.Range(1, EditDrafts.MaxDrafts + 7).Select(i => new EditDraft(EditDrafts.EntryKey(i), $"BC-TEST {i}", "h", TestData.Now.AddSeconds(i))).ToList();
        var kept = EditDrafts.Parse(EditDrafts.Format(many));
        Assert.Equal(EditDrafts.MaxDrafts, kept.Count);
        Assert.Equal(EditDrafts.EntryKey(EditDrafts.MaxDrafts + 7), kept[0].Key);
        Assert.DoesNotContain(kept, d => d.Key == EditDrafts.EntryKey(1));
    }

    /// <summary>
    /// A value that is not the drafts' JSON reads as none; an item without a key or text is skipped; a missing base or time
    /// is tolerated; a caret that is missing, negative, a string or past an int reads as not known.
    /// </summary>
    [Fact]
    public void Drafts_ReadLeniently()
    {
        Assert.Empty(EditDrafts.Parse(null));
        Assert.Empty(EditDrafts.Parse(""));
        Assert.Empty(EditDrafts.Parse("not json"));
        Assert.Empty(EditDrafts.Parse("[1,2]"));
        Assert.Empty(EditDrafts.Parse("{\"drafts\": 5}"));

        var read = EditDrafts.Parse("""
            {"v":1,"drafts":[
              {"key":"e:5","text":"BC-TEST kept"},
              {"text":"no key"},
              {"key":"e:6"},
              {"key":"","text":"empty key"},
              {"key":"e:7","text":"BC-TEST odd time","base":"h","saved":"yesterday","caret":-3},
              {"key":"e:8","text":"BC-TEST caret as text","caret":"4","saved":2},
              {"key":"e:9","text":"BC-TEST caret too large","caret":3000000000,"saved":1},
              7
            ]}
            """);
        // Newest first: e:8 and e:9 by their times, then the two without a readable time (the oldest), in file order.
        Assert.Equal(["e:8", "e:9", "e:5", "e:7"], read.Select(d => d.Key));
        Assert.All(read, d => Assert.Null(d.Caret));
        Assert.Equal(string.Empty, read[2].BaseHash);
        Assert.Equal(DateTimeOffset.MinValue, read[3].SavedUtc);
    }

    /// <summary>Every kind of card has a key of its own; only a stored card's names an entry id.</summary>
    [Fact]
    public void Drafts_Keys()
    {
        Assert.Equal("e:42", EditDrafts.EntryKey(42));
        Assert.True(EditDrafts.TryGetEntryId("e:42", out long id));
        Assert.Equal(42, id);
        Assert.False(EditDrafts.TryGetEntryId("e:0", out _));
        Assert.False(EditDrafts.TryGetEntryId("e:-3", out _));
        Assert.False(EditDrafts.TryGetEntryId("e:x", out _));
        Assert.False(EditDrafts.TryGetEntryId(null, out _));

        string[] keys =
        [
            EditDrafts.EntryKey(1),
            EditDrafts.PromptKey(PromptAgent.ClaudeCode, "h"),
            EditDrafts.PromptKey(PromptAgent.Codex, "h"),
            EditDrafts.CommandKey(ShellKind.PowerShell, "h"),
            EditDrafts.CommandKey(ShellKind.Cmd, "h"),
            EditDrafts.PickKey("h"),
        ];
        Assert.Equal(keys.Length, keys.Distinct(StringComparer.Ordinal).Count());
        Assert.All(keys.Skip(1), key => Assert.False(EditDrafts.TryGetEntryId(key, out _)));
        Assert.Throws<ArgumentException>(() => EditDrafts.PromptKey(PromptAgent.Codex, " "));
    }

    // ---- Saving: in place ----

    /// <summary>
    /// In place: the same card keeps its id, place, use count, pin, groups, source and first-copied time; its text, search
    /// text and formats are the edit's, it is marked as edited, and the change is announced as an update.
    /// </summary>
    [Fact]
    public async Task InPlace_KeepsTheCard_ReplacesItsText()
    {
        var card = await AddAsync("BC-TEST draft of an email", TestData.Now);
        var later = await AddAsync("BC-TEST a later copy", TestData.Now.AddMinutes(5));
        Assert.True(store.SetPinned(card.Id, true, TestData.Now.AddMinutes(6)));
        var group = store.CreateGroup("Work", "\uE8EC", TestData.Now);
        Assert.True(store.AddToGroup(card.Id, group.Id, TestData.Now));
        events.Clear();

        var outcome = await service.SaveEditAsync(Edit(card.Id, "BC-TEST final version of an email"));

        Assert.Equal(ClipEditOutcomeKind.InPlace, outcome.Kind);
        Assert.True(outcome.Saved);
        var edited = store.GetEntry(card.Id)!;
        Assert.Equal(card.LastUsedUtc, edited.LastUsedUtc);
        Assert.Equal(card.CreatedUtc, edited.CreatedUtc);
        Assert.Equal(card.UseCount, edited.UseCount);
        Assert.True(edited.IsPinned);
        Assert.Equal([group.Id], edited.GroupIds);
        Assert.Equal(ClipOrigin.Captured, edited.Origin);
        Assert.Equal(TestData.Notepad.DisplayName, edited.SourceAppName);
        Assert.Equal(EditTime, edited.EditedUtc);
        Assert.Equal("BC-TEST final version of an email", UnicodeTextCodec.Decode(store.GetFormats(card.Id).Single().Data));
        Assert.Empty(store.Query(new ClipQuery { SearchText = "draft of" }, TestContext.Current.CancellationToken));
        Assert.Equal(card.Id, Assert.Single(store.Query(new ClipQuery { SearchText = "final version" }, TestContext.Current.CancellationToken)).Id);

        // The place in the list is unchanged: in time order the later copy still comes first (pins aside, which list first).
        Assert.Equal([later.Id, card.Id], store.Query(new ClipQuery { PinnedFirst = false }, TestContext.Current.CancellationToken).Select(e => e.Id));
        var change = Assert.Single(events);
        Assert.Equal(ClipChangeKind.Updated, change.Kind);
        Assert.Equal(card.Id, change.EntryId);
    }

    /// <summary>A text card edited into a URL becomes a link; a formatted card saved as plain text loses its formats and becomes text.</summary>
    [Fact]
    public async Task InPlace_ClassifiesTheEditAgain()
    {
        var text = await AddAsync("BC-TEST soon a link", TestData.Now);
        Assert.Equal(ClipEditOutcomeKind.InPlace, (await service.SaveEditAsync(Edit(text.Id, "https://example.com/bc-test"))).Kind);
        Assert.Equal(ClipKind.Link, store.GetEntry(text.Id)!.Kind);

        var rich = (await service.AddAsync(TestData.Rich("BC-TEST formatted", "<b>BC-TEST formatted</b>")))!;
        Assert.Equal(ClipKind.RichText, rich.Kind);
        Assert.Equal(ClipEditOutcomeKind.InPlace, (await service.SaveEditAsync(Edit(rich.Id, "BC-TEST formatted, edited"))).Kind);
        var plain = store.GetEntry(rich.Id)!;
        Assert.Equal(ClipKind.Text, plain.Kind);
        Assert.False(plain.HasRichFormats);
        Assert.Equal([ClipFormatNames.UnicodeText], store.GetFormats(rich.Id).Select(f => f.Name));
    }

    /// <summary>A file list edits in place too: the new paths, stored as files with the drop effect "copy".</summary>
    [Fact]
    public async Task InPlace_FileList()
    {
        var files = (await service.AddAsync(TestData.Files("C:\\BC-TEST\\a.txt", "C:\\BC-TEST\\b.txt")))!;
        var outcome = await service.SaveEditAsync(EditFiles(files.Id, "C:\\BC-TEST\\a.txt", "C:\\BC-TEST\\c.txt"));
        Assert.Equal(ClipEditOutcomeKind.InPlace, outcome.Kind);
        var edited = store.GetEntry(files.Id)!;
        Assert.Equal(ClipKind.Files, edited.Kind);
        Assert.Contains("c.txt", edited.Preview, StringComparison.Ordinal);
        var formats = store.GetFormats(files.Id);
        Assert.Equal(["C:\\BC-TEST\\a.txt", "C:\\BC-TEST\\c.txt"], DropFilesCodec.Decode(formats.Single(f => f.Name == ClipFormatNames.HDrop).Data));
        Assert.Contains(formats, f => f.Name == ClipFormatNames.PreferredDropEffect);
    }

    /// <summary>
    /// The replaced text is tombstoned: Windows' history, imported at every start, does not bring it back as a card of its
    /// own; a live copy of it does (copying it again is a new event).
    /// </summary>
    [Fact]
    public async Task InPlace_TheReplacedTextStaysOutOfImports()
    {
        var card = await AddAsync("BC-TEST before the edit", TestData.Now);
        await service.SaveEditAsync(Edit(card.Id, "BC-TEST after the edit"));

        int imported = await service.ImportAsync([TestData.Text("BC-TEST before the edit", TestData.Now.AddHours(2), ClipOrigin.WindowsHistory)]);
        Assert.Equal(0, imported);
        Assert.Single(store.Query(new ClipQuery(), TestContext.Current.CancellationToken));

        var again = await AddAsync("BC-TEST before the edit", TestData.Now.AddHours(3));
        Assert.NotEqual(card.Id, again.Id);
        Assert.Equal(2, store.Query(new ClipQuery(), TestContext.Current.CancellationToken).Count);
    }

    /// <summary>The same text as before (no change, or changed back) writes nothing, and a formatted card keeps its formatting.</summary>
    [Fact]
    public async Task InPlace_UnchangedText_WritesNothing()
    {
        var rich = (await service.AddAsync(TestData.Rich("BC-TEST keep my bold", "<b>BC-TEST keep my bold</b>")))!;
        events.Clear();
        var outcome = await service.SaveEditAsync(Edit(rich.Id, "BC-TEST keep my bold"));
        Assert.Equal(ClipEditOutcomeKind.Unchanged, outcome.Kind);
        Assert.True(outcome.Saved);
        Assert.Equal(rich.Id, outcome.Entry!.Id);
        Assert.True(store.GetEntry(rich.Id)!.HasRichFormats);
        Assert.Null(store.GetEntry(rich.Id)!.EditedUtc);
        Assert.Empty(events);
    }

    /// <summary>
    /// Editing a card into another card's text merges the two: that card holds it, takes the edited card's pin, groups and
    /// later place, the edited card is gone (announced), and its old text is tombstoned.
    /// </summary>
    [Fact]
    public async Task InPlace_IntoAnotherCardsText_Merges()
    {
        var older = await AddAsync("BC-TEST the same words", TestData.Now);
        var edited = await AddAsync("BC-TEST almost the same words", TestData.Now.AddMinutes(10));
        Assert.True(store.SetPinned(edited.Id, true, TestData.Now.AddMinutes(11)));
        var group = store.CreateGroup("Ideas", "\uE8EC", TestData.Now);
        Assert.True(store.AddToGroup(edited.Id, group.Id, TestData.Now));
        events.Clear();

        var outcome = await service.SaveEditAsync(Edit(edited.Id, "BC-TEST the same words"));

        Assert.Equal(ClipEditOutcomeKind.Merged, outcome.Kind);
        Assert.Equal(older.Id, outcome.Entry!.Id);
        Assert.Equal(edited.Id, outcome.RemovedId);
        Assert.Null(store.GetEntry(edited.Id));
        var holder = store.GetEntry(older.Id)!;
        Assert.True(holder.IsPinned);
        Assert.Equal([group.Id], holder.GroupIds);
        Assert.Equal(edited.LastUsedUtc, holder.LastUsedUtc);
        Assert.Equal(EditTime, holder.EditedUtc);
        Assert.Equal([ClipChangeKind.Removed, ClipChangeKind.Updated], events.Select(e => e.Kind));
        Assert.Equal(0, await service.ImportAsync([TestData.Text("BC-TEST almost the same words", TestData.Now.AddHours(2), ClipOrigin.WindowsHistory)]));
    }

    // ---- Saving: a new card ----

    /// <summary>
    /// Save as copy leaves the original as it was, and stores the edit as a new card at the top: origin Edited, the original's
    /// source, pin and groups, marked as edited, announced as added.
    /// </summary>
    [Fact]
    public async Task AsCopy_LeavesTheOriginal_CopyKeepsSourcePinAndGroups()
    {
        var card = await AddAsync("BC-TEST template v1", TestData.Now);
        Assert.True(store.SetPinned(card.Id, true, TestData.Now));
        var group = store.CreateGroup("Snippets", "\uE8EC", TestData.Now);
        Assert.True(store.AddToGroup(card.Id, group.Id, TestData.Now));
        events.Clear();

        var outcome = await service.SaveEditAsync(Edit(card.Id, "BC-TEST template v2", asCopy: true));

        Assert.Equal(ClipEditOutcomeKind.Copied, outcome.Kind);
        var copy = outcome.Entry!;
        Assert.NotEqual(card.Id, copy.Id);
        Assert.Equal(ClipOrigin.Edited, copy.Origin);
        Assert.Equal(TestData.Notepad.DisplayName, copy.SourceAppName);
        Assert.True(copy.IsPinned);
        Assert.Equal([group.Id], copy.GroupIds);
        Assert.Equal(EditTime, copy.EditedUtc);
        Assert.Equal(EditTime, copy.LastUsedUtc);
        Assert.Equal("BC-TEST template v1", UnicodeTextCodec.Decode(store.GetFormats(card.Id).Single().Data));
        Assert.Equal(ClipChangeKind.Added, Assert.Single(events).Kind);
        Assert.Equal(copy.Id, store.Query(new ClipQuery(), TestContext.Current.CancellationToken)[0].Id);
    }

    /// <summary>
    /// The owner's rule: a Notepad++ tab's card is never changed in place, even when Save (not Save as copy) is asked; the edit
    /// is a new card, and Notepad++'s next change to the tab updates the original, never the edit.
    /// </summary>
    [Fact]
    public async Task NotepadPlusPlusTab_EditIsACopy_TheTabKeepsUpdatingTheOriginal()
    {
        var tab = store.RecordDocument(Tab("BC-TEST shopping: milk, eggs, bread", TestData.Now), Classify("BC-TEST shopping: milk, eggs, bread"), isImport: false).Entry!;
        Assert.Equal(ClipOrigin.NotepadPlusPlusTab, tab.Origin);

        var source = new SourceAppInfo("notepad++", NotepadPlusPlusExe, NotepadPlusPlusSources.DisplayName);
        var outcome = await service.SaveEditAsync(Edit(tab.Id, "BC-TEST my own list: tea", source: source, title: "new 3"));

        Assert.Equal(ClipEditOutcomeKind.Copied, outcome.Kind);
        var copy = outcome.Entry!;
        Assert.NotEqual(tab.Id, copy.Id);
        Assert.Equal("new 3", copy.SourceTitle);
        Assert.Contains(store.Query(new ClipQuery { Filter = ClipFilter.NotepadPlusPlus }, TestContext.Current.CancellationToken), e => e.Id == copy.Id);

        // Notepad++ writes the tab's next version: it lands on the original, in place; the edit stays as the user saved it.
        var next = store.RecordDocument(Tab("BC-TEST shopping: milk, eggs, bread, butter", TestData.Now.AddHours(2)), Classify("BC-TEST shopping: milk, eggs, bread, butter"), isImport: false);
        Assert.Equal(TrackedDocumentOutcomeKind.Updated, next.Kind);
        Assert.Equal(tab.Id, next.Entry!.Id);
        Assert.Equal("BC-TEST shopping: milk, eggs, bread, butter", UnicodeTextCodec.Decode(store.GetFormats(tab.Id).Single().Data));
        Assert.Equal("BC-TEST my own list: tea", UnicodeTextCodec.Decode(store.GetFormats(copy.Id).Single().Data));
    }

    /// <summary>A plain copy a tracked document maps to (a tab whose text was copied before) is saved as a new card too.</summary>
    [Fact]
    public async Task TrackedPlainCopy_IsSavedAsACopy()
    {
        var copied = await AddAsync("BC-TEST shared text", TestData.Now);
        var mapped = store.RecordDocument(Tab("BC-TEST shared text", TestData.Now.AddMinutes(1)), Classify("BC-TEST shared text"), isImport: false);
        Assert.Equal(copied.Id, mapped.Entry!.Id);
        Assert.True(store.IsTracked(copied.Id));

        var outcome = await service.SaveEditAsync(Edit(copied.Id, "BC-TEST shared text, edited"));
        Assert.Equal(ClipEditOutcomeKind.Copied, outcome.Kind);
        Assert.Equal("BC-TEST shared text", UnicodeTextCodec.Decode(store.GetFormats(copied.Id).Single().Data));
    }

    /// <summary>
    /// An edit that turns another card into the tab's text merges that card into the tab's card. The tab's card then holds
    /// what the user typed and kept as well, so Notepad++'s next change to the tab becomes a new copy and leaves the card's
    /// text as it is (CLAUDE.md §2.41).
    /// </summary>
    /// <returns>A task completing after the checks.</returns>
    [Fact]
    public async Task EditMergedIntoATabsCard_TheTabsNextChangeLeavesIt()
    {
        const string text = "BC-TEST the tab's words";
        const string grown = text + ", and more";
        var tab = store.RecordDocument(Tab(text, TestData.Now), Classify(text), isImport: false).Entry!;
        var copy = await AddAsync("BC-TEST the tab words", TestData.Now.AddMinutes(1));
        var outcome = await service.SaveEditAsync(Edit(copy.Id, text));
        Assert.Equal(ClipEditOutcomeKind.Merged, outcome.Kind);
        Assert.Equal(tab.Id, outcome.Entry!.Id);

        var next = store.RecordDocument(Tab(grown, TestData.Now.AddHours(2)), Classify(grown), isImport: false);
        Assert.Equal(TrackedDocumentOutcomeKind.NewCopy, next.Kind);
        Assert.Equal(tab.Id, next.PreviousEntryId);
        Assert.NotEqual(tab.Id, next.Entry!.Id);
        Assert.Equal(text, UnicodeTextCodec.Decode(store.GetFormats(tab.Id).Single().Data));
    }

    /// <summary>
    /// The editor never saves a tab's card in place, but an edit written in place onto it anyway (by a caller that skips
    /// <see cref="ClipEdits.MustSaveAsCopy"/>) is still never replaced by the tab's next change, even one the split rule
    /// would make in place: that change becomes a new copy (CLAUDE.md §2.41).
    /// </summary>
    [Fact]
    public void EditWrittenInPlaceOntoATabsCard_TheTabsNextChangeLeavesIt()
    {
        const string text = "BC-TEST the tab's first words";
        const string edited = "BC-TEST the user's own words";
        const string grown = edited + ", and the tab's next words";
        var tab = store.RecordDocument(Tab(text, TestData.Now), Classify(text), isImport: false).Entry!;
        var edit = Edit(tab.Id, edited).Capture;
        var written = store.ReplaceContent(tab.Id, edit, ContentClassifier.Classify(edit)!);
        Assert.Equal(ClipEditOutcomeKind.InPlace, written?.Outcome.Kind);

        var next = store.RecordDocument(Tab(grown, TestData.Now.AddHours(2)), Classify(grown), isImport: false);
        Assert.Equal(TrackedDocumentOutcomeKind.NewCopy, next.Kind);
        Assert.Equal(edited, UnicodeTextCodec.Decode(store.GetFormats(tab.Id).Single().Data));
    }

    /// <summary>An edited Win+R command becomes a new card without a run time: it was never run, so the Run tab does not list it.</summary>
    [Fact]
    public async Task WinRCommand_EditIsACopyWithoutARunTime()
    {
        var run = (await service.AddAsync(TestData.Text("BC-TEST notepad C:\\BC-TEST\\a.txt", TestData.Now, ClipOrigin.RunDialog, source: new SourceAppInfo("Win+R", null, "Win+R"))))!;
        Assert.True(run.HasRunHistory);

        var outcome = await service.SaveEditAsync(Edit(run.Id, "BC-TEST notepad C:\\BC-TEST\\b.txt", source: new SourceAppInfo("Win+R", null, "Win+R")));

        Assert.Equal(ClipEditOutcomeKind.Copied, outcome.Kind);
        Assert.False(outcome.Entry!.HasRunHistory);
        Assert.Equal(run.Id, Assert.Single(store.Query(new ClipQuery { Filter = ClipFilter.Run }, TestContext.Current.CancellationToken)).Id);
    }

    /// <summary>A card that is not stored (an archived prompt) becomes a new card with the agent as its source: listed in the Claude tab.</summary>
    [Fact]
    public async Task UnstoredPrompt_BecomesACardInItsTab()
    {
        var outcome = await service.SaveEditAsync(Edit(null, "BC-TEST refactor the parser, keep tests green", source: PromptAgents.SourceOf(PromptAgent.ClaudeCode)));
        Assert.Equal(ClipEditOutcomeKind.Copied, outcome.Kind);
        Assert.Equal(ClipOrigin.Edited, outcome.Entry!.Origin);
        Assert.Contains(store.Query(new ClipQuery { Filter = ClipFilter.ClaudeCode }, TestContext.Current.CancellationToken), e => e.Id == outcome.Entry.Id);
    }

    /// <summary>A copy whose text a card holds already moves that card up (it is that card), announced as an update.</summary>
    [Fact]
    public async Task AsCopy_IntoAnExistingText_MovesThatCardUp()
    {
        var existing = await AddAsync("BC-TEST already here", TestData.Now);
        var card = await AddAsync("BC-TEST something else", TestData.Now.AddMinutes(1));
        events.Clear();

        var outcome = await service.SaveEditAsync(Edit(card.Id, "BC-TEST already here", asCopy: true));

        Assert.Equal(ClipEditOutcomeKind.Copied, outcome.Kind);
        Assert.Equal(existing.Id, outcome.Entry!.Id);
        Assert.Equal(EditTime, outcome.Entry.LastUsedUtc);
        Assert.Equal(ClipChangeKind.Updated, Assert.Single(events).Kind);
        Assert.Equal(2, store.Query(new ClipQuery(), TestContext.Current.CancellationToken).Count);
    }

    /// <summary>A card deleted while its edit was open is saved as a new card: the user's text is kept.</summary>
    [Fact]
    public async Task DeletedCard_IsSavedAsANewCard()
    {
        var card = await AddAsync("BC-TEST soon deleted", TestData.Now);
        await service.DeleteAsync(card.Id);
        var outcome = await service.SaveEditAsync(Edit(card.Id, "BC-TEST rescued text"));
        Assert.Equal(ClipEditOutcomeKind.Copied, outcome.Kind);
        Assert.NotEqual(card.Id, outcome.Entry!.Id);
        Assert.Equal(ClipOrigin.Edited, outcome.Entry.Origin);
    }

    /// <summary>An edit whose text the user deleted earlier is saved all the same: the user typed it, which lifts the tombstone.</summary>
    [Fact]
    public async Task EditIntoADeletedText_IsSaved()
    {
        var deleted = await AddAsync("BC-TEST deleted words", TestData.Now);
        await service.DeleteAsync(deleted.Id);
        var card = await AddAsync("BC-TEST other words", TestData.Now.AddMinutes(1));

        var inPlace = await service.SaveEditAsync(Edit(card.Id, "BC-TEST deleted words"));
        Assert.Equal(ClipEditOutcomeKind.InPlace, inPlace.Kind);

        var copy = await service.SaveEditAsync(Edit(null, "BC-TEST other words"));
        Assert.Equal(ClipEditOutcomeKind.Copied, copy.Kind);
        Assert.Equal(2, store.Query(new ClipQuery(), TestContext.Current.CancellationToken).Count);
    }

    // ---- Rules ----

    /// <summary>"Pause capturing" and ignored apps do not keep an edit out: saving is the most explicit action there is.</summary>
    [Fact]
    public async Task PauseAndIgnoredApps_DoNotApply()
    {
        var card = await AddAsync("BC-TEST paused edit", TestData.Now);
        rules = new CaptureRules
        {
            Retention = RetentionPolicy.Unlimited,
            IsPaused = true,
            IgnoredProcessNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { TestData.Notepad.ProcessName },
        };

        Assert.Equal(ClipEditOutcomeKind.InPlace, (await service.SaveEditAsync(Edit(card.Id, "BC-TEST paused edit, saved"))).Kind);
        Assert.Equal(ClipEditOutcomeKind.Copied, (await service.SaveEditAsync(Edit(card.Id, "BC-TEST paused copy", asCopy: true))).Kind);
    }

    /// <summary>
    /// The size limit, "Forget forever" and white space refuse an edit, and nothing is written; a forgotten text typed into the
    /// editor is not counted as a copy kept out.
    /// </summary>
    [Fact]
    public async Task Refusals_WriteNothing()
    {
        var secret = await AddAsync("BC-TEST secret phrase", TestData.Now);
        Assert.NotNull(await service.ForgetAsync(secret.Id));
        var card = await AddAsync("BC-TEST ordinary text", TestData.Now.AddMinutes(1));
        var before = UnicodeTextCodec.Decode(store.GetFormats(card.Id).Single().Data);

        var forgotten = await service.SaveEditAsync(Edit(card.Id, "  BC-TEST secret phrase\r\n"));
        Assert.Equal(ClipEditOutcomeKind.Forgotten, forgotten.Kind);
        Assert.False(forgotten.Saved);
        Assert.Equal(0L, store.GetForgotten().Single().BlockedCount);

        Assert.Equal(ClipEditOutcomeKind.Empty, (await service.SaveEditAsync(Edit(card.Id, " \r\n\t "))).Kind);

        rules = new CaptureRules { Retention = RetentionPolicy.Unlimited, MaxItemBytes = 16 };
        Assert.Equal(ClipEditOutcomeKind.TooLarge, (await service.SaveEditAsync(Edit(card.Id, "BC-TEST far too long for the limit"))).Kind);

        Assert.Equal(before, UnicodeTextCodec.Decode(store.GetFormats(card.Id).Single().Data));
        Assert.Single(store.Query(new ClipQuery(), TestContext.Current.CancellationToken));
    }

    // ---- Helpers ----

    /// <summary>Stores a live copy of a text and returns its card.</summary>
    /// <param name="text">The text.</param>
    /// <param name="at">When it was copied.</param>
    /// <returns>The card.</returns>
    private async Task<ClipEntry> AddAsync(string text, DateTimeOffset at) => (await service.AddAsync(TestData.Text(text, at)))!;

    /// <summary>An edit of a text, saved at <see cref="EditTime"/>, as the panel's editor sends it.</summary>
    /// <param name="id">The edited card, or <see langword="null"/> for a card that is not stored.</param>
    /// <param name="text">The edited text.</param>
    /// <param name="asCopy">Save as copy.</param>
    /// <param name="source">The source app the edit keeps (default: Notepad, the test copies' source).</param>
    /// <param name="title">The source title the edit keeps.</param>
    /// <returns>The request.</returns>
    private static ClipEditRequest Edit(long? id, string text, bool asCopy = false, SourceAppInfo? source = null, string? title = null) =>
        new(new ClipCapture
        {
            Formats = ClipEdits.TextFormats(text),
            CapturedAtUtc = EditTime,
            Origin = ClipOrigin.Edited,
            Source = source ?? TestData.Notepad,
            SourceTitle = title,
        }, id, asCopy);

    /// <summary>An edit of a file list, saved at <see cref="EditTime"/>.</summary>
    /// <param name="id">The edited card.</param>
    /// <param name="paths">The edited paths.</param>
    /// <returns>The request.</returns>
    private static ClipEditRequest EditFiles(long id, params string[] paths) =>
        new(new ClipCapture { Formats = ClipEdits.FileFormats(paths), CapturedAtUtc = EditTime, Origin = ClipOrigin.Edited, Source = TestData.Notepad }, id, AsCopy: false);

    /// <summary>A version of the test's Notepad++ tab ("new 3").</summary>
    /// <param name="text">The tab's text.</param>
    /// <param name="at">When Notepad++ wrote it.</param>
    /// <returns>The document.</returns>
    private static TrackedDocument Tab(string text, DateTimeOffset at) =>
        new(NotepadPlusPlusSources.DocumentScope, TabKey, "new 3", NotepadPlusPlusSources.TabCapture(text, "new 3", at, NotepadPlusPlusExe));

    /// <summary>Classifies a text as a tab's capture is classified.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The classification.</returns>
    private static ClassifiedClip Classify(string text) => ContentClassifier.Classify(NotepadPlusPlusSources.TabCapture(text, null, TestData.Now, NotepadPlusPlusExe))!;

    /// <summary>A card's entry for the pure rules.</summary>
    /// <param name="kind">Its kind.</param>
    /// <param name="formats">Its formats' names (default: plain text).</param>
    /// <param name="origin">Its origin.</param>
    /// <param name="run">Its Win+R run time, if any.</param>
    /// <returns>The entry.</returns>
    private static ClipEntry Entry(ClipKind kind, string? formats = null, ClipOrigin origin = ClipOrigin.Captured, DateTimeOffset? run = null) =>
        Entry(kind, formats is null ? [ClipFormatNames.UnicodeText] : [formats], origin, run);

    /// <summary>A card's entry with several formats, for the pure rules.</summary>
    /// <param name="kind">Its kind.</param>
    /// <param name="first">Its first format's name.</param>
    /// <param name="second">Its second format's name.</param>
    /// <returns>The entry.</returns>
    private static ClipEntry Entry(ClipKind kind, string first, string second) => Entry(kind, [first, second], ClipOrigin.Captured, null);

    /// <summary>The entry behind the overloads above.</summary>
    /// <param name="kind">Its kind.</param>
    /// <param name="formats">Its formats' names.</param>
    /// <param name="origin">Its origin.</param>
    /// <param name="run">Its Win+R run time, if any.</param>
    /// <returns>The entry.</returns>
    private static ClipEntry Entry(ClipKind kind, string[] formats, ClipOrigin origin, DateTimeOffset? run) => new()
    {
        Id = 1,
        Kind = kind,
        Preview = "BC-TEST",
        ContentHash = "T:test",
        Origin = origin,
        FormatNames = formats,
        LastRunUtc = run,
    };
}
