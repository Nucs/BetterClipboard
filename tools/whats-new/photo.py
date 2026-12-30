#!/usr/bin/env python3
"""Takes the photos of the What's new window's pictures inside a disposable Windows desktop (CLAUDE.md §2.96, docs/whats-new.md).

  photo.py take VERSION [PHOTO …]          takes the photos of photos.json for a version, all or only those named
  photo.py start BUILD [Name=JSON …]       exits what runs, writes the settings, starts C:/apps/BUILD and waits for its panel
  … --language ru                          with any of these: BetterClipboard and the chat page speak that language, and the photos go
                                           into a folder of its name. Windows and File Explorer go on speaking the desktop's own.
  photo.py do step step …                  plays steps (below)
  photo.py fresh [empty]                   a new demo history (C:/apps/seed/seed-demo.exe), or none
  photo.py stop | tidy | windows | log [lines]

Never on a PC that somebody uses: it types, clicks, minimizes what is open and moves BetterClipboard's data folder aside. It starts
nothing without C:/ProgramData/claude-desktop, the folder of the test desktops' agent. Needs Pillow and comtypes: the agent's own Python
has them (C:/ProgramData/claude-desktop/venv/Scripts/python.exe).

Steps (places are DIPs from the visible corner of the window that is the target):
  target:panel | target:settings | target:TITLE    the window the next steps are about: BetterClipboard's own, or a title that contains TITLE
  key:ctrl+t   text:WORDS   wait:MS   click:X,Y   ctrlclick:X,Y   move:X,Y   wheel:DELTA@X,Y[*TIMES]   place:X,Y,W,H
  clickon:WORDS     a control of BetterClipboard by its English words, wherever they stand in the photos' language; its place goes into
                    places.json beside the photos, for the clip whose pointer clicks it too
  bring:WORDS@Y     scrolls its page until the control of that name begins Y below the target's upper edge, however long the words above are
  press:X,Y  (button down)   glide:X,Y (moves with the button down)   screenmove:X,Y   screenglide:X,Y (DIPs of the screen)   release
  open  (Win+V, then waits for the panel)   settings  (a start by hand)   stop   crash  (ends the app as a crash does)   front   close
  tidy  (minimizes every other program's window; every recipe begins with it)   chat  (the chat page beside this file)
  explore:FOLDER[:FILE]  (a new folder in Documents or, as Work/Offers, in one there, with a file in it, in Explorer's details view)   copy:WORDS
  grab:NAME[,X,Y,W,H]       the target, or a part of it, into Z:/photos/NAME.png (WHATS_NEW_PHOTOS: another folder) at the screen's own resolution
  screen:NAME[,X,Y,W,H]     the same of the whole screen
  where                     prints the target's place
In copy:, explore:, clickon: and bring: an underscore stands for a space.
"""
import ctypes
import ctypes.wintypes as w
import functools
import json
import os
import pathlib
import subprocess
import sys
import time
import winreg

import comtypes
import comtypes.client
from PIL import ImageGrab

user = ctypes.WinDLL("user32", use_last_error=True)
dwm = ctypes.WinDLL("dwmapi")
kernel = ctypes.WinDLL("kernel32", use_last_error=True)
kernel.OpenProcess.restype = ctypes.c_void_p
# Per monitor, version 2: every place below is a real pixel of the screen, whatever its scaling.
user.SetProcessDpiAwarenessContext(ctypes.c_void_p(-4))

DATA = pathlib.Path(os.environ["LOCALAPPDATA"]) / "BetterClipboard"
SETTINGS = DATA / "settings.json"
OUT = pathlib.Path(os.environ.get("WHATS_NEW_PHOTOS", "Z:/photos"))
HERE = pathlib.Path(__file__).resolve().parent

CHAT = {"en": "Team chat", "zh-Hans": "团队聊天", "ru": "Чат команды", "es": "Chat del equipo", "he": "צ'אט הצוות"}
"""The chat page's title in each language (chat.html has the same ones): what its window is found by."""

CATALOGS = {"zh-Hans": "Chinese (Simplified)", "ru": "Russian", "es": "Spanish", "he": "Hebrew"}
"""What each language's catalog calls itself in English: how it is found inside a build (see catalog)."""

UNSEEN = dict.fromkeys([0x200E, 0x200F, *range(0x202A, 0x202F), *range(0x2066, 0x206A)])
"""Unicode's marks for the reading direction, for str.translate: BetterClipboard puts them around its Hebrew words, nobody sees them."""

language = "en"
"""The interface language of the photos; main sets it from --language."""

AGENT = pathlib.Path("C:/ProgramData/claude-desktop")
"""Only a test desktop has this folder: without it the script ends before it touches anything."""

