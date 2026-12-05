---
parent: use
after: tabs
---
# Text previews

A card shows the first four lines of a text (*Settings › Shortcut › Lines per card* makes it 1 to 40), in a monospace
font so that tables line up. When the text is longer, a thin dotted line under them and a small eye at the card's
corner say so.

- **Peek:** rest the mouse on the card's text. After a moment the whole text appears in the middle of the panel,
  colored the way the viewer shows it, and the wheel scrolls it. Moving the mouse closes it, and so does <kbd>Esc</kbd>. A
  right-click with the mouse still offers *Copy* and *Select all* above the item's own menu. A text over 64,000
  characters shows its start, and says so.
- **Viewer:** click the eye, press <kbd>F3</kbd>, or choose *View* in the item's menu. The screen dims and the text opens in a
  large card over it:
  - **Markdown** is drawn as a document: headings, lists, tables, quotes, links and code blocks, each code block
    colored in its own language. Markdown is also what a text is shown as when no language is recognized. It is
    drawn in the same monospace font as *As copied*, and every line keeps its own spaces, so ASCII tables line up.
  - **Code** is colored, in C#, Java, Kotlin, JavaScript, TypeScript, Python, Ruby, PHP, Go, Rust, C and C++,
    PowerShell, shell scripts, batch files, SQL, CSS, HTML, XML, JSON, YAML, INI and TOML, and diffs. The language is
    recognized by itself; the language button picks another (the recognized one is marked *(detected)*).
  - **XML and JSON** are re-indented, one element or value per line; *As copied* shows them as they were copied.
  - **Wrap** breaks long lines at the window's edge and fits each table to it, a long cell wrapping inside its own
    column (off: lines and tables scroll sideways), **Line numbers** numbers the lines of code, and **A−** / **A+**
    (<kbd>Ctrl</kbd>+<kbd>Minus</kbd>, <kbd>Ctrl</kbd>+<kbd>Plus</kbd>, <kbd>Ctrl</kbd>+<kbd>0</kbd>, or <kbd>Ctrl</kbd> with the wheel) change the text size. All three are remembered.
  - **Megabyte copies** open a page of about 64,000 characters at a time, with ‹ › to turn the pages
    (<kbd>Ctrl</kbd>+<kbd>PageUp</kbd>, <kbd>Ctrl</kbd>+<kbd>PageDown</kbd>); line numbers count on across pages.
  - Select and copy as anywhere. Moving the mouse does not close it: <kbd>Esc</kbd>, its X button, or a click outside the
    text does.
