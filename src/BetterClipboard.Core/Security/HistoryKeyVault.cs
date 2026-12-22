using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using BetterClipboard.Core.Diagnostics;
using BetterClipboard.Core.Storage;

namespace BetterClipboard.Core.Security;

/// <summary>
/// The sealed database key could not be recovered (another machine or user, reinstalled Windows, reset
/// password, corrupted key file). The history it protects is unreadable by design.
/// </summary>
public sealed class HistoryKeyUnavailableException : Exception
{
    /// <summary>
    /// Creates the exception.
    /// </summary>
    /// <param name="message">What failed.</param>
    /// <param name="innerException">The underlying cryptographic or I/O error.</param>
    public HistoryKeyUnavailableException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Owns the history's 256-bit database key: generated randomly once, persisted only <b>sealed</b> (via an
/// <see cref="IKeyProtector"/> with the machine binding as entropy) in a small JSON file next to the database.
/// </summary>
/// <remarks>
/// <para>
/// Key hierarchy: <c>MachineGuid + user SID → HKDF → binding</c>; <c>random DEK → DPAPI(user, entropy =
/// binding) → history.key</c>; <c>DEK → SQLite3MC (ChaCha20-Poly1305) → history.db</c>. The DEK is random
/// (not derived) so it can be re-sealed later (e.g. an export password) without re-encrypting the database.
/// </para>
/// <para>
/// Losing the key loses the history: it is the one file that must travel with <c>history.db</c> in any backup, and it
/// only unseals on the originating machine/user. So it is written in one step and flushed to the drive
/// (<see cref="AtomicFile"/>), and a second, equally sealed copy lies beside it (<see cref="CopyFilePath"/>,
/// CLAUDE.md §2.6.1): a key file that vanished, or whose few hundred bytes were damaged, comes back from there instead
/// of taking the whole history with it. The copy gives nobody more than the file itself does.
/// </para>
/// <para>
/// <b>A key file that cannot be opened is not a lost one</b> (CLAUDE.md §2.88): another program holds it, and the
/// history behind it is fine. That failure passes through as it is, so that the caller waits instead of setting the
/// history aside.
/// </para>
/// </remarks>
public sealed class HistoryKeyVault
{
    /// <summary>Database key length in bytes.</summary>
    public const int KeyLength = 32;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly IKeyProtector protector;
    private readonly byte[] binding;

    /// <summary>
    /// Creates a vault over <paramref name="keyFilePath"/>.
    /// </summary>
    /// <param name="keyFilePath">Path of <c>history.key</c>.</param>
    /// <param name="protector">Sealing implementation (DPAPI in production).</param>
    /// <param name="binding">Machine binding from <see cref="MachineBinding.Derive"/> (used as entropy).</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public HistoryKeyVault(string keyFilePath, IKeyProtector protector, byte[] binding)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyFilePath);
        KeyFilePath = keyFilePath;
        this.protector = protector ?? throw new ArgumentNullException(nameof(protector));
        this.binding = binding ?? throw new ArgumentNullException(nameof(binding));
    }

    /// <summary>Path of the sealed key file.</summary>
    public string KeyFilePath { get; }

    /// <summary>Path of the second copy of the sealed key file (see the class remarks).</summary>
    public string CopyFilePath => KeyFilePath + ".copy";

    /// <summary>Whether a sealed key already exists, as the key file or as its copy.</summary>
    public bool Exists => File.Exists(KeyFilePath) || File.Exists(CopyFilePath);

    /// <summary>
    /// Whether the last <see cref="GetOrCreateKey"/> had to take the key from its copy, because the key file was missing or
    /// damaged; the key file was written again then. For the log.
    /// </summary>
    public bool RestoredFromCopy { get; private set; }