KEYS = {"left": 0x25, "up": 0x26, "right": 0x27, "down": 0x28, "pgup": 0x21, "pgdn": 0x22, "end": 0x23, "home": 0x24, "esc": 0x1B, "tab": 0x09,
        "space": 0x20, "enter": 0x0D, "shift": 0x10, "ctrl": 0x11, "alt": 0x12, "win": 0x5B, "f2": 0x71, "f3": 0x72, "f4": 0x73, "del": 0x2E, "back": 0x08}
"""The names key: understands beside letters and digits, and their virtual keys."""

EXTENDED = {0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x5B, 0x2E}
"""The keys that need Windows' "extended" mark: without it they are the number pad's, and Del would write a dot."""

SHELL = {"Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd"}
"""The window classes of the desk and the taskbar, which stay where they are when the desk is tidied."""

CLIENT_AREA_ANIMATION = 0x1043
"""SPI_SETCLIENTAREAANIMATION: Settings › Accessibility › Visual effects › Animation effects."""

MINIMIZE_BOX = 0x00020000
"""WS_MINIMIZEBOX: a window somebody opened has it, BetterClipboard's panel does not."""


class Mouse(ctypes.Structure):
    """Windows' MOUSEINPUT: a move, a button or the wheel."""

    _fields_ = [("dx", w.LONG), ("dy", w.LONG), ("data", w.DWORD), ("flags", w.DWORD), ("time", w.DWORD), ("extra", ctypes.c_void_p)]


class Key(ctypes.Structure):
    """Windows' KEYBDINPUT: one key going down or up, or one letter."""

    _fields_ = [("vk", w.WORD), ("scan", w.WORD), ("flags", w.DWORD), ("time", w.DWORD), ("extra", ctypes.c_void_p)]


class Union(ctypes.Union):
    """The part of an input event that depends on its type; it has the size of the larger one, as Windows checks."""

    _fields_ = [("mouse", Mouse), ("key", Key)]


class Input(ctypes.Structure):
    """Windows' INPUT: type 0 is the mouse, type 1 the keyboard."""

    _fields_ = [("type", w.DWORD), ("u", Union)]


def send(entry):
    """Sends one input event to whatever has the keyboard or lies under the pointer.

    Args:
        entry: The event.
    """
    user.SendInput(1, ctypes.byref(entry), ctypes.sizeof(Input))


def key(name, up):
    """Presses or releases a key.

    Args:
        name: One of KEYS, or a letter or digit.
        up: True releases it. A key left down stays down for every program, so each press needs its release.
    """
    code = KEYS.get(name) or ord(name.upper())
    entry = Input(type=1)
    entry.u.key = Key(code, user.MapVirtualKeyW(code, 0), (1 if code in EXTENDED else 0) | (2 if up else 0), 0, None)
    send(entry)


def chord(names):
    """Presses keys together and releases them in the opposite order.

    Args:
        names: The keys, joined by "+": ctrl+shift+enter.
    """
    parts = names.split("+")
    for part in parts:
        key(part, False)
        time.sleep(0.02)
    for part in reversed(parts):
        key(part, True)
        time.sleep(0.02)


def type_text(text):
    """Types letters as Unicode input, whatever the keyboard layout.

    Args:
        text: The letters. A space is better pressed as a key: some boxes take it as a command.
    """
    for letter in text:
        for up in (False, True):
            entry = Input(type=1)
            entry.u.key = Key(0, ord(letter), 4 | (2 if up else 0), 0, None)
            send(entry)
        time.sleep(0.03)


def mouse(flags, data=0):
    """A button or the wheel, where the pointer is.

    Args:
        flags: MOUSEEVENTF_…: 2 and 4 are the left button down and up, 0x800 the wheel.
        data: How far the wheel turns; 120 is one notch away from the hand.
    """
    entry = Input(type=0)
    entry.u.mouse = Mouse(0, 0, data & 0xFFFFFFFF, flags, 0, None)
    send(entry)


def point(x, y):
    """Moves the pointer as a mouse does. SetCursorPos alone tells WinUI nothing: a card under it would not know of the mouse.

    Args:
        x: The place on the screen, in pixels.
        y: The same.
    """
    left, top, width, height = (user.GetSystemMetrics(i) for i in (76, 77, 78, 79))
    entry = Input(type=0)
    entry.u.mouse = Mouse(round((x - left) * 65535 / (width - 1)), round((y - top) * 65535 / (height - 1)), 0, 0xC001, 0, None)
    send(entry)


