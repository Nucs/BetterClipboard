using BetterClipboard.Core.Content;
using BetterClipboard.Core.Documents;
using BetterClipboard.Core.Model;
using BetterClipboard.Core.NotepadPlusPlus;
using BetterClipboard.Core.Services;
using BetterClipboard.Core.Storage;
using Microsoft.Data.Sqlite;

namespace BetterClipboard.Core.Tests;

/// <summary>
/// Tests for tracked documents in the store and the history service (CLAUDE.md §2.41): a Notepad++ tab's text recorded,
/// updated in place (keeping its place, pins and groups) only while the tab holds its entry alone, split into a new copy,
/// left as it is when a copy, an import or another tab holds it too, renamed, deleted and imported — and the Notepad++
/// tab's filter and witness.
/// </summary>
public sealed class TrackedDocumentStoreTests : IAsyncLifetime
{
    /// <summary>Notepad++'s executable as installed.</summary>
    private const string Exe = @"C:\Program Files\Notepad++\notepad++.exe";

    /// <summary>The backup key of the test tab.</summary>
    private const string Key = @"C:\Users\BC-TEST\AppData\Roaming\Notepad++\backup\new 3@2026-11-08_101530";

    private readonly TempDirectory temp = TestData.NewTempDirectory();
    private readonly List<ClipChangedEventArgs> events = [];
    private CaptureRules rules = new() { Retention = RetentionPolicy.Unlimited };
    private ClipStore store = null!;
    private ClipHistoryService? service;

    /// <summary>Creates a store over a temp database.</summary>
    /// <returns>A completed task.</returns>
    public ValueTask InitializeAsync()
    {
        store = new ClipStore(temp.DatabasePath);
        store.Initialize();
        return ValueTask.CompletedTask;
    }

    /// <summary>Stops the service, if one was started, and deletes the temp store.</summary>
    /// <returns>A task completing after shutdown.</returns>
    public async ValueTask DisposeAsync()
    {
        if (service is not null)
        {
            await service.DisposeAsync();
        }

        temp.Dispose();
    }

