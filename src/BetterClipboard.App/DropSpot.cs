using BetterClipboard.Windows.Input;

namespace BetterClipboard.App;

/// <summary>
/// Where the user let cards go that are pasted there because the program takes no drop (CLAUDE.md §2.95): what makes a paste go to the pointer
/// instead of the caret of the window the user came from.
/// </summary>
/// <param name="Place">The place, which decides whether a click comes first.</param>
/// <param name="At">Where in it the click goes, in pixels of the screen: where the cards were, or beside a button there (<see cref="DropPlace.Aim"/>).</param>
/// <param name="Clicked">
/// Called once the spot need not be reached by the mouse any more, whether the click was made or not; on the thread pool. The panel may cover
/// it again from then on.
/// </param>
internal sealed record DropSpot(DropPlace Place, ScreenPoint At, Action Clicked);