def windows():
    """Every visible top-level window, the one in front first.

    Returns:
        A list of handle, class, title, visible frame (left, top, right, bottom, without the invisible border) and what hides it: 0 for a
        window on screen, another number for one that Windows keeps drawn and unseen, as BetterClipboard's panel between two uses.
    """
    found = []

    @ctypes.WINFUNCTYPE(w.BOOL, w.HWND, w.LPARAM)
    def each(hwnd, _):
        """Adds one window; True asks EnumWindows for the next."""
        if not user.IsWindowVisible(hwnd):
            return True
        name, title, rect, cloaked = ctypes.create_unicode_buffer(120), ctypes.create_unicode_buffer(300), w.RECT(), w.DWORD()
        user.GetClassNameW(hwnd, name, 120)
        user.GetWindowTextW(hwnd, title, 300)
        dwm.DwmGetWindowAttribute(w.HWND(hwnd), 9, ctypes.byref(rect), ctypes.sizeof(rect))
        dwm.DwmGetWindowAttribute(w.HWND(hwnd), 14, ctypes.byref(cloaked), 4)
        found.append((hwnd, name.value, title.value, (rect.left, rect.top, rect.right, rect.bottom), cloaked.value))
        return True

    user.EnumWindows(each, 0)
    return found


def find(what):
    """The window a target names.

    Args:
        what: "panel", "settings", "chat" for the chat page in whatever language, or a part of the title of another program's window,
            upper or lower case.
    Returns:
        Its handle and its visible frame, or None when there is none on screen. A minimized window counts: see bring_back.
    """
    what = CHAT[language] if what == "chat" else what
    for hwnd, name, title, rect, cloaked in windows():
        if cloaked or rect[2] - rect[0] < 100:
            continue
        # The panel and Settings (and every other window of the app) are titled alike; only the panel cannot be minimized.
        ours = name == "WinUIDesktopWin32WindowClass" and title == "BetterClipboard"
        has_bar = bool(user.GetWindowLongW(w.HWND(hwnd), -16) & MINIMIZE_BOX)
        if ours:
            if what == ("settings" if has_bar else "panel"):
                return hwnd, rect
        elif what.lower() in title.lower():
            return hwnd, rect
    return None


@functools.cache
def catalog(folder):
    """A build's words in the photos' language.

    Read out of the build and not from the repository: words change from version to version, and the recipes of an older version run its own
    build. Its catalogs lie in BetterClipboard.Core.dll as they are, each with its length in the four bytes before it.

    Args:
        folder: The build's folder.
    Returns:
        The words by the English ones.
    Raises:
        SystemExit: When the build has no catalog of that language.
    """
    data = (folder / "BetterClipboard.Core.dll").read_bytes()
    at = data.find(f'"englishName": "{CATALOGS[language]}"'.encode())
    if at < 0:
        raise SystemExit(f"{folder} does not speak {CATALOGS[language]}.")
    begins = data.rfind(b"{", 0, data.rfind(b'"$language"', 0, at))
    return json.loads(data[begins:begins + int.from_bytes(data[begins - 4:begins], "little")])


@functools.cache
def automation():
    """Windows' UI Automation, which knows a window's controls by their words and places.

    Made at its first use: comtypes writes the code for its types then, which takes a moment, and most recipes do without.

    Returns:
        The IUIAutomation object, and the module with its types and constants.
    """
    comtypes.client.GetModule("UIAutomationCore.dll")
    from comtypes.gen import UIAutomationClient as types
    return comtypes.CoCreateInstance(types.CUIAutomation._reg_clsid_, interface=types.IUIAutomation, clsctx=comtypes.CLSCTX_INPROC_SERVER), types


def own_windows():
    """BetterClipboard's windows on screen, dialogs and tips among them: those are windows of their own beside the panel's.

    Returns:
        A list of handle and the folder of the build it belongs to, the one in front first.
    """
    found = []
    for hwnd, _, _, rect, cloaked in windows():
        if cloaked or rect[2] - rect[0] < 20:
            continue
        number, path, size = w.DWORD(), ctypes.create_unicode_buffer(500), w.DWORD(500)
        user.GetWindowThreadProcessId(w.HWND(hwnd), ctypes.byref(number))
        process = ctypes.c_void_p(kernel.OpenProcess(0x1000, False, number.value))
        known = kernel.QueryFullProcessImageNameW(process, 0, path, ctypes.byref(size))
        kernel.CloseHandle(process)
        if known and pathlib.Path(path.value).name == "BetterClipboard.exe":
            found.append((hwnd, pathlib.Path(path.value).parent))
    return found


