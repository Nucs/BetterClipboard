---
after: privacy
---
# Uninstall

*Settings › Apps › Installed apps › BetterClipboard › Uninstall*, or:

```powershell
powershell -ExecutionPolicy Bypass -File "$env:LOCALAPPDATA\Programs\BetterClipboard\install.ps1" -Uninstall
```

Files of your own in BetterClipboard's program folder stay there.

Your history stays in `%LOCALAPPDATA%\BetterClipboard` unless you add `-RemoveData`, which also deletes the pictures
*Save to temp and* left in `%TEMP%\BetterClipboard`; the Microsoft Store edition uses that history too, and the
uninstall warns you before `-RemoveData` empties it. Win+V, and every other
Win+ shortcut that BetterClipboard released from Explorer, goes back to Windows (add `-KeepWinVReleased` to keep them
released).

A copy for every user: the same entry in *Installed apps* (it asks for administrator rights), or in PowerShell as
administrator:

```powershell
powershell -ExecutionPolicy Bypass -File "$env:ProgramFiles\BetterClipboard\install.ps1" -Uninstall -AllUsers
```

Each user's history stays in their own profile.

The Microsoft Store edition: *Settings › Apps › Installed apps › BetterClipboard › Uninstall*. Its history stays in
`%LOCALAPPDATA%\BetterClipboard`, like any other kind of install's; delete that folder to remove it. A history in the
edition's own folder (*Settings › Data folder* says which) is removed with it.
