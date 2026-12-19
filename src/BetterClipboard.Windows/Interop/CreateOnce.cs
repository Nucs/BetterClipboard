namespace BetterClipboard.Windows.Interop;

/// <summary>
/// Creates the one instance a field holds, also when creating it lets the same thread run other work before the constructor
/// returns. Use it for anything whose constructor starts a <see cref="MessageWindowThread"/> on the UI thread: that
/// constructor waits until the new thread's window exists, and a wait on the UI thread lets Windows dispatch the thread's
/// queued work meanwhile (a second summon of the panel, a second paste), which then finds the field still empty and creates
/// an instance of its own.
/// </summary>
/// <remarks>
/// <para>
/// <b>What went wrong without it</b> (a crash on 2026-12-12, read from its dump: two <c>FocuslessPanelInput</c> threads in one
/// process). Win+V was pressed twice a second apart while the first summon was slow (the panel's memory had been given back).
/// The second summon ran inside the first one's <c>new FocuslessPanelInput(…)</c>, created and engaged its own instance, and
/// the first one's assignment then replaced it in the field. Nothing referred to the replaced instance any more, though its
/// keyboard hook was still installed: a garbage collection took its hook procedure while Windows still called it, and .NET
/// ends the process then ("a callback was made on a garbage collected delegate").
/// </para>
/// <para>
/// <b>The rule.</b> The field gets the first instance stored into it, whoever created it, and every call returns that one. An
/// instance created meanwhile and not stored goes to the caller's <c>discard</c>, which must release it (on the thread pool
/// when its disposal waits for its own thread). The store is one compare-and-swap, so concurrent threads are safe as well.
/// </para>
/// </remarks>
public static class CreateOnce
{
    /// <summary>
    /// Returns the instance <paramref name="field"/> holds, creating and storing one when it holds none; an instance created
    /// while another was stored meanwhile (by a re-entrant or concurrent call) is handed to <paramref name="discard"/>.
    /// </summary>
    /// <typeparam name="T">The instance's type.</typeparam>
    /// <param name="field">The field that holds the one instance.</param>
    /// <param name="create">Creates an instance; it may let the same thread call this method again before it returns.</param>
    /// <param name="discard">Receives an instance that was created but not stored; must release it (never the stored one).</param>
    /// <returns>The instance the field holds now.</returns>
    /// <remarks>
    /// An exception <paramref name="create"/> throws reaches the caller, and the field keeps what it held (an instance stored
    /// by a re-entrant call stays: only the failed creation is lost). So does one <paramref name="discard"/> throws, after the
    /// field got its instance: keep the discard to a hand-over that cannot fail (a <c>Task.Run</c> of the disposal).
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="create"/> or <paramref name="discard"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="create"/> returned <see langword="null"/>.</exception>
    public static T Get<T>(ref T? field, Func<T> create, Action<T> discard)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(create);
        ArgumentNullException.ThrowIfNull(discard);
        if (Volatile.Read(ref field) is { } existing)
        {
            return existing;
        }

        T created = create() ?? throw new InvalidOperationException("The creation returned no instance.");

        // Stored only if the field is still empty: a call that ran inside create() (or on another thread) may have stored its
        // own meanwhile, and the one stored first is the one everybody uses.
        T? stored = Interlocked.CompareExchange(ref field, created, null);
        if (stored is null)
        {
            return created;
        }

        discard(created);
        return stored;
    }
}