def control(text, seen=True):
    """A control of BetterClipboard by its words.

    Args:
        text: Its English words in the build that runs, whatever language that speaks.
        seen: Whether only a control on screen counts. A page knows the others too, but not their places.
    Returns:
        The control as UI Automation has it, the outermost first: a button and not the words on it. None when there is no such control.
    Raises:
        SystemExit: When the build has no such words in the photos' language: they changed, or are put together from others.
    """
    ui, types = automation()
    wish = ui.CreateCacheRequest()
    wish.AddProperty(types.UIA_NamePropertyId)
    wish.AddProperty(types.UIA_IsOffscreenPropertyId)
    for hwnd, folder in own_windows():
        name = text if language == "en" else catalog(folder).get(text)
        if name is None:
            raise SystemExit(f'"{text}" has no words of its own in {CATALOGS[language]} in {folder}.')
        try:
            inside = ui.ElementFromHandle(ctypes.c_void_p(hwnd)).FindAllBuildCache(types.TreeScope_Descendants, ui.CreateTrueCondition(), wish)
        except comtypes.COMError:
            # A dialog that closes between the list of the windows and this question.
            continue
        for i in range(inside.Length):
            one = inside.GetElement(i)
            # The marks around Hebrew words make its names other ones than the catalog's.
            if (one.CachedName or "").translate(UNSEEN) == name.translate(UNSEEN) and not (seen and one.CachedIsOffscreen):
                return one
    return None


def bring(text, goal):
    """Scrolls the page a control stands on until the control begins at a height of the screen.

    The wheel stops a page where the words above leave it, elsewhere in every language. UI Automation moves it to any place, and WinUI
    draws it on whole pixels there: the photo is as sharp as after the wheel, and in the same row in every language.

    Args:
        text: The control's English words.
        goal: Where its upper edge shall be, in pixels of the screen.
    Raises:
        SystemExit: When there is no such control, nothing around it scrolls, or its page ends before it gets there.
    """
    ui, types = automation()
    one = wait_until(lambda: control(text, False), 15, f'a control "{text}"')
    page, scroll = ui.RawViewWalker.GetParentElement(one), None
    while page:
        pattern = page.GetCurrentPattern(types.UIA_ScrollPatternId)
        scroll = pattern.QueryInterface(types.IUIAutomationScrollPattern) if pattern else None
        if scroll and scroll.CurrentVerticallyScrollable:
            break
        page = ui.RawViewWalker.GetParentElement(page)
    if not page:
        raise SystemExit(f'Nothing around "{text}" scrolls.')

    def top():
        """Where the control begins now, or None while it is out of sight: UI Automation gives such a one no place."""
        rect = one.CurrentBoundingRectangle
        return None if one.CurrentIsOffscreen or rect.bottom <= rect.top else rect.top

    def go(percent):
        """Scrolls to a part of the way down, lets the page come to rest there, and gives back where the control is then."""
        scroll.SetScrollPercent(-1, min(100, max(0, percent)))
        time.sleep(0.4)
        return top()

    # Looked for from the top of the page, most of a view at a time, unless it is in sight already.
    place = top() or go(0)
    while place is None and scroll.CurrentVerticalScrollPercent < 99.99:
        share = scroll.CurrentVerticalViewSize
        place = go(scroll.CurrentVerticalScrollPercent + 80 * share / (100 - share))

    # How many pixels one percent is gets measured, by small moves first: the page's height, as UI Automation has it, leaves out the
    # cards that were not drawn yet, and a control cut off by the view's edge says less than it moved.
    step, pace = 0.2, None
    for _ in range(20):
        if place is None:
            raise SystemExit(f'"{text}" is out of sight.')
        if place == goal:
            # Between two pixels WinUI draws the page at the further one, and UI Automation names the nearer: some languages came out one row
            # off, and with it every pixel of a picture on the page. Half a pixel back both mean this row, wherever between the two it was.
            if pace:
                go(scroll.CurrentVerticalScrollPercent - 0.5 / pace)
            return
        before = scroll.CurrentVerticalScrollPercent
        now = go(before + ((place - goal) / pace if pace else step if place > goal else -step))
        gone, moved = scroll.CurrentVerticalScrollPercent - before, place - (now or place)
        if gone and moved / gone > 0 and (pace is None or abs(moved) > 30):
            pace = moved / gone
        elif pace is None:
            step *= 2
        place = now
    raise SystemExit(f'"{text}" stands at {place} and not at {goal}: its page ends there.')


def wait_until(ask, seconds, what):
    """Asks until there is an answer: a recipe never goes on with a window that is not there yet.

    Args:
        ask: Called again and again; anything but None, False, 0 and the empty list is an answer.
        seconds: How long to go on asking.
        what: What is waited for, for the message.
    Returns:
        The answer.
    Raises:
        SystemExit: When there was none in time.
    """
    until = time.time() + seconds
    while time.time() < until:
        answer = ask()
        if answer:
            return answer
        time.sleep(0.05)
    raise SystemExit(f"Not there after {seconds} s: {what}")


def running():
    """Whether BetterClipboard runs, whichever build.

    Returns:
        True while one of its processes is there, its crash watcher included.
    """
    return b"BetterClipboard.exe" in subprocess.run(["tasklist", "/fi", "imagename eq BetterClipboard.exe", "/nh"], capture_output=True).stdout


