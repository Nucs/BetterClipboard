---
parent: use
after: text-previews
---
# Pictures and their files

A screenshot that ShareX, Snipping Tool or <kbd>Win</kbd>+<kbd>PrtScn</kbd> saved keeps the file it was saved to: its name, folder, format,
size and dates are kept with the picture in your history.

- **Right-click the picture.** The menu names the file, with its format, size and when it last changed. While the file
  is on disk, four items follow: *Copy path*; *Copy image as a file*, to paste it into a folder, a mail or a chat as a
  file, like a file copied in File Explorer; *Open file*; and *Open folder*, File Explorer with the file selected. A
  file that was moved or deleted is named as such, and these four are left out.
- **Any picture, also one you copied from an app:** *Save to temp and ›* has the same four items. BetterClipboard first
  writes the picture as a PNG into a folder of its own in your temporary files (`%TEMP%\BetterClipboard\Images`),
  named after its file when it has one. Saving the same picture again finds that file; a copy you edited since is
  never overwritten.
- **Temporary pictures are deleted when BetterClipboard starts,** once they were not used for 30 days. *Settings ›
  History › Keep temporary pictures for (days)* changes that, and 0 deletes them at every start. They are never deleted
  while BetterClipboard runs, so a picture you just pasted as a file stays there for the app that reads it.
- **In the viewer,** the picture's file is shown above it: its name, format, size and pixel size on one row, its folder
  and dates on the next. Click the name to open the file, or the folder to open it in File Explorer.
- **Screenshots already in your history** find their files once, at the first start of a version that keeps them: each
  gets the file in ShareX's folders or the Screenshots folder that was saved within two minutes of it and holds the
  same pixels.
- **Files on a network drive** are never checked (a share that is gone would make the menu wait), so their items stay.
