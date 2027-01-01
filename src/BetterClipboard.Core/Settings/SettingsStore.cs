using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Json;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Startup;
using BetterClipboard.Core.Storage;

namespace BetterClipboard.Core.Settings;

/// <summary>
/// Loads and saves <see cref="AppSettings"/> as JSON and publishes changes.
/// </summary>
/// <remarks>
/// <para>
/// Loading is forgiving: a missing file yields defaults; a corrupt file is renamed to
/// <c>settings.json.corrupt-&lt;timestamp&gt;</c> (so the user can recover it) and defaults are used —
/// the app must always start.
/// </para>
/// <para>
/// <b>A file that cannot be read is not a corrupt one</b> (CLAUDE.md §2.88). Another program holds it for a moment, or
/// this user may not read it: the user's settings are all in there. <see cref="TryLoad()"/> says so and changes nothing, and
/// the app waits (<see cref="HeldFile.StartWait"/>). When the wait is over, <see cref="Load"/> runs on the defaults and
/// remembers that the file was never read (<see cref="HasUnreadFile"/>): nothing is written over it, and the settings in it
/// come back as soon as it can be read, with whatever was changed meanwhile on top (<see cref="TryAdoptUnreadFile"/>).
/// Whoever acts on a setting in a way that cannot be taken back (a limit that deletes, an import) must look at
/// <see cref="HasUnreadFile"/> first and wait for the user's own choice.
/// </para>
/// <para>
/// Saving is atomic and flushed to the drive (<see cref="AtomicFile"/>), so neither a crash nor a power cut leaves a
/// truncated file or one full of zeros.
/// <see cref="Current"/> is swapped with a reference assignment and is therefore safe to read from any thread.
/// </para>
/// <para>
/// <b>A change applies whether or not it can be saved.</b> With the drive full or the file held, <see cref="Update"/> still
/// changes <see cref="Current"/> and tells everyone, notes the failure (<see cref="SaveFailure"/>) and raises
/// <see cref="SaveFailed"/>, and <see cref="TrySave"/> writes it later. It used to throw between the two: the tray menu then
/// said "Pause capturing" was on while copies were still recorded (the review of 2026-12-22). Whoever must know that the
/// change is on the drive (the installer's commands, whose process ends) looks at <see cref="SaveFailure"/> afterwards.
/// </para>
/// </remarks>
public sealed class SettingsStore
{
    /// <summary>
    /// What the name of an archive begins with (<see cref="Archive"/>). Frozen: a move between editions finds the archives of
    /// every version by it, and users look for it in the data folder.
    /// </summary>
    public const string ArchivePrefix = "settings-before-reset-";

    /// <summary>What it ends with: the content is a whole <c>settings.json</c>.</summary>
    private const string ArchiveSuffix = ".json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly Lock gate = new();
    private AppSettings current = new();

    /// <summary>
    /// The defaults this store runs on because the user's file could not be read; <see langword="null"/> once the file was
    /// read (or does not exist). While it is set, nothing may be written over the file, and it is what tells the changes
    /// made since then from the defaults (<see cref="SettingsMerge"/>). Written under <see cref="gate"/>.
    /// </summary>
    private AppSettings? unreadDefaults;

    /// <summary>Why the settings in effect are not on the drive; <see langword="null"/> once they are. Written under <see cref="gate"/>.</summary>
    private Exception? saveFailure;

