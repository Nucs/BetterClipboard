---
after: use
---
# Taking over Win+V

Explorer owns Win+V. BetterClipboard supports two ways to take it:

- **Release it from Explorer** (what the installer does, or *Settings › Release from Explorer*). Explorer is told not
  to register Win+V (`DisabledHotkeys` = `V`) and BetterClipboard registers it normally, so it also works while an
  elevated (admin) window is focused. Trade-off: while BetterClipboard isn't running, Win+V does nothing.
  Uninstalling gives Win+V back to Windows.
- **Keyboard hook — no system change** (a copy you run without the installer, the Microsoft Store edition, or after
  `-NoTakeOverWinV` if you add Win+V back). While BetterClipboard runs, a low-level keyboard hook intercepts Win+V
  before Explorer sees it. Exit BetterClipboard and Windows' own panel is back instantly.

**Rather keep Win+V for Windows?** Install with `-NoTakeOverWinV` and pick your own shortcuts with `-Hotkey`, or add and
remove them in *Settings › Shortcut*. Any number of shortcuts can open the panel, and each one is taken over the same
way:

- **Win plus a letter or digit that Explorer owns** (Win+E, Win+R, Win+1): Explorer can release it, like Win+V. The
  installer does that for every such shortcut you give it; in the app, *Settings › Release from Explorer* does it. Some
  belong to another part of Windows (Win+C, Copilot, on Windows 11 25H2): the keyboard hook takes those over.
- **Any other shortcut that an app already uses** (Win+Shift+V is PowerToys' Advanced Paste): the keyboard hook
  intercepts exactly that combination while BetterClipboard runs. *Settings › Take over shortcuts owned by Windows*
  switches this off.
- **A free shortcut** (Win+Alt+V, Ctrl+Alt+F9): BetterClipboard registers it.

Explorer can release only an exact Win+letter or Win+digit shortcut: the `V` releases Win+V, but Win+Ctrl+V stays with
Windows.
