namespace BetterClipboard.Core.Content;

/// <summary>
/// The file names one paste (or drag) of several cards has given away, so that two pictures of it are never called the
/// same: Explorer would stop to ask which of the two may stay, and a chat would show two attachments nobody can tell apart.
/// </summary>
/// <remarks>
/// <para>
/// Names are compared without case, as Windows compares them, and belong to the file that took them first. Only pictures get
/// out of the way of a taken name (<see cref="Claim"/>): files the user copied keep theirs (<see cref="Reserve"/>), and two
/// of those with one name are the user's own choice, for which Explorer's question is the right answer.
/// </para>
/// <para>Safe from several threads: the pictures of a paste are written at the same time.</para>
/// </remarks>
public sealed class PasteFileNames
{
    /// <summary>
    /// Who has which name: the full path of a file that is there, or the empty string for one that is still to be written.
    /// </summary>
    private readonly Dictionary<string, string> owners = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Guards <see cref="owners"/>; held for a lookup only.</summary>
    private readonly Lock gate = new();

    /// <summary>
    /// Notes the names of files that go into the paste as they are, whether or not another file is called the same: the
    /// pictures that come after them take other names.
    /// </summary>
    /// <param name="paths">Paths of files or folders.</param>
    /// <exception cref="ArgumentNullException"><paramref name="paths"/> or one of them is <see langword="null"/>.</exception>
    public void Reserve(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        foreach (string path in paths)
        {
            TryTake(path);
        }
    }

    /// <summary>
    /// Takes the name of a file that exists, for a picture that would go as its own file.
    /// </summary>
    /// <param name="path">The file's path.</param>
    /// <returns>
    /// Whether the file may go under its name: the name was free, or this very file has it already (the picture's card and a
    /// card of its file in one choice). <see langword="false"/> sends the picture as a copy with a name of its own.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.</exception>
    public bool TryTake(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string name = NameOf(path);
        lock (gate)
        {
            return owners.TryAdd(name, path) || string.Equals(owners[name], path, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Takes a name for a picture that is still to be written: the one it would have alone or, when that is taken, the next
    /// free one numbered as Explorer numbers copies (<c>name (2).png</c>).
    /// </summary>
    /// <param name="fileName">The name it would have alone (no folder).</param>
    /// <returns>The name it gets; nobody else of this paste has it.</returns>
    /// <exception cref="ArgumentException"><paramref name="fileName"/> is empty.</exception>
    public string Claim(string fileName)
    {
        ArgumentException.ThrowIfNullOrEmpty(fileName);
        for (int number = 1; ; number++)
        {
            string name = TempImageFiles.Numbered(fileName, number);
            if (TryClaim(name))
            {
                return name;
            }
        }
    }

    /// <summary>
    /// Takes one certain name for a file that is still to be written, if nobody has it: asked by a save that finds its first
    /// name in use by an edited copy and goes on to the next number (<see cref="TempImageFiles.Save"/>).
    /// </summary>
    /// <param name="fileName">The name (no folder).</param>
    /// <returns><see langword="true"/> when it is the asker's now; <see langword="false"/> when another file has it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="fileName"/> is <see langword="null"/>.</exception>
    public bool TryClaim(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        lock (gate)
        {
            return owners.TryAdd(fileName, string.Empty);
        }
    }

    /// <summary>The last part of a path, which is what a folder or a chat shows of it.</summary>
    /// <param name="path">A path of Windows, whatever system this runs on (the tests also run on Linux).</param>
    /// <returns>The file's or the folder's name.</returns>
    private static string NameOf(string path)
    {
        string trimmed = path.TrimEnd('\\', '/');
        return trimmed[(trimmed.LastIndexOfAny(['\\', '/']) + 1)..];
    }
}
