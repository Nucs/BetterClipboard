namespace BetterClipboard.Windows.Input;

/// <summary>
/// The keys between an accepted panel shortcut and the panel gaining input. A summon has exactly one
/// target and one consumer. A subsequent summon, application switch or timeout discards its keys.
/// </summary>
public sealed class PanelTypeAhead
{
    /// <summary>Use the panel's existing fail-open interval even when the UI never answers the shortcut.</summary>
    internal const int LifetimeMilliseconds = 2000;

    /// <summary>Serializes a single key append against the handoff. No native call runs under this lock.</summary>
    private readonly Lock gate = new();

    /// <summary>Only the first consumer gets the list. Null ends buffering.</summary>
    private List<PanelKey>? keys = [];

    /// <summary>An event already in the old hook chain when the new hook was installed may arrive after the drain.</summary>
    private Action<PanelKey>? forward;

    /// <summary>The foreground window when the shortcut fired.</summary>
    private readonly nint target;

    /// <summary>The hook stops taking keys even when the input thread's timer is late.</summary>
    private readonly long deadline;

    /// <summary>Starts a short handoff for an accepted shortcut.</summary>
    /// <param name="target">Window to which the panel will paste.</param>
    /// <param name="now">Monotonic time in milliseconds.</param>
    internal PanelTypeAhead(nint target, long now)
    {
        this.target = target;
        deadline = now + LifetimeMilliseconds;
    }

    /// <summary>Whether a key may still belong to this summon.</summary>
    /// <param name="foreground">Window in front now.</param>
    /// <param name="now">Monotonic time in milliseconds.</param>
    /// <returns>False once the panel has taken over, the target changed or the wait ended.</returns>
    internal bool Accepts(nint foreground, long now)
    {
        if (foreground != target || now >= deadline)
        {
            Cancel();
            return false;
        }

        return Volatile.Read(ref keys) is not null || Volatile.Read(ref forward) is not null;
    }

    /// <summary>Records one key-down only if the reader has not taken the list.</summary>
    /// <param name="key">Translated with the layout and modifiers in effect at the press.</param>
    /// <returns>True when the keyboard hook must consume this key.</returns>
    internal bool TryAdd(PanelKey key)
    {
        Action<PanelKey>? send;
        lock (gate)
        {
            if (!FocuslessKeyRules.Takes(key.VirtualKey, key.Modifiers, searchIsEmpty: keys?.Count == 0))
            {
                return false;
            }

            if (keys is not null)
            {
                keys.Add(key);
                return true;
            }

            send = forward;
        }

        send?.Invoke(key);
        return send is not null;
    }

    /// <summary>Discards pending input when a summon is abandoned.</summary>
    public void Cancel()
    {
        lock (gate)
        {
            keys = null;
            forward = null;
        }
    }

    /// <summary>Transfers the pending keys once. A different target must never inherit a previous query.</summary>
    /// <param name="window">The original target of the panel being presented.</param>
    /// <param name="now">Monotonic time in milliseconds.</param>
    /// <returns>The ordered key-downs or an empty list.</returns>
    /// <param name="late">Receiver for a press already in flight on the original hook chain.</param>
    public IReadOnlyList<PanelKey> Take(nint window, long now, Action<PanelKey>? late = null)
    {
        lock (gate)
        {
            var result = keys;
            keys = null;
            if (result is null || window != target || now >= deadline)
            {
                return [];
            }

            forward = late;
            return result;
        }
    }
}