def tidy():
    """Minimizes every window that is not BetterClipboard's: a photo shows the desk and what its recipe opens, nothing else.

    Nothing is closed. The agent's own browser is among them, and an unsaved document would answer with a question in the picture.
    """
    for hwnd, name, title, _, cloaked in windows():
        handle = w.HWND(hwnd)
        if cloaked or name in SHELL or title == "BetterClipboard" or user.IsIconic(handle):
            continue
        if user.GetWindowLongW(handle, -16) & MINIMIZE_BOX:
            user.ShowWindowAsync(handle, 6)
    time.sleep(0.6)


def still():
    """Switches Windows' animations off in this desktop: a photo taken in the middle of one would be another one each time."""
    user.SystemParametersInfoW(CLIENT_AREA_ANIMATION, 0, None, 3)


def bring_back(hwnd):
    """Restores a window that was tidied away: placing it or giving it the keyboard does nothing for a minimized one.

    Args:
        hwnd: The window's handle.
    """
    if user.IsIconic(w.HWND(hwnd)):
        user.ShowWindow(w.HWND(hwnd), 9)
        time.sleep(0.4)


def to_front(hwnd):
    """Restores a window and gives it the keyboard.

    Args:
        hwnd: The window's handle.
    """
    bring_back(hwnd)
    # Windows lets only the program with the last input choose the window in front. A key nobody uses makes this one that program.
    user.keybd_event(0xE8, 0, 0, 0)
    user.SetForegroundWindow(w.HWND(hwnd))
    user.keybd_event(0xE8, 0, 2, 0)


def fresh(empty):
    """Puts BetterClipboard's data aside and loads the demo history anew.

    Args:
        empty: Whether to leave it at no history at all.
    Raises:
        subprocess.CalledProcessError: When the demo data could not be loaded; its own message says why.
    """
    stop()
    # The seeder writes these too and refuses a machine that has them.
    home, shell = pathlib.Path.home(), pathlib.Path(os.environ["APPDATA"]) / "Microsoft/Windows/PowerShell/PSReadLine"
    for path in (DATA, *(() if empty else (home / ".claude", home / ".codex", shell))):
        if path.exists():
            path.rename(path.with_name(f"{path.name}.used-{int(time.time())}"))
    DATA.mkdir(parents=True)
    if not empty:
        subprocess.run(["C:/apps/seed/seed-demo.exe", "--data", str(HERE / "demo-data.zip"), "--data-dir", str(DATA), "--confirm-disposable-machine"], check=True)


def crash():
    """Ends BetterClipboard with a crash's exit code; its watcher starts it again."""
    rows = json.loads(subprocess.run(["powershell", "-NoProfile", "-Command",
        "@(Get-CimInstance Win32_Process -Filter \"Name='BetterClipboard.exe'\" | Select-Object ProcessId,CommandLine) | ConvertTo-Json"],
        capture_output=True, text=True).stdout)
    for row in rows if isinstance(rows, list) else [rows]:
        # The watcher itself must live: it is what brings the app back.
        if "--watch-crashes" not in (row["CommandLine"] or ""):
            kernel.TerminateProcess(ctypes.c_void_p(kernel.OpenProcess(1, False, row["ProcessId"])), ctypes.c_uint(0xC0000005))


def program(arguments, folder=None):
    """Starts a program that goes on by itself, without its output: a pipe held open would keep the caller waiting for its end.

    Args:
        arguments: The program and its arguments.
        folder: Its working folder; None for this one.
    """
    subprocess.Popen(arguments, cwd=folder, creationflags=0x208, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)


def explore(value):
    """Opens a new folder below Documents in File Explorer, as a list with details.

    New each time, and in that view each time: Explorer shows a folder that held pictures once as large icons, and a recipe's second run
    would photograph the first one's files.

    Args:
        value: FOLDER or FOLDER:FILE, underscores for spaces. A folder inside another one (Work/Offers) hides the desktop's own user
            name: the address bar shows the last three folders.
    Raises:
        SystemExit: When the window does not come, or an older one of that name does not go.
    """
    place, _, file = value.replace("_", " ").partition(":")
    folder = pathlib.Path.home() / "Documents" / place
    name = folder.name
    # A window of an interrupted run would be found instead of the new one, and keeps its folder from being renamed.
    if find(name):
        user.PostMessageW(w.HWND(find(name)[0]), 0x0010, 0, 0)
        wait_until(lambda: not find(name), 10, f"the end of the window {name}")
    # Its side pane lists the folders opened most, other ones at every run; a window opened from now on leaves them out.
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER, r"Software\Microsoft\Windows\CurrentVersion\Explorer") as key:
        winreg.SetValueEx(key, "ShowFrequent", 0, winreg.REG_DWORD, 0)
    if folder.exists():
        folder.rename(folder.with_name(f"{name}.used-{int(time.time())}"))
    folder.mkdir(parents=True)
    if file:
        (folder / file).write_text("Offer\n")
    program(["explorer.exe", str(folder)])
    wait_until(lambda: find(name), 15, name)
    # 4 is FVM_DETAILS. The scripting object of Explorer's windows is the one way to it that needs no menu and no language.
    subprocess.run(["powershell", "-NoProfile", "-Command",
        f"foreach ($one in (New-Object -ComObject Shell.Application).Windows()) {{ if ($one.LocationName -eq '{name}') {{ $one.Document.CurrentViewMode = 4 }} }}"],
        capture_output=True)
    time.sleep(1)