    /// <summary>
    /// A first version becomes an entry with the tab's name, the Notepad++ source and the tab origin; the same text again
    /// writes nothing.
    /// </summary>
    [Fact]
    public void Record_FirstVersion_ThenUnchanged()
    {
        var first = Record("BC-TEST groceries: milk, eggs", TestData.Now);
        Assert.Equal(TrackedDocumentOutcomeKind.Created, first.Kind);
        Assert.True(first.IsNewEntry);
        var entry = first.Entry!;
        Assert.Equal("new 3", entry.SourceTitle);
        Assert.Equal(NotepadPlusPlusSources.DisplayName, entry.SourceAppName);
        Assert.Equal(ClipOrigin.NotepadPlusPlusTab, entry.Origin);
        Assert.Null(entry.EditedUtc);

        var again = Record("BC-TEST groceries: milk, eggs", TestData.Now.AddMinutes(1));
        Assert.Equal(TrackedDocumentOutcomeKind.Unchanged, again.Kind);
        Assert.Null(again.Entry);
        Assert.Single(store.Query(new ClipQuery(), TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A version that loses little replaces the text in place: same id, same place (last used unchanged), pin and group kept,
    /// the edit time set, the old text gone from search, the new one found.
    /// </summary>
    [Fact]
    public void Record_UpdateInPlace_KeepsPlacePinAndGroup()
    {
        long id = Record("BC-TEST alpha beta gamma", TestData.Now).Entry!.Id;
        var other = store.Upsert(TestData.Text("BC-TEST a later copy", TestData.Now.AddMinutes(5)), Classify(TestData.Text("BC-TEST a later copy")), null, bumpIfExists: true)!.Entry;
        Assert.True(store.SetPinned(id, true, TestData.Now.AddMinutes(6)));
        var group = store.CreateGroup("Work", "\uE8EC", TestData.Now);
        Assert.True(store.AddToGroup(id, group.Id, TestData.Now));

        var updated = Record("BC-TEST alpha beta gamma delta", TestData.Now.AddMinutes(10));
        Assert.Equal(TrackedDocumentOutcomeKind.Updated, updated.Kind);
        var entry = updated.Entry!;
        Assert.Equal(id, entry.Id);
        Assert.Equal(TestData.Now, entry.LastUsedUtc);
        Assert.Equal(TestData.Now.AddMinutes(10), entry.EditedUtc);
        Assert.True(entry.IsPinned);
        Assert.Contains(group.Id, entry.GroupIds);
        Assert.Equal(ContentHasher.ForText("BC-TEST alpha beta gamma delta"), entry.ContentHash);
        Assert.Equal("BC-TEST alpha beta gamma delta", UnicodeTextCodec.Decode(store.GetFormats(id).Single().Data));
        Assert.Single(store.Query(new ClipQuery { SearchText = "delta" }, TestContext.Current.CancellationToken));

        // Pinned entries lead; the later copy keeps its place after the pin.
        Assert.Equal([id, other.Id], store.Query(new ClipQuery(), TestContext.Current.CancellationToken).Select(e => e.Id));
    }

    /// <summary>A version that loses more than a fifth leaves the entry as it was and becomes a new copy.</summary>
    [Fact]
    public void Record_NewCopy_KeepsTheOldVersion()
    {
        string old = "BC-TEST " + new string('a', 92);
        long id = Record(old, TestData.Now).Entry!.Id;
        var split = Record("BC-TEST " + new string('a', 50), TestData.Now.AddMinutes(1));
        Assert.Equal(TrackedDocumentOutcomeKind.NewCopy, split.Kind);
        Assert.Equal(id, split.PreviousEntryId);
        Assert.NotEqual(id, split.Entry!.Id);
        Assert.Equal(old, UnicodeTextCodec.Decode(store.GetFormats(id).Single().Data));
        Assert.Equal(2, store.Query(new ClipQuery(), TestContext.Current.CancellationToken).Count);

        // The document follows its new copy: a small change updates that one.
        var after = Record("BC-TEST " + new string('a', 51), TestData.Now.AddMinutes(2));
        Assert.Equal(TrackedDocumentOutcomeKind.Updated, after.Kind);
        Assert.Equal(split.Entry.Id, after.Entry!.Id);
    }

    /// <summary>
    /// A deleted entry's text is never recorded again while the tab holds it; the tab's next change is recorded as a new
    /// entry, like a new copy.
    /// </summary>
    [Fact]
    public void Record_DeletedEntry_SameTextStaysGone_ChangeComesBack()
    {
        long id = Record("BC-TEST secret plan", TestData.Now).Entry!.Id;
        Assert.True(store.Delete(id, TestData.Now.AddMinutes(1)));
        Assert.Equal(TrackedDocumentOutcomeKind.Unchanged, Record("BC-TEST secret plan", TestData.Now.AddMinutes(2)).Kind);
        Assert.Empty(store.Query(new ClipQuery(), TestContext.Current.CancellationToken));

        var changed = Record("BC-TEST secret plan B", TestData.Now.AddMinutes(3));
        Assert.Equal(TrackedDocumentOutcomeKind.Created, changed.Kind);
        Assert.Single(store.Query(new ClipQuery(), TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// An import never resurrects deleted content (the tombstone) and is remembered without an entry; text older than the
    /// last clear is suppressed too.
    /// </summary>
    [Fact]
    public void Record_Import_RespectsTombstonesAndTheLastClear()
    {
        var copy = TestData.Text("BC-TEST deleted before", TestData.Now);
        long id = store.Upsert(copy, Classify(copy), null, bumpIfExists: true)!.Entry.Id;
        Assert.True(store.Delete(id, TestData.Now.AddMinutes(1)));
        var suppressed = store.RecordDocument(Document("BC-TEST deleted before", TestData.Now.AddMinutes(2)), Classify("BC-TEST deleted before"), isImport: true);
        Assert.Equal(TrackedDocumentOutcomeKind.Suppressed, suppressed.Kind);
        Assert.Equal(TrackedDocumentOutcomeKind.Unchanged, Record("BC-TEST deleted before", TestData.Now.AddMinutes(3)).Kind);

        store.ClearAll(TestData.Now.AddHours(1));
        var old = store.RecordDocument(Document("BC-TEST written before the clear", TestData.Now.AddMinutes(30), key: Key + "x"), Classify("BC-TEST written before the clear"), isImport: true);
        Assert.Equal(TrackedDocumentOutcomeKind.Suppressed, old.Kind);
        Assert.Empty(store.Query(new ClipQuery(), TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// An import that meets the same text in history takes that entry without moving it; a live first version bumps it.
    /// </summary>
    [Fact]
    public void Record_Duplicate_ImportKeepsItsPlace_LiveBumps()
    {
        var copy = TestData.Text("BC-TEST shared", TestData.Now);
        long id = store.Upsert(copy, Classify(copy), null, bumpIfExists: true)!.Entry.Id;
        var imported = store.RecordDocument(Document("BC-TEST shared", TestData.Now.AddMinutes(5)), Classify("BC-TEST shared"), isImport: true);
        Assert.Equal(id, imported.Entry!.Id);
        Assert.False(imported.IsNewEntry);
        Assert.Equal(TestData.Now, imported.Entry.LastUsedUtc);

        var live = store.RecordDocument(Document("BC-TEST shared", TestData.Now.AddMinutes(9), key: Key + "2"), Classify("BC-TEST shared"), isImport: false);
        Assert.Equal(id, live.Entry!.Id);
        Assert.Equal(TestData.Now.AddMinutes(9), live.Entry.LastUsedUtc);
    }

    /// <summary>
    /// An update whose text another entry already holds moves the document there (the hash is unique) and keeps both
    /// entries' texts.
    /// </summary>
    [Fact]
    public void Record_UpdateOntoAnExistingText_FollowsThatEntry()
    {
        long tab = Record("BC-TEST note one", TestData.Now).Entry!.Id;
        var copy = TestData.Text("BC-TEST note one!", TestData.Now.AddMinutes(1));
        long other = store.Upsert(copy, Classify(copy), null, bumpIfExists: true)!.Entry.Id;
        var moved = Record("BC-TEST note one!", TestData.Now.AddMinutes(2));
        Assert.Equal(TrackedDocumentOutcomeKind.Updated, moved.Kind);
        Assert.Equal(other, moved.Entry!.Id);
        Assert.Equal("BC-TEST note one", UnicodeTextCodec.Decode(store.GetFormats(tab).Single().Data));
        Assert.Equal(other, store.GetDocuments(NotepadPlusPlusSources.DocumentScope).Single().EntryId);
    }

    /// <summary>
    /// The user copies the tab's whole text, which merges into the tab's entry (content is stored once), and the tab then
    /// grows. The entry keeps the text the user copied, at the place the copy gave it; the grown text is a new copy, which the
    /// tab holds alone, so its next change updates that one in place.
    /// </summary>
    [Fact]
    public void Record_TabTextCopied_TheCopyKeepsItsText_TheTabStartsANewCopy()
    {
        const string draft = "BC-TEST draft of the plan";
        long tab = Record(draft, TestData.Now).Entry!.Id;
        var copy = TestData.Text(draft, TestData.Now.AddMinutes(1), source: NotepadPlusPlusSources.Source(Exe));
        var merged = store.Upsert(copy, Classify(copy), null, bumpIfExists: true)!;
        Assert.False(merged.IsNew);
        Assert.Equal(tab, merged.Entry.Id);

        var grown = Record(draft + ", step two", TestData.Now.AddMinutes(2));
        Assert.Equal(TrackedDocumentOutcomeKind.NewCopy, grown.Kind);
        Assert.True(grown.IsNewEntry);
        Assert.Equal(tab, grown.PreviousEntryId);
        long copyOfTab = grown.Entry!.Id;
        Assert.NotEqual(tab, copyOfTab);
        Assert.Equal(draft, TextOf(tab));
        Assert.Equal(TestData.Now.AddMinutes(1), store.GetEntry(tab)!.LastUsedUtc);
        Assert.Equal(copyOfTab, MappedEntry(Key));

        // The tab holds its new copy alone: its next change updates that one in place, and the user's copy stays as it was.
        var next = Record(draft + ", step two, step three", TestData.Now.AddMinutes(3));
        Assert.Equal(TrackedDocumentOutcomeKind.Updated, next.Kind);
        Assert.Equal(copyOfTab, next.Entry!.Id);
        Assert.Equal(draft, TextOf(tab));
        Assert.Equal(2, store.Query(new ClipQuery(), TestContext.Current.CancellationToken).Count);
    }

    /// <summary>
    /// Two tabs with the same text share one entry. When either tab changes, the shared entry keeps the text the other tab
    /// still has (its card goes on showing it, and its unchanged text stays recorded there), and the changed tab's text is a
    /// new copy: for the tab that made the entry and for the one that met it.
    /// </summary>
    [Fact]
    public void Record_TwoTabsWithOneText_NeitherRewritesTheOther()
    {
        const string same = "BC-TEST the same note in two tabs";
        const string secondText = same + ", edited in the second tab";
        const string second = Key + "-second";
        long shared = Record(same, TestData.Now).Entry!.Id;
        var met = store.RecordDocument(Document(same, TestData.Now.AddMinutes(1), key: second, title: "new 4"), Classify(same), isImport: false);
        Assert.Equal(shared, met.Entry!.Id);
        Assert.False(met.IsNewEntry);

        // The tab that made the entry changes: the entry keeps the second tab's text, which stays recorded for it.
        var first = Record(same + ", edited in the first tab", TestData.Now.AddMinutes(2));
        Assert.Equal(TrackedDocumentOutcomeKind.NewCopy, first.Kind);
        Assert.NotEqual(shared, first.Entry!.Id);
        Assert.Equal(same, TextOf(shared));
        var unchanged = store.RecordDocument(Document(same, TestData.Now.AddMinutes(3), key: second, title: "new 4"), Classify(same), isImport: false);
        Assert.Equal(TrackedDocumentOutcomeKind.Unchanged, unchanged.Kind);
        Assert.Equal(shared, MappedEntry(second));

        // The tab that met the entry changes as well: a copy of its own too, and the entry keeps the text both tabs had.
        var then = store.RecordDocument(Document(secondText, TestData.Now.AddMinutes(4), key: second, title: "new 4"), Classify(secondText), isImport: false);
        Assert.Equal(TrackedDocumentOutcomeKind.NewCopy, then.Kind);
        Assert.Equal(shared, then.PreviousEntryId);
        Assert.NotEqual(shared, then.Entry!.Id);
        Assert.NotEqual(first.Entry.Id, then.Entry.Id);
        Assert.Equal(same, TextOf(shared));
        Assert.Equal(3, store.Query(new ClipQuery(), TestContext.Current.CancellationToken).Count);
    }

    /// <summary>
    /// Another tab's update arrives at exactly this tab's text, so that tab follows the text onto this tab's entry (the hash
    /// is unique), and then changes on. The entry holds the other tab's version as well, so this tab's next change becomes a
    /// new copy too, although no other tab maps to the entry any more.
    /// </summary>
    [Fact]
    public void Record_AnotherTabFollowsItsTextOntoTheEntry_TheEntryStaysAsItIs()
    {
        const string text = "BC-TEST alpha note";
        const string theirText = text + ", the other tab's part";
        const string other = Key + "-other";
        long mine = Record(text, TestData.Now).Entry!.Id;
        long theirs = store.RecordDocument(Document(text + "s", TestData.Now.AddMinutes(1), key: other, title: "new 4"), Classify(text + "s"), isImport: false).Entry!.Id;
        Assert.NotEqual(mine, theirs);

        var followed = store.RecordDocument(Document(text, TestData.Now.AddMinutes(2), key: other, title: "new 4"), Classify(text), isImport: false);
        Assert.Equal(TrackedDocumentOutcomeKind.Updated, followed.Kind);
        Assert.Equal(mine, followed.Entry!.Id);
        var onward = store.RecordDocument(Document(theirText, TestData.Now.AddMinutes(3), key: other, title: "new 4"), Classify(theirText), isImport: false);
        Assert.Equal(TrackedDocumentOutcomeKind.NewCopy, onward.Kind);
        Assert.NotEqual(mine, MappedEntry(other));

        var next = Record(text + ", this tab's part", TestData.Now.AddMinutes(4));
        Assert.Equal(TrackedDocumentOutcomeKind.NewCopy, next.Kind);
        Assert.Equal(mine, next.PreviousEntryId);
        Assert.Equal(text, TextOf(mine));
        Assert.Equal(text + "s", TextOf(theirs));
    }

    /// <summary>
    /// The tab's first version meets the user's own copy of the same text, as a live version or in the first activation's
    /// import: the tab maps to that copy without having made it, so its next version leaves the copy as the user made it and
    /// becomes a new copy.
    /// </summary>
    /// <param name="isImport">Whether the first version is the first activation's import.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Record_FirstVersionMeetsTheUsersCopy_TheNextVersionLeavesIt(bool isImport)
    {
        const string text = "BC-TEST copied before the tab was read";
        var copy = TestData.Text(text, TestData.Now);
        long mine = store.Upsert(copy, Classify(copy), null, bumpIfExists: true)!.Entry.Id;
        var first = store.RecordDocument(Document(text, TestData.Now.AddMinutes(1)), Classify(text), isImport);
        Assert.Equal(TrackedDocumentOutcomeKind.Created, first.Kind);
        Assert.Equal(mine, first.Entry!.Id);
        Assert.False(first.IsNewEntry);

        var next = Record(text + " and typed on", TestData.Now.AddMinutes(2));
        Assert.Equal(TrackedDocumentOutcomeKind.NewCopy, next.Kind);
        Assert.Equal(mine, next.PreviousEntryId);
        Assert.NotEqual(mine, next.Entry!.Id);
        Assert.Equal(text, TextOf(mine));
        Assert.Equal(ClipOrigin.Captured, store.GetEntry(mine)!.Origin);
    }

    /// <summary>
    /// An update whose text another entry already holds moves the tab onto that entry (the hash is unique), which the tab did
    /// not make: the tab's next version leaves it as it is and becomes a new copy, and the tab's first entry keeps its text.
    /// </summary>
    [Fact]
    public void Record_UpdateOntoAnExistingText_TheNextVersionLeavesThatEntry()
    {
        long tab = Record("BC-TEST note one", TestData.Now).Entry!.Id;
        var copy = TestData.Text("BC-TEST note one!", TestData.Now.AddMinutes(1));
        long other = store.Upsert(copy, Classify(copy), null, bumpIfExists: true)!.Entry.Id;
        Assert.Equal(other, Record("BC-TEST note one!", TestData.Now.AddMinutes(2)).Entry!.Id);

        var next = Record("BC-TEST note one!!", TestData.Now.AddMinutes(3));
        Assert.Equal(TrackedDocumentOutcomeKind.NewCopy, next.Kind);
        Assert.Equal(other, next.PreviousEntryId);
        Assert.NotEqual(other, next.Entry!.Id);
        Assert.NotEqual(tab, next.Entry.Id);
        Assert.Equal("BC-TEST note one!", TextOf(other));
        Assert.Equal("BC-TEST note one", TextOf(tab));
        Assert.Equal(next.Entry.Id, MappedEntry(Key));
    }

    /// <summary>
    /// Windows' own clipboard history brings the tab's text over at a start (the user copied it while Windows kept a
    /// history), which merges into the tab's entry without moving it: that import holds the entry too, so the tab's next
    /// version becomes a new copy and the entry keeps the text where it was.
    /// </summary>
    [Fact]
    public void Record_WindowsHistoryImportMeetsTheEntry_TheNextVersionLeavesIt()
    {
        const string text = "BC-TEST kept by Windows too";
        long tab = Record(text, TestData.Now).Entry!.Id;
        var imported = TestData.Text(text, TestData.Now.AddMinutes(1), ClipOrigin.WindowsHistory);
        var merged = store.Upsert(imported, Classify(imported), null, bumpIfExists: false)!;
        Assert.Equal(tab, merged.Entry.Id);
        Assert.False(merged.Changed);

        var next = Record(text + ", and more", TestData.Now.AddMinutes(2));
        Assert.Equal(TrackedDocumentOutcomeKind.NewCopy, next.Kind);
        Assert.Equal(tab, next.PreviousEntryId);
        Assert.Equal(text, TextOf(tab));
        Assert.Equal(TestData.Now, store.GetEntry(tab)!.LastUsedUtc);
    }

    /// <summary>
    /// A tab that holds its entry alone still updates it in place after the user pinned it, grouped it, gave it a title and
    /// pasted it from the panel (none of that is another holder), keeping all of it.
    /// </summary>
    [Fact]
    public void Record_SoleHolder_PinGroupTitleAndPaste_StillUpdateInPlace()
    {
        long id = Record("BC-TEST the tab's own note", TestData.Now).Entry!.Id;
        Assert.True(store.SetPinned(id, true, TestData.Now.AddMinutes(1)));
        var group = store.CreateGroup("Work", "\uE8EC", TestData.Now);
        Assert.True(store.AddToGroup(id, group.Id, TestData.Now.AddMinutes(2)));
        Assert.NotNull(store.SetTitle(id, new CardTitle("BC-TEST title", TitlePlace.Start, HidesSource: false)));
        Assert.True(store.Touch(id, TestData.Now.AddMinutes(3)));

        var updated = Record("BC-TEST the tab's own note, longer", TestData.Now.AddMinutes(4));
        Assert.Equal(TrackedDocumentOutcomeKind.Updated, updated.Kind);
        var entry = updated.Entry!;
        Assert.Equal(id, entry.Id);
        Assert.True(entry.IsPinned);
        Assert.Contains(group.Id, entry.GroupIds);
        Assert.Equal("BC-TEST title", entry.Title?.Text);
        Assert.Equal(TestData.Now.AddMinutes(3), entry.LastUsedUtc);
        Assert.Equal("BC-TEST the tab's own note, longer", TextOf(id));

        // An update in place keeps the tab the entry's only holder: typing on goes on updating the same entry.
        var again = Record("BC-TEST the tab's own note, longer still", TestData.Now.AddMinutes(5));
        Assert.Equal(TrackedDocumentOutcomeKind.Updated, again.Kind);
        Assert.Equal(id, again.Entry!.Id);
        Assert.Single(store.Query(new ClipQuery(), TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A mapping an older build added for another tab whose text met this tab's entry (that build marks no merge) still keeps
    /// this tab from rewriting the entry: the other mappings are looked up whenever a change would be made in place.
    /// </summary>
    [Fact]
    public void Record_AnOlderBuildsMappingToTheEntry_TheEntryStaysAsItIs()
    {
        const string text = "BC-TEST met by an older build";
        long tab = Record(text, TestData.Now).Entry!.Id;
        ExecuteRaw(
            """
            INSERT INTO tracked_documents (scope, doc_key, clip_id, content_hash, lost_chars, peak_length, title, seen_utc)
            SELECT scope, doc_key || '-older', clip_id, content_hash, lost_chars, peak_length, 'new 4', seen_utc FROM tracked_documents;
            """);

        var next = Record(text + ", grown", TestData.Now.AddMinutes(1));
        Assert.Equal(TrackedDocumentOutcomeKind.NewCopy, next.Kind);
        Assert.Equal(tab, next.PreviousEntryId);
        Assert.Equal(text, TextOf(tab));
        Assert.Equal(tab, MappedEntry(Key + "-older"));
    }

    /// <summary>A renamed tab renames its entry, through a new name for the same text or a moved key.</summary>
    [Fact]
    public void Rename_TitleAndKey()
    {
        long id = Record("BC-TEST rename me", TestData.Now).Entry!.Id;
        var renamed = store.RecordDocument(Document("BC-TEST rename me", TestData.Now, title: "Plans"), Classify("BC-TEST rename me"), isImport: false);
        Assert.Equal(TrackedDocumentOutcomeKind.Unchanged, renamed.Kind);
        Assert.Equal("Plans", renamed.Entry!.SourceTitle);

        Assert.True(store.RenameDocument(NotepadPlusPlusSources.DocumentScope, Key, Key + "-moved", "Ideas"));
        Assert.Equal("Ideas", store.GetEntry(id)!.SourceTitle);
        Assert.False(store.RenameDocument(NotepadPlusPlusSources.DocumentScope, Key, Key + "-other", null));
        Assert.Equal(Key + "-moved", store.GetDocuments(NotepadPlusPlusSources.DocumentScope).Single().Key);

        Assert.Equal(1, store.RemoveDocuments(NotepadPlusPlusSources.DocumentScope, [Key + "-moved"]));
        Assert.Empty(store.GetDocuments(NotepadPlusPlusSources.DocumentScope));
        Assert.NotNull(store.GetEntry(id));
    }

    /// <summary>
    /// The Notepad++ filter lists both origins and every copy made in Notepad++, never another app's copies.
    /// </summary>
    [Fact]
    public void Filter_ListsTabsFilesAndNotepadPlusPlusCopies()
    {
        long tab = Record("BC-TEST tab text", TestData.Now).Entry!.Id;
        var file = NotepadPlusPlusSources.FileCapture(@"C:\BC-TEST\notes.md", TestData.Now.AddMinutes(1), Exe);
        long opened = store.Upsert(file, Classify(file), null, bumpIfExists: true)!.Entry.Id;
        var copied = TestData.Text("BC-TEST copied in Notepad++", TestData.Now.AddMinutes(2), source: NotepadPlusPlusSources.Source(Exe));
        long copy = store.Upsert(copied, Classify(copied), null, bumpIfExists: true)!.Entry.Id;
        var elsewhere = TestData.Text("BC-TEST copied in Notepad", TestData.Now.AddMinutes(3), source: TestData.Notepad);
        store.Upsert(elsewhere, Classify(elsewhere), null, bumpIfExists: true);

        var listed = store.Query(new ClipQuery { Filter = ClipFilter.NotepadPlusPlus }, TestContext.Current.CancellationToken).Select(e => e.Id).ToArray();
        Assert.Equal([copy, opened, tab], listed);
        Assert.True(store.GetEntry(opened)!.IsPathText);
        Assert.Contains(store.Query(new ClipQuery { Filter = ClipFilter.Files }, TestContext.Current.CancellationToken), e => e.Id == opened);
    }

    /// <summary>
    /// Reopening a file moves its one entry from its old date to now, and lifts a tombstone (opening is explicit).
    /// </summary>
    [Fact]
    public void FileOpened_Reopen_MovesTheOneEntry()
    {
        var first = NotepadPlusPlusSources.FileCapture(@"C:\BC-TEST\a.txt", TestData.Now, Exe);
        long id = store.Upsert(first, Classify(first), null, bumpIfExists: true)!.Entry.Id;
        var later = TestData.Text("BC-TEST something else", TestData.Now.AddMinutes(1));
        store.Upsert(later, Classify(later), null, bumpIfExists: true);
        var again = NotepadPlusPlusSources.FileCapture(@"C:\BC-TEST\a.txt", TestData.Now.AddMinutes(2), Exe);
        var bumped = store.Upsert(again, Classify(again), null, bumpIfExists: true)!;
        Assert.False(bumped.IsNew);
        Assert.Equal(id, bumped.Entry.Id);
        Assert.Equal(TestData.Now.AddMinutes(2), bumped.Entry.LastUsedUtc);
        Assert.Equal(id, store.Query(new ClipQuery(), TestContext.Current.CancellationToken).First().Id);

        Assert.True(store.Delete(id, TestData.Now.AddMinutes(3)));
        var reopened = NotepadPlusPlusSources.FileCapture(@"C:\BC-TEST\a.txt", TestData.Now.AddMinutes(4), Exe);
        Assert.NotNull(store.Upsert(reopened, Classify(reopened), null, bumpIfExists: true));
    }

    /// <summary>
    /// A store from before the columns and the table gets them at the next start: existing rows read without a title and
    /// never edited, and recording works.
    /// </summary>
    [Fact]
    public void Schema_AddedToAnOlderStore()
    {
        var copy = TestData.Text("BC-TEST from an older build", TestData.Now);
        long id = store.Upsert(copy, Classify(copy), null, bumpIfExists: true)!.Entry.Id;
        using (var connection = new SqliteConnection($"Data Source={temp.DatabasePath};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE tracked_documents; ALTER TABLE clips DROP COLUMN source_title; ALTER TABLE clips DROP COLUMN edited_utc;";
            command.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        var reopened = new ClipStore(temp.DatabasePath);
        reopened.Initialize();
        var entry = reopened.GetEntry(id)!;
        Assert.Null(entry.SourceTitle);
        Assert.Null(entry.EditedUtc);
        store = reopened;
        Assert.Equal(TrackedDocumentOutcomeKind.Created, Record("BC-TEST after the upgrade", TestData.Now).Kind);
    }

    /// <summary>
    /// A mapping kept by a build from before the holder rule (no <c>owns_clip</c> column) cannot tell whether a copy, an
    /// import or another tab met its entry since: at the next start the column comes back empty, the tab's next change
    /// becomes a new copy once and leaves the entry as it is, and the tab updates that copy in place from then on. An older
    /// build that writes the mapping again afterwards (without the column) has the same effect.
    /// </summary>
    [Fact]
    public void Schema_MappingFromBeforeTheHolderRule_StartsOneNewCopy()
    {
        long before = Record("BC-TEST a tab from before", TestData.Now).Entry!.Id;
        ExecuteRaw("ALTER TABLE tracked_documents DROP COLUMN owns_clip;");
        SqliteConnection.ClearAllPools();
        var reopened = new ClipStore(temp.DatabasePath);
        reopened.Initialize();
        store = reopened;

        var next = Record("BC-TEST a tab from before, changed", TestData.Now.AddMinutes(1));
        Assert.Equal(TrackedDocumentOutcomeKind.NewCopy, next.Kind);
        Assert.Equal(before, next.PreviousEntryId);
        Assert.Equal("BC-TEST a tab from before", TextOf(before));
        long copy = next.Entry!.Id;
        var after = Record("BC-TEST a tab from before, changed again", TestData.Now.AddMinutes(2));
        Assert.Equal(TrackedDocumentOutcomeKind.Updated, after.Kind);
        Assert.Equal(copy, after.Entry!.Id);

        // An older build rewrites every mapping the way it knows (INSERT OR REPLACE without the column): not alone again.
        ExecuteRaw(
            """
            INSERT OR REPLACE INTO tracked_documents (scope, doc_key, clip_id, content_hash, lost_chars, peak_length, title, seen_utc)
            SELECT scope, doc_key, clip_id, content_hash, lost_chars, peak_length, title, seen_utc FROM tracked_documents;
            """);
        var downgraded = Record("BC-TEST a tab from before, changed again and again", TestData.Now.AddMinutes(3));
        Assert.Equal(TrackedDocumentOutcomeKind.NewCopy, downgraded.Kind);
        Assert.Equal(copy, downgraded.PreviousEntryId);
        Assert.Equal("BC-TEST a tab from before, changed again", TextOf(copy));
    }

    /// <summary>
    /// Through the service: pause skips live versions but not the first activation's import; ignored apps, the size limit,
    /// "Forget forever" and the whitespace rule always apply.
    /// </summary>
    /// <returns>A task completing after the checks.</returns>
    [Fact]
    public async Task Service_AppliesTheCaptureRules()
    {
        var history = Start();
        rules = rules with { IsPaused = true };
        Assert.Equal(TrackedDocumentOutcomeKind.Skipped, (await history.RecordDocumentAsync(Document("BC-TEST while paused", TestData.Now))).Kind);
        var imported = await history.RecordDocumentsAsync([Document("BC-TEST while paused", TestData.Now)], isImport: true);
        Assert.Equal(TrackedDocumentOutcomeKind.Created, imported.Single().Kind);

        rules = new CaptureRules { Retention = RetentionPolicy.Unlimited, IgnoredProcessNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "notepad++" } };
        Assert.Equal(TrackedDocumentOutcomeKind.Skipped, (await history.RecordDocumentAsync(Document("BC-TEST ignored", TestData.Now, key: Key + "i"))).Kind);

        rules = new CaptureRules { Retention = RetentionPolicy.Unlimited, MaxItemBytes = 10 };
        Assert.Equal(TrackedDocumentOutcomeKind.Skipped, (await history.RecordDocumentAsync(Document("BC-TEST too large", TestData.Now, key: Key + "s"))).Kind);

        rules = new CaptureRules { Retention = RetentionPolicy.Unlimited };
        var copy = TestData.Text("BC-TEST forgotten text", TestData.Now);
        var stored = await history.AddAsync(copy);
        await history.ForgetAsync(stored!.Id);
        Assert.Equal(TrackedDocumentOutcomeKind.Skipped, (await history.RecordDocumentAsync(Document("BC-TEST forgotten text", TestData.Now, key: Key + "f"))).Kind);

        // A tab emptied down to whitespace is no more kept than a whitespace copy (CLAUDE.md §2.3), in a live look and in the
        // first activation's import alike; the tab keeps its last real version.
        var tab = await history.RecordDocumentAsync(Document("BC-TEST a real note", TestData.Now, key: Key + "w"));
        Assert.Equal(TrackedDocumentOutcomeKind.Created, tab.Kind);
        Assert.Equal(TrackedDocumentOutcomeKind.Skipped, (await history.RecordDocumentAsync(Document(" \r\n", TestData.Now.AddMinutes(1), key: Key + "w"))).Kind);
        Assert.Equal(TrackedDocumentOutcomeKind.Skipped, (await history.RecordDocumentsAsync([Document("\t", TestData.Now, key: Key + "x")], isImport: true)).Single().Kind);
        Assert.Equal("BC-TEST a real note", (await history.QueryAsync(new ClipQuery { SearchText = "real note" }, TestContext.Current.CancellationToken)).Single().Preview);
    }

    /// <summary>
    /// One tab of several cannot be stored (the drive is full): the batch says which one, apart from those a rule refused,
    /// and stores the others; offered again it is stored too. It used to look like one a rule refused, which nobody offers
    /// again.
    /// </summary>
    /// <returns>A task completing after the checks.</returns>
    [Fact]
    public async Task Service_ABatchTellsWhatItCouldNotStore()
    {
        var history = Start();
        ExecuteRaw("CREATE TRIGGER bc_test_no BEFORE INSERT ON tracked_documents WHEN new.doc_key LIKE '%refused' BEGIN SELECT RAISE(ABORT, 'BC-TEST: no room'); END;");
        TrackedDocument[] batch =
        [
            Document("BC-TEST one", TestData.Now, key: Key + "1"),
            Document("BC-TEST two", TestData.Now, key: Key + "refused"),
            Document(" ", TestData.Now, key: Key + "3"),
            Document("BC-TEST four", TestData.Now, key: Key + "4"),
        ];
        var outcomes = await history.RecordDocumentsAsync(batch, isImport: true);
        Assert.Equal(
            [TrackedDocumentOutcomeKind.Created, TrackedDocumentOutcomeKind.Failed, TrackedDocumentOutcomeKind.Skipped, TrackedDocumentOutcomeKind.Created],
            outcomes.Select(outcome => outcome.Kind));
        Assert.Equal(["BC-TEST four", "BC-TEST one"], (await history.QueryAsync(new ClipQuery(), TestContext.Current.CancellationToken)).Select(entry => entry.Preview).Order());

        ExecuteRaw("DROP TRIGGER bc_test_no;");
        Assert.Equal(TrackedDocumentOutcomeKind.Created, (await history.RecordDocumentsAsync([batch[1]], isImport: true)).Single().Kind);
    }

    /// <summary>
    /// Through the service: a new entry raises Added, an update in place raises Updated, a batch raises one Reset — and the
    /// Notepad++ tab's witness follows (the tab shows with its first entry).
    /// </summary>
    /// <returns>A task completing after the checks.</returns>
    [Fact]
    public async Task Service_EventsAndTheNotepadPlusPlusTab()
    {
        var history = Start();
        await history.PruneAsync();
        Assert.False(history.HasNotepadPlusPlusEntries);

        var created = await history.RecordDocumentAsync(Document("BC-TEST one", TestData.Now));
        Assert.True(history.HasNotepadPlusPlusEntries);
        await history.RecordDocumentAsync(Document("BC-TEST one two", TestData.Now.AddMinutes(1)));
        await history.RecordDocumentsAsync([Document("BC-TEST other tab", TestData.Now, key: Key + "o")], isImport: false);
        ClipChangeKind[] kinds;
        lock (events)
        {
            kinds = [.. events.Select(e => e.Kind)];
        }

        Assert.Equal([ClipChangeKind.Added, ClipChangeKind.Updated, ClipChangeKind.Reset], kinds);

        await history.DeleteAsync(created.Entry!.Id);
        Assert.True(history.HasNotepadPlusPlusEntries);
        var remaining = store.Query(new ClipQuery { Filter = ClipFilter.NotepadPlusPlus }, TestContext.Current.CancellationToken).Single();
        await history.DeleteAsync(remaining.Id);
        Assert.False(history.HasNotepadPlusPlusEntries);
    }

    /// <summary>Starts a history service over the test store, recording its change events.</summary>
    /// <returns>The started service.</returns>
    private ClipHistoryService Start()
    {
        service = new ClipHistoryService(store, null, () => rules);
        service.Changed += (_, change) =>
        {
            lock (events)
            {
                events.Add(change);
            }
        };
        service.Start();
        return service;
    }

    /// <summary>The text an entry holds now (its <c>CF_UNICODETEXT</c>), to tell whose text an entry kept.</summary>
    /// <param name="id">The entry.</param>
    /// <returns>The text.</returns>
    private string TextOf(long id) =>
        UnicodeTextCodec.Decode(store.GetFormats(id).Single(f => f.Name == ClipFormatNames.UnicodeText).Data);

    /// <summary>The entry a tab's mapping points to now.</summary>
    /// <param name="key">The tab's backup key.</param>
    /// <returns>The entry's id, or <see langword="null"/> when the mapping holds none (deleted, suppressed).</returns>
    private long? MappedEntry(string key) =>
        store.GetDocuments(NotepadPlusPlusSources.DocumentScope).Single(m => m.Key == key).EntryId;

    /// <summary>
    /// Runs SQL on the test's database through a connection of its own, as an older build (or a store from before a column)
    /// would leave the file; the store's pooled connections see the change at their next transaction.
    /// </summary>
    /// <param name="sql">The statements.</param>
    private void ExecuteRaw(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={temp.DatabasePath};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    /// <summary>Records a version of the test tab straight into the store (a live version).</summary>
    /// <param name="text">The tab's text.</param>
    /// <param name="at">When Notepad++ wrote it.</param>
    /// <returns>The outcome.</returns>
    private TrackedDocumentOutcome Record(string text, DateTimeOffset at) =>
        store.RecordDocument(Document(text, at), Classify(text), isImport: false);

    /// <summary>A version of a Notepad++ tab.</summary>
    /// <param name="text">The tab's text.</param>
    /// <param name="at">When Notepad++ wrote it.</param>
    /// <param name="key">The tab's backup key (default: the test tab).</param>
    /// <param name="title">The tab's name (default: "new 3").</param>
    /// <returns>The document.</returns>
    private static TrackedDocument Document(string text, DateTimeOffset at, string key = Key, string title = "new 3") =>
        new(NotepadPlusPlusSources.DocumentScope, key, title, NotepadPlusPlusSources.TabCapture(text, title, at, Exe));

    /// <summary>Classifies a text as a tab's capture would be classified.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The classification.</returns>
    private static ClassifiedClip Classify(string text) => ContentClassifier.Classify(NotepadPlusPlusSources.TabCapture(text, null, TestData.Now, Exe))!;

    /// <summary>Classifies a capture.</summary>
    /// <param name="capture">The capture.</param>
    /// <returns>The classification.</returns>
    private static ClassifiedClip Classify(ClipCapture capture) => ContentClassifier.Classify(capture)!;
}