    /// <summary>
    /// Returns the database key, creating and sealing a new random one on first use.
    /// </summary>
    /// <returns>The 32-byte key (keep in memory only).</returns>
    /// <exception cref="HistoryKeyUnavailableException">A key exists, but neither the key file nor its copy can be unsealed.</exception>
    /// <exception cref="IOException">The key file is held by another program, or a new one could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">This user may not read the key file, or not write a new one.</exception>
    public byte[] GetOrCreateKey()
    {
        RestoredFromCopy = false;
        if (Exists)
        {
            return LoadKey();
        }

        var key = RandomNumberGenerator.GetBytes(KeyLength);
        var file = new KeyFile(1, protector.Scheme, "sqlite3mc-chacha20", DateTimeOffset.UtcNow, Convert.ToBase64String(protector.Protect(key, binding)));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(KeyFilePath))!);
        string text = JsonSerializer.Serialize(file, JsonOptions);
        AtomicFile.WriteAllText(KeyFilePath, text, overwrite: false);
        KeepCopy(text);
        return key;
    }

    /// <summary>
    /// Reads and unseals the existing key: the key file, and its copy when the key file is missing or damaged. Whichever of
    /// the two was missing or different is written again.
    /// </summary>
    /// <returns>The key.</returns>
    /// <exception cref="HistoryKeyUnavailableException">Neither file holds a key this machine and user can unseal.</exception>
    /// <exception cref="IOException">The key file is held by another program.</exception>
    /// <exception cref="UnauthorizedAccessException">This user may not read the key file.</exception>
    private byte[] LoadKey()
    {
        HistoryKeyUnavailableException failure;
        try
        {
            if (File.Exists(KeyFilePath))
            {
                // A file that is held passes through here as an I/O failure, and the copy is not asked then: it could be
                // older than a key file the user just put back from a backup, and would then fail to open the history.
                string text = File.ReadAllText(KeyFilePath);
                byte[] key = Unseal(text);
                KeepCopy(text);
                return key;
            }

            failure = new HistoryKeyUnavailableException($"The history key file '{KeyFilePath}' is missing.");
        }
        catch (HistoryKeyUnavailableException ex)
        {
            failure = ex;
        }

        if (!TryLoadCopy(out byte[]? copied, out string? copiedText))
        {
            throw failure;
        }

        RestoreKeyFile(copiedText);
        RestoredFromCopy = true;
        return copied;
    }

    /// <summary>Reads and unseals the copy; a copy that cannot be read or unsealed counts as none.</summary>
    /// <param name="key">The key, or <see langword="null"/>.</param>
    /// <param name="text">The copy's content, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the copy holds the key.</returns>
    private bool TryLoadCopy([NotNullWhen(true)] out byte[]? key, [NotNullWhen(true)] out string? text)
    {
        key = null;
        text = null;
        try
        {
            if (!File.Exists(CopyFilePath))
            {
                return false;
            }

            string content = File.ReadAllText(CopyFilePath);
            key = Unseal(content);
            text = content;
            return true;
        }
        catch (Exception ex) when (ex is HistoryKeyUnavailableException or IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"The copy of the history key cannot be used either ({ex.GetType().Name}).");
            return false;
        }
    }

    /// <summary>
    /// Writes the key file again from its copy, keeping a damaged one beside it (<c>history.key.damaged-&lt;time&gt;</c>).
    /// A failure is logged and nothing more: the key is known, and the next start tries again.
    /// </summary>
    /// <param name="text">The copy's content.</param>
    private void RestoreKeyFile(string text)
    {
        try
        {
            if (File.Exists(KeyFilePath))
            {
                File.Move(KeyFilePath, $"{KeyFilePath}.damaged-{DateTime.UtcNow:yyyyMMddHHmmss}", overwrite: true);
            }

            AtomicFile.WriteAllText(KeyFilePath, text, overwrite: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"The history key file could not be written again from its copy ({ex.GetType().Name}); the copy stays, and the next start tries again.");
        }
    }

    /// <summary>
    /// Makes the copy equal to the key file that was just written or unsealed. Never fails: without a copy the history opens
    /// all the same.
    /// </summary>
    /// <param name="text">The key file's content.</param>
    private void KeepCopy(string text)
    {
        try
        {
            if (!File.Exists(CopyFilePath) || File.ReadAllText(CopyFilePath) != text)
            {
                AtomicFile.WriteAllText(CopyFilePath, text);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"The copy of the history key could not be written ({ex.GetType().Name}); the next start tries again.");
        }
    }

    /// <summary>Takes the key out of a key file's content.</summary>
    /// <param name="text">The content of the key file or of its copy.</param>
    /// <returns>The key.</returns>
    /// <exception cref="HistoryKeyUnavailableException">Not a key file, unknown scheme, wrong length or unsealing failed.</exception>
    private byte[] Unseal(string text)
    {
        KeyFile? file;
        try
        {
            file = JsonSerializer.Deserialize<KeyFile>(text);
        }
        catch (JsonException ex)
        {
            throw new HistoryKeyUnavailableException($"The history key file '{KeyFilePath}' is unreadable.", ex);
        }

        if (file is null || file.Version != 1 || file.WrappedKey is null)
        {
            throw new HistoryKeyUnavailableException($"The history key file '{KeyFilePath}' has an unsupported format.");
        }

        if (!string.Equals(file.Protection, protector.Scheme, StringComparison.Ordinal))
        {
            throw new HistoryKeyUnavailableException($"The history key is sealed with '{file.Protection}', expected '{protector.Scheme}'.");
        }

        byte[] key;
        try
        {
            key = protector.Unprotect(Convert.FromBase64String(file.WrappedKey), binding);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            // Expected after Windows reinstall / profile moved to another PC / DPAPI keys lost.
            throw new HistoryKeyUnavailableException("The history key cannot be unsealed on this machine for this user.", ex);
        }

        if (key.Length != KeyLength)
        {
            throw new HistoryKeyUnavailableException("The unsealed history key has an unexpected length.");
        }

        return key;
    }

    /// <summary>On-disk JSON shape of <c>history.key</c>.</summary>
    /// <param name="Version">File format version.</param>
    /// <param name="Protection">Protector scheme (see <see cref="IKeyProtector.Scheme"/>).</param>
    /// <param name="Cipher">Database cipher the key is used with (informational).</param>
    /// <param name="CreatedUtc">When the key was generated.</param>
    /// <param name="WrappedKey">Base64 sealed key.</param>
    private sealed record KeyFile(
        [property: JsonPropertyName("version")] int Version,
        [property: JsonPropertyName("protection")] string Protection,
        [property: JsonPropertyName("cipher")] string Cipher,
        [property: JsonPropertyName("createdUtc")] DateTimeOffset CreatedUtc,
        [property: JsonPropertyName("wrappedKey")] string? WrappedKey);
}