def chat():
    """Opens the chat page beside this file, in the photos' language.

    New each time: the window of an earlier run still has the pictures that were pasted into it.

    Raises:
        SystemExit: When the page does not come, or an older one does not go.
    """
    if find("chat"):
        user.PostMessageW(w.HWND(find("chat")[0]), 0x0010, 0, 0)
        wait_until(lambda: not find("chat"), 10, "the end of the chat before")
    program(["C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe", "--user-data-dir=C:/qa/edge", "--no-first-run", "--no-default-browser-check",
             f"--app={(HERE / 'chat.html').as_uri()}#{language}"])
    wait_until(lambda: find("chat"), 30, "the chat")
    time.sleep(2)


def copy(words):
    """Copies words as a user does, in Notepad, so that the card names a program.

    Args:
        words: The words, underscores for spaces.
    Raises:
        SystemExit: When Notepad does not come.
    """
    if not find("Notepad"):
        program(["notepad.exe"])
        wait_until(lambda: find("Notepad"), 20, "Notepad")
        time.sleep(2)
        # Its first start explains itself in a bubble that takes the keys.
        chord("esc")
    to_front(find("Notepad")[0])
    time.sleep(0.4)
    chord("ctrl+a")
    parts = words.replace("_", " ").split(" ")
    for i, part in enumerate(parts):
        type_text(part)
        if i < len(parts) - 1:
            chord("space")
        time.sleep(0.1)
    chord("ctrl+a")
    chord("ctrl+c")


def stop():
    """Exits BetterClipboard, by its own --exit first: that one keeps the last copies."""
    for exe in pathlib.Path("C:/apps").glob("*/BetterClipboard.exe"):
        if running():
            subprocess.run([str(exe), "--exit"], timeout=30)
            for _ in range(100):
                if not running():
                    break
                time.sleep(0.1)
    if running():
        subprocess.run(["taskkill", "/f", "/im", "BetterClipboard.exe"], capture_output=True)


def newest_log():
    """The log file the app writes now.

    Returns:
        Its path.
    Raises:
        ValueError: When there is none yet.
    """
    return max((DATA / "logs").glob("betterclipboard-*.log"), key=lambda f: f.stat().st_mtime)


def start(build, overrides):
    """Starts a build with settings of its own and waits for its panel.

    Args:
        build: The folder below C:/apps.
        overrides: Settings by their name in settings.json, on top of the ones every photo is taken with.
    Raises:
        SystemExit: When the panel is not ready within a minute.
    """
    stop()
    now = json.loads(SETTINGS.read_text(encoding="utf-8")) if SETTINGS.exists() else {}
    # Whatever an earlier recipe changed goes back, and nothing comes up by itself: no question, no tip, no window with news.
    values = {"InterfaceLanguage": language, "LanguageChosen": True, "Theme": "Dark", "CheckForUpdates": False, "ErrorReports": "off", "WhatsNewSeen": "999.0.0",
              "FlyoutWidth": 432, "FlyoutHeight": 780, "HiddenTabs": ["ShareX", "Run", "Everything", "PowerShell", "Cmd", "ClaudeCode", "Codex", "NotepadPlusPlus"], "PeekPicturesOnHover": False, "Placement": "NearCursor", "CenterOnMainScreen": False,
              "HiddenCardParts": [], "CardPartsBelow": [], "CardPartsOnHover": [], "CardWordOrder": [], "CardLineAbove": "Left", "CardLineBelow": "Left",
              "CardTitlePlace": "Start", "SearchBoxPlace": "InHeader", "ShowBottomBar": True, "LastTab": "All", "KeepPanelOpen": False, "SearchFuzzy": False,
              "ShowGroupsPane": False, "KeepOpenTipDismissed": True, "RatingPromptDone": True, "BackgroundTransparency": 0,
              "TextFont": None, "TextFontsByPlace": {}, "TextViewerTextSize": 1}
    now.update(values)
    now.update(overrides)
    SETTINGS.write_text(json.dumps(now, indent=2), encoding="utf-8")
    logs = newest_log() if (DATA / "logs").exists() and list((DATA / "logs").glob("betterclipboard-*.log")) else None
    size = logs.stat().st_size if logs else 0
    folder = pathlib.Path("C:/apps") / build
    program([str(folder / "BetterClipboard.exe"), "--background"], str(folder))

    def ready():
        """Whether the new start's panel is prepared: only what the log says since this start counts."""
        try:
            log = newest_log()
        except ValueError:
            return False
        with open(log, "rb") as text:
            text.seek(size if logs and log == logs else 0)
            return b"Panel prepared" in text.read()

    wait_until(ready, 60, "the panel")
    time.sleep(1)
    print("started", build, flush=True)