    /// <summary>
    /// Creates a store for the settings file at <paramref name="path"/>. Call <see cref="Load"/> to read it.
    /// </summary>
    /// <param name="path">Full path of <c>settings.json</c>.</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is null or blank.</exception>
    public SettingsStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        FilePath = path;
    }

    /// <summary>
    /// Raised after settings changed through <see cref="Update"/>, or came back from a file that could not be read before
    /// (<see cref="TryAdoptUnreadFile"/>), on the calling thread, with the new snapshot; also when it could not be saved.
    /// </summary>
    public event EventHandler<AppSettings>? Changed;

    /// <summary>
    /// Raised after <see cref="Changed"/> when the change could not be written, on the calling thread, with the reason: every
    /// time, not only the first (<see cref="SettingsSaveRetry"/> tries again from here). Not raised by <see cref="TrySave"/>.
    /// </summary>
    public event EventHandler<Exception>? SaveFailed;

    /// <summary>Path of the settings file.</summary>
    public string FilePath { get; }

    /// <summary>The current (normalized) settings snapshot.</summary>
    public AppSettings Current => Volatile.Read(ref current);

    /// <summary>
    /// Whether the user's file exists but could not be read, so the defaults apply for now: the user's own choices are not
    /// known. Whoever asks a question "because nothing was chosen yet" must look here first, or it asks a user who answered
    /// long ago.
    /// </summary>
    public bool HasUnreadFile => Volatile.Read(ref unreadDefaults) is not null;

    /// <summary>
    /// Whether a change applies that is not on the drive: it could not be written (<see cref="SaveFailure"/>), or it waits
    /// for a file that was never read (<see cref="HasUnreadFile"/>). It is lost when the app ends before
    /// <see cref="TrySave"/>, or <see cref="TryAdoptUnreadFile"/> in the second case, worked.
    /// </summary>
    public bool HasUnsavedChanges => SaveFailure is not null || HasChangesOnDefaults;

    /// <summary>
    /// Why the last change could not be written; <see langword="null"/> when nothing is owed, or when it only waits for a
    /// file that was never read.
    /// </summary>
    public Exception? SaveFailure => Volatile.Read(ref saveFailure);

    /// <summary>
    /// Whether something was changed while the user's file could not be read. Every change makes a new snapshot, so the very
    /// object of the defaults means that nothing was.
    /// </summary>
    private bool HasChangesOnDefaults => Volatile.Read(ref unreadDefaults) is { } defaults && !ReferenceEquals(Current, defaults);

    /// <summary>
    /// Reads the settings file (see class remarks for failure behavior), and runs on the defaults when it cannot be read.
    /// Where there is time, wait for the file first (<see cref="TryLoad()"/>).
    /// </summary>
    /// <param name="rememberedLanguage">
    /// Asked only when the file cannot be read: the interface language as it was last seen
    /// (<see cref="InterfaceLanguageCopy.Read"/>), or <see langword="null"/> when nobody knows it. The defaults then speak
    /// it, so the user's language is not one of the things a held file takes away.
    /// </param>
    /// <returns>The loaded, normalized settings (also available as <see cref="Current"/>).</returns>
    public AppSettings Load(Func<string?>? rememberedLanguage = null)
    {
        if (!TryLoad())
        {
            lock (gate)
            {
                // We know neither Pause nor the user's additional ignored apps. Never let unread preferences
                // authorize recording. Use the same paused snapshot as the merge base so that it is temporary.
                var defaults = new AppSettings { IsCapturePaused = true };
                if (rememberedLanguage?.Invoke() is { } language)
                {
                    // Part of what later changes are compared with, so it is no change of its own: the file's language
                    // comes back with the file, unless the user picks another one meanwhile.
                    defaults = defaults with { InterfaceLanguage = language };
                }

                defaults = defaults.Normalize();
                Volatile.Write(ref current, defaults);
                Volatile.Write(ref unreadDefaults, defaults);
            }

            AppLog.Warn("The settings file cannot be read now; running on the defaults until it can. The file is left as it is.");
        }

        return Current;
    }

    /// <summary>
    /// Reads the settings file unless something keeps it from being read; then nothing changes, and the caller decides
    /// whether to try again or to go on without it (<see cref="Load"/>).
    /// </summary>
    /// <returns>
    /// <see langword="true"/> when <see cref="Current"/> is what the file says (the defaults for a missing or a corrupt one);
    /// <see langword="false"/> when the file is there and could not be read (<see cref="HeldFile"/>).
    /// </returns>
    public bool TryLoad()
    {
        lock (gate)
        {
            if (!TryRead(out var loaded, out _))
            {
                return false;
            }

            Volatile.Write(ref current, loaded.Normalize());
            Volatile.Write(ref unreadDefaults, null);
            Volatile.Write(ref saveFailure, null);
            return true;
        }
    }

    /// <summary>
    /// <see cref="TryLoad()"/>, trying again for up to <paramref name="timeout"/> while the file is held. Blocks: for the
    /// installer's commands, which are processes of their own, never for the app's window thread.
    /// </summary>
    /// <param name="timeout">How long to wait at most, e.g. <see cref="HeldFile.CommandWait"/>.</param>
    /// <returns>Whether the settings were read (see <see cref="TryLoad()"/>).</returns>
    public bool TryLoad(TimeSpan timeout) =>
        // The read itself is tried again, not only a check before it: the file may be taken between the two.
        HeldFile.Wait(() => !TryLoad(), timeout);

    /// <summary>
    /// Whether <see cref="TryLoad()"/> would fail now: another program holds the file, or has it open and is not done writing
    /// it. Changes nothing, not even for a corrupt file.
    /// </summary>
    /// <param name="path">Settings file path.</param>
    /// <returns><see langword="true"/> when the settings in the file cannot be had now but may be in a moment.</returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is null or blank.</exception>
    public static bool IsHeld(string path) => new SettingsStore(path).Read(out _, out _) == FileState.Held;

    /// <summary>
    /// After a start on the defaults (<see cref="HasUnreadFile"/>): takes the user's own settings over once their file can be
    /// read, puts what was changed meanwhile on top, saves that, and raises <see cref="Changed"/>. Call it from time to time
    /// while <see cref="HasUnreadFile"/> is <see langword="true"/>. A save that fails is noted as for any change
    /// (<see cref="SaveFailure"/>).
    /// </summary>
    /// <returns>
    /// <see langword="true"/> when the user's settings apply again; <see langword="false"/> when there was nothing to take
    /// over or the file is still held.
    /// </returns>
    public bool TryAdoptUnreadFile()
    {
        bool adopted;
        Exception? failure = null;
        lock (gate)
        {
            adopted = AdoptUnreadFile(out bool changed);
            if (changed)
            {
                failure = Write(Current);
            }
        }

        // Also when the save failed: everyone who follows the settings must hear that they are the user's again.
        if (adopted)
        {
            Announce(Current, failure);
        }

        return adopted;
    }

    /// <summary>
    /// Writes the settings in effect if a change of theirs could not be written before (<see cref="SaveFailure"/>); nothing
    /// otherwise. Raises no event: nothing changes. Any thread.
    /// </summary>
    /// <returns>
    /// Whether no failed save is owed any more. Changes waiting for a file that was never read do not count: only
    /// <see cref="TryAdoptUnreadFile"/> may bring those to the drive.
    /// </returns>
    public bool TrySave()
    {
        lock (gate)
        {
            return saveFailure is null || Write(Current) is null;
        }
    }

    /// <summary>
    /// Writes the settings in effect to a new file beside <see cref="FilePath"/>, which stays for good: nothing in BetterClipboard
    /// replaces or deletes an archive (CLAUDE.md §2.97; the owner: "Keep reset forever in a file archived, simple"). To have
    /// them back, put it in the place of <c>settings.json</c> while BetterClipboard does not run.
    /// </summary>
    /// <remarks>
    /// The settings in effect, not a copy of the file: a change that could not be saved yet (<see cref="HasUnsavedChanges"/>)
    /// is in the archive too. Flushed to the drive before this returns, so that whoever changes the settings next
    /// (<see cref="SettingsReset.Run"/>) can rely on it.
    /// </remarks>
    /// <param name="now">The time for the file's name, in the offset the user is to read it in.</param>
    /// <returns>The full path of the new file.</returns>
    /// <exception cref="InvalidOperationException">
    /// The user's file was never read (<see cref="HasUnreadFile"/>): these are the defaults, and an archive of them would only
    /// look like the user's settings.
    /// </exception>
    /// <exception cref="IOException">The file could not be written (a full drive); no archive is left behind.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder is not writable; no archive is left behind.</exception>
    public string Archive(DateTimeOffset now)
    {
        lock (gate)
        {
            if (unreadDefaults is not null)
            {
                throw new InvalidOperationException("The settings file was never read; there are no settings of the user's to archive.");
            }

            string folder = Path.GetDirectoryName(FilePath)!;
            Directory.CreateDirectory(folder);
            string name = ArchivePrefix + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string content = JsonSerializer.Serialize(Current, JsonOptions);

            // Two resets within one second, or in the hour that daylight saving repeats: a number, never the earlier file.
            for (int number = 1; ; number++)
            {
                string path = Path.Combine(folder, number == 1 ? name + ArchiveSuffix : string.Create(CultureInfo.InvariantCulture, $"{name}-{number}{ArchiveSuffix}"));
                if (!File.Exists(path))
                {
                    AtomicFile.WriteAllText(path, content, overwrite: false);
                    return path;
                }
            }
        }
    }

    /// <summary>The archives in a data folder (<see cref="Archive"/>), oldest first by their names.</summary>
    /// <param name="directory">The data folder.</param>
    /// <returns>Their full paths; empty when there are none, or no such folder.</returns>
    /// <exception cref="ArgumentException"><paramref name="directory"/> is null or blank.</exception>
    /// <exception cref="IOException">The folder could not be listed.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder may not be read.</exception>
    public static IReadOnlyList<string> ArchivesIn(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        return Directory.Exists(directory)
            ? [.. Directory.EnumerateFiles(directory, ArchivePrefix + "*" + ArchiveSuffix).Order(StringComparer.OrdinalIgnoreCase)]
            : [];
    }

    /// <summary>
    /// Reads a settings file <b>without any side effects</b> — for other processes (the <c>bclip</c>
    /// command line) that must never quarantine, rewrite or log about the app's own file.
    /// </summary>
    /// <remarks>
    /// Unlike <see cref="Load"/>, a missing, unreadable or corrupt file is not renamed aside: a reader in
    /// another process can race the app's atomic save (the rename window) and must not mistake that for
    /// corruption. Callers treat <see langword="null"/> as "unknown" and fall back to defaults.
    /// </remarks>
    /// <param name="path">Settings file path.</param>
    /// <returns>The normalized settings, the defaults when the file does not exist, or <see langword="null"/> when it could not be read.</returns>
    public static AppSettings? TryReadSnapshot(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        try
        {
            if (!File.Exists(path))
            {
                return new AppSettings().Normalize();
            }

            // FileShare.ReadWrite | Delete: never block the app's save (temp file + replace).
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return (JsonSerializer.Deserialize<AppSettings>(stream, JsonOptions) ?? new AppSettings()).Normalize();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Applies a change, raises <see cref="Changed"/> and persists it. The change applies in any case: when it cannot be
    /// written, <see cref="SaveFailure"/> says why and <see cref="SaveFailed"/> is raised, and it is saved later with the
    /// next change or by <see cref="TrySave"/>.
    /// </summary>
    /// <remarks>
    /// While the user's file was never read (<see cref="HasUnreadFile"/>), the file is tried first, so the change goes onto
    /// the user's own settings as soon as they can be had. While it is still held, the change applies like any other but is
    /// not written, because that would replace settings nobody has seen: it is saved with them later
    /// (<see cref="HasUnsavedChanges"/>).
    /// </remarks>
    /// <param name="mutate">Returns the new settings from the old ones, typically <c>s =&gt; s with { ... }</c>.</param>
    /// <returns>The new normalized snapshot.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="mutate"/> is <see langword="null"/>.</exception>
    public AppSettings Update(Func<AppSettings, AppSettings> mutate)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        AppSettings next;
        Exception? failure;
        lock (gate)
        {
            // No event of its own for the user's settings coming back here: the one below carries them with the change.
            AdoptUnreadFile(out _);
            next = mutate(Current).Normalize();
            if (unreadDefaults is not null)
            {
                next = next with { IsCapturePaused = true };
            }

            Volatile.Write(ref current, next);
            failure = Write(next);
        }

        Announce(next, failure);
        return next;
    }

    /// <summary>
    /// Tells everyone about new settings, and then whether they could not be saved. Outside <see cref="gate"/>, which a
    /// handler that changes a setting in turn would find held by its own thread, in the middle of this change.
    /// </summary>
    /// <param name="settings">The settings now in effect.</param>
    /// <param name="failure">Why they are not on the drive; <see langword="null"/> when they are.</param>
    private void Announce(AppSettings settings, Exception? failure)
    {
        Changed?.Invoke(this, settings);
        if (failure is not null)
        {
            SaveFailed?.Invoke(this, failure);
        }
    }

    /// <summary>
    /// <see cref="Save"/> for settings that already apply: a failure is noted and logged, the first of several only, and
    /// never thrown. The caller holds <see cref="gate"/>.
    /// </summary>
    /// <param name="settings">The snapshot to persist.</param>
    /// <returns>Why it could not be written; <see langword="null"/> when it was, or waits for a file that was never read.</returns>
    private Exception? Write(AppSettings settings)
    {
        bool owed = saveFailure is not null;
        try
        {
            Save(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!owed)
            {
                AppLog.Warn($"The settings could not be saved ({ex.GetType().Name}: {ex.Message}). They apply all the same, and are saved as soon as that works.");
            }

            Volatile.Write(ref saveFailure, ex);
            return ex;
        }

        if (owed)
        {
            AppLog.Info("The settings that could not be saved are saved now.");
        }

        Volatile.Write(ref saveFailure, null);
        return null;
    }

    /// <summary>
    /// The part of <see cref="TryAdoptUnreadFile"/> under <see cref="gate"/>, which the caller holds: reads and merges, and
    /// neither saves nor raises anything.
    /// </summary>
    /// <param name="changed">Whether changes made on the defaults were put onto the user's settings, which must then be saved.</param>
    /// <returns>Whether <see cref="Current"/> became the user's; <see langword="false"/> also when it was already.</returns>
    private bool AdoptUnreadFile(out bool changed)
    {
        changed = false;
        if (unreadDefaults is not { } defaults || !TryRead(out var loaded, out _))
        {
            return false;
        }

        var own = loaded.Normalize();
        changed = HasChangesOnDefaults;
        Volatile.Write(ref current, changed ? SettingsMerge.Apply(defaults, Current, own).Normalize() : own);
        Volatile.Write(ref unreadDefaults, null);
        AppLog.Info($"The settings file could be read again; the user's own settings apply{(changed ? ", with the changes made meanwhile" : string.Empty)}.");
        return true;
    }

    /// <summary>
    /// Reads the file: the defaults for a missing one, and for a corrupt one, which is set aside first.
    /// </summary>
    /// <param name="loaded">The settings as the file has them, not normalized; <see langword="null"/> when it could not be read.</param>
    /// <param name="failure">Why it could not be read; <see langword="null"/> when it was.</param>
    /// <returns><see langword="false"/> when the file is there but cannot be read now; nothing was touched then.</returns>
    private bool TryRead([NotNullWhen(true)] out AppSettings? loaded, [NotNullWhen(false)] out Exception? failure)
    {
        var state = Read(out loaded, out var problem);
        if (state == FileState.Held)
        {
            failure = problem!;
            return false;
        }

        if (state == FileState.Corrupt)
        {
            AppLog.Warn($"Settings file unreadable ({problem!.Message}); using defaults.");
            TryQuarantineCorruptFile();
        }

        // A file of an older format is migrated in memory (AppSettings.Normalize); say so once per start, content-free, so a
        // changed limit can be traced to the update that changed it.
        loaded ??= new AppSettings();
        if (AppSettings.DescribeMigration(loaded) is { } migration)
        {
            AppLog.Info(migration);
        }

        failure = null;
        return true;
    }

    /// <summary>What a look at the settings file found.</summary>
    private enum FileState
    {
        /// <summary>The settings were read.</summary>
        Read,

        /// <summary>There is no file.</summary>
        Missing,

        /// <summary>The file is not settings, and nobody is writing it.</summary>
        Corrupt,

        /// <summary>The file cannot be read now, or is not finished.</summary>
        Held,
    }

    /// <summary>Reads the file and touches nothing.</summary>
    /// <param name="loaded">The settings as the file has them, not normalized; <see langword="null"/> unless they were read.</param>
    /// <param name="failure">Why they were not, for a corrupt and a held file.</param>
    /// <returns>What was found.</returns>
    private FileState Read(out AppSettings? loaded, out Exception? failure)
    {
        loaded = null;
        failure = null;
        bool openForWriting = false;
        try
        {
            string text;
            try
            {
                text = ReadText(FileShare.Read);
            }
            catch (IOException ex) when (HeldFile.IsSharingError(ex))
            {
                // Someone has the file open for writing. Many programs keep such a handle without writing, so what is there
                // may well be whole: read it beside them, and let its content decide (below).
                openForWriting = true;
                text = ReadText(FileShare.ReadWrite | FileShare.Delete);
            }

            loaded = JsonSerializer.Deserialize<AppSettings>(text, JsonOptions) ?? new AppSettings();
            return FileState.Read;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return FileState.Missing;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            // Half a file while its writer is at work is not corrupt, only not finished.
            failure = ex;
            return openForWriting ? FileState.Held : FileState.Corrupt;
        }
        catch (Exception ex) when (HeldFile.IsHeldError(ex))
        {
            failure = ex;
            return FileState.Held;
        }
    }

    /// <summary>Reads the whole file as text: UTF-8, unless a byte order mark says otherwise.</summary>
    /// <param name="share">What other programs may have the file open for meanwhile.</param>
    /// <returns>The text.</returns>
    /// <exception cref="IOException">The file does not exist, is held, or cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This user may not read it.</exception>
    private string ReadText(FileShare share)
    {
        using var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, share);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// Atomically writes <paramref name="settings"/> to <see cref="FilePath"/>, never over a file that was not read: then
    /// nothing is written, and they are saved with the user's own ones later. The caller holds <see cref="gate"/>.
    /// </summary>
    /// <param name="settings">The snapshot to persist.</param>
    /// <exception cref="IOException">The file could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file or the folder is not writable.</exception>
    private void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        if (unreadDefaults is not null && !TrySetUnreadFileAside())
        {
            AppLog.Info("A changed setting applies now and is saved once the settings file can be read.");
            return;
        }

        AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(settings, JsonOptions));
    }

    /// <summary>
    /// Makes room for a save while the user's file was never read. A file another program holds is left alone: its settings
    /// come back when that program lets go. One that this user may not read, or that the drive cannot, is renamed to
    /// <c>settings.json.unread-&lt;timestamp&gt;</c>, or no change would ever be saved again.
    /// </summary>
    /// <returns><see langword="true"/> when the file is out of the way; <see langword="false"/> when the save has to wait.</returns>
    private bool TrySetUnreadFileAside()
    {
        // A file that opens now, a moment after it did not, is the user's settings, and the next look takes them over with
        // this change on top (AdoptUnreadFile): saving here would replace them.
        if (TryRead(out _, out var failure) || failure is JsonException || HeldFile.IsSharingError(failure))
        {
            return false;
        }

        string aside = $"{FilePath}.unread-{DateTime.UtcNow:yyyyMMddHHmmss}";
        try
        {
            File.Move(FilePath, aside, overwrite: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"The settings file can neither be read ({failure.GetType().Name}) nor be set aside ({ex.GetType().Name}).");
            return false;
        }

        Volatile.Write(ref unreadDefaults, null);
        AppLog.Warn($"The settings file cannot be read ({failure.GetType().Name}); it was set aside as '{Path.GetFileName(aside)}', so that changes can be saved.");
        return true;
    }

    /// <summary>Renames a corrupt settings file aside so defaults can be written without losing it.</summary>
    private void TryQuarantineCorruptFile()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                File.Move(FilePath, $"{FilePath}.corrupt-{DateTime.UtcNow:yyyyMMddHHmmss}", overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"Could not move the corrupt settings file aside: {ex.Message}");
        }
    }
}