def photo_folder():
    """The folder of the photos: the languages have one each inside the English one's, or they would write over each other.

    Returns:
        The folder, made if it was not there.
    """
    place = OUT if language == "en" else OUT / language
    place.mkdir(parents=True, exist_ok=True)
    return place


def note(words, edges, frame):
    """Writes down where a control stood when a recipe clicked it: the pointer of a clip clicks there too, and what the words' length moves
    it has to follow (make_pictures.py, CLICKS).

    Args:
        words: The control's English words, its name in places.json. A later click on the same words counts instead.
        edges: Its left, top, right and bottom, in pixels of the screen.
        frame: The frame of the window the steps are about: a photo of that window alone counts from its corner.
    """
    file = photo_folder() / "places.json"
    places = json.loads(file.read_text(encoding="utf-8")) if file.exists() else {}
    places[words] = {"screen": edges, "window": [edge - frame[i % 2] for i, edge in enumerate(edges)]}
    file.write_text(json.dumps(places, indent=1), encoding="utf-8")


def grab(name, frame, scale):
    """Saves a part of the screen as it is now, with everything that lies over it.

    Args:
        name: NAME for the whole frame, or NAME,X,Y,W,H for a part of it, in DIPs from its corner.
        frame: Left, top, right and bottom on the screen, in pixels.
        scale: Pixels per DIP.
    """
    parts = name.split(",")
    left, top, right, bottom = frame
    if len(parts) == 5:
        x, y, width, height = (float(p) * scale for p in parts[1:])
        left, top, right, bottom = left + round(x), top + round(y), left + round(x + width), top + round(y + height)
    picture = ImageGrab.grab((left, top, right, bottom), all_screens=True).convert("RGB")
    picture.save(photo_folder() / f"{parts[0]}.png")
    print("saved", parts[0], picture.size, flush=True)


def do(steps, build=None):
    """Plays the steps.

    Args:
        steps: The steps, as this file's head lists them.
        build: The build that runs, for the step "settings"; None when nothing needs it.
    Raises:
        SystemExit: On a step it does not know, and when a window a step is about is not there.
    """
    target = "panel"
    monitor = user.MonitorFromPoint(w.POINT(100, 100), 1)
    x, y = w.UINT(), w.UINT()
    ctypes.WinDLL("shcore").GetDpiForMonitor(w.HMONITOR(monitor), 0, ctypes.byref(x), ctypes.byref(y))
    scale = x.value / 96

    def frame():
        """The target's visible frame, waited for."""
        return wait_until(lambda: find(target), 15, target)[1]

    def at(value, whole_screen=False):
        """A place "X,Y" in pixels, counted from the target's corner or from the screen's."""
        px, py = (float(part) * scale for part in value.split(","))
        left, top = (0, 0) if whole_screen else frame()[:2]
        return round(left + px), round(top + py)

    def move(place):
        """Moves the pointer so that every program hears of it: a move to where it already is says nothing."""
        point(place[0] - 3, place[1])
        time.sleep(0.03)
        point(*place)
        time.sleep(0.05)

    def glide(place):
        """Moves the pointer there in small steps, as a hand does: a drag needs them."""
        now = w.POINT()
        user.GetCursorPos(ctypes.byref(now))
        for i in range(1, 26):
            point(round(now.x + (place[0] - now.x) * i / 25), round(now.y + (place[1] - now.y) * i / 25))
            time.sleep(0.02)

    for step in steps:
        what, _, value = step.partition(":")
        if what == "target":
            target = value
        elif what == "key":
            chord(value)
        elif what == "text":
            type_text(value)
        elif what == "wait":
            time.sleep(int(value) / 1000)
        elif what == "bring":
            words, _, height = value.rpartition("@")
            bring(words.replace("_", " "), frame()[1] + round(float(height) * scale))
        elif what in ("click", "ctrlclick", "clickon"):
            if what == "clickon":
                words = value.replace("_", " ")
                rect = wait_until(lambda: control(words), 15, f'a control "{words}"').CurrentBoundingRectangle
                note(words, [rect.left, rect.top, rect.right, rect.bottom], frame())
                move(((rect.left + rect.right) // 2, (rect.top + rect.bottom) // 2))
            else:
                move(at(value))
            if what == "ctrlclick":
                key("ctrl", False)
                time.sleep(0.05)
            mouse(0x0002)
            time.sleep(0.05)
            mouse(0x0004)
            time.sleep(0.05)
            if what == "ctrlclick":
                key("ctrl", True)
        elif what == "move":
            move(at(value))
        elif what == "screenmove":
            move(at(value, True))
        elif what == "press":
            move(at(value))
            mouse(0x0002)
            time.sleep(0.2)
        elif what == "glide":
            glide(at(value))
        elif what == "screenglide":
            glide(at(value, True))
        elif what == "release":
            mouse(0x0004)
        elif what == "wheel":
            delta, _, rest = value.partition("@")
            place, _, times = rest.partition("*")
            move(at(place))
            for _ in range(int(times or 1)):
                mouse(0x0800, int(delta))
                time.sleep(0.08)
        elif what == "place":
            left, top, width, height = (round(float(part) * scale) for part in value.split(","))
            hwnd = wait_until(lambda: find(target), 15, target)[0]
            bring_back(hwnd)
            user.SetWindowPos(w.HWND(hwnd), None, left, top, width, height, 0x0014)
        elif what == "open":
            chord("win+v")
            wait_until(lambda: find("panel"), 15, "the panel")
            time.sleep(0.5)
        elif what == "settings":
            # The first start by hand of a copy that runs: it opens Settings (or the window that comes before it).
            program([str(pathlib.Path("C:/apps") / build / "BetterClipboard.exe")], str(pathlib.Path("C:/apps") / build))
            time.sleep(2.5)
        elif what == "stop":
            stop()
        elif what == "crash":
            crash()
        elif what == "tidy":
            tidy()
        elif what == "chat":
            chat()
        elif what == "explore":
            explore(value)
        elif what == "copy":
            copy(value)
        elif what == "front":
            to_front(wait_until(lambda: find(target), 15, target)[0])
        elif what == "close":
            hwnd = wait_until(lambda: find(target), 15, target)[0]
            user.PostMessageW(w.HWND(hwnd), 0x0010, 0, 0)
        elif what == "grab":
            grab(value, frame(), scale)
        elif what == "screen":
            grab(value, (0, 0, user.GetSystemMetrics(0), user.GetSystemMetrics(1)), scale)
        elif what == "where":
            rect = frame()
            print(target, rect, "DIPs", [round(v / scale, 1) for v in (rect[0], rect[1], rect[2] - rect[0], rect[3] - rect[1])], "scale", scale)
        else:
            raise SystemExit(f"Unknown step {step!r}")


def take(version, wanted):
    """Takes the photos of a version by its recipes, each on a tidy desk.

    Args:
        version: A key of photos.json.
        wanted: The photos to take; empty for all of them. One that is taken together with others brings those too.
    Raises:
        SystemExit: When a step fails; the photos taken until then stay.
    """
    still()
    for recipe in json.loads((HERE / "photos.json").read_text(encoding="utf-8"))[version]:
        names = recipe["photos"].split()
        if wanted and not set(names) & set(wanted):
            continue
        if recipe.get("fresh"):
            fresh(recipe["fresh"] == "empty")
        tidy()
        build = recipe.get("build", version.split()[0])
        if recipe.get("fresh") == "empty":
            # Nothing prepares the panel before the question is answered: started by the step "settings" alone.
            SETTINGS.write_text(json.dumps({"InterfaceLanguage": language, "LanguageChosen": True, "Theme": "Dark", "CheckForUpdates": False}), encoding="utf-8")
        else:
            start(build, recipe.get("settings", {}))
        do(recipe["steps"].split(), build)


def main():
    """Runs the command the script was started with.

    Raises:
        SystemExit: Outside a test desktop, for a language BetterClipboard does not have, and when a command fails.
    """
    global language
    if not AGENT.exists():
        sys.exit("Only in a disposable test desktop: this script types, clicks, and moves BetterClipboard's data aside.")
    given = sys.argv[1:]
    if "--language" in given:
        place = given.index("--language")
        language = given[place + 1] if place + 1 < len(given) else ""
        if language not in CHAT:
            sys.exit(f"--language takes one of {', '.join(CHAT)}")
        del given[place:place + 2]
    if not given:
        sys.exit(__doc__)
    what, rest = given[0], given[1:]
    if what == "take":
        take(rest[0], rest[1:])
    elif what == "fresh":
        fresh(rest[:1] == ["empty"])
    elif what == "start":
        start(rest[0], {name: json.loads(value) for name, _, value in (part.partition("=") for part in rest[1:])})
    elif what == "stop":
        stop()
    elif what == "tidy":
        tidy()
    elif what == "log":
        print("\n".join(newest_log().read_text(encoding="utf-8", errors="replace").splitlines()[-int(rest[0] if rest else 15):]))
    elif what == "do":
        do(rest)
    elif what == "windows":
        for one in windows():
            print(one)
    else:
        sys.exit(f"Unknown command {what!r}")


if __name__ == "__main__":
    main()
