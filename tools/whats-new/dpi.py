"""Reads or sets the scaling of the first screen, as Windows' Settings › Display › Scale does: at once, without a sign-out.

    python dpi.py           prints what the screen has
    python dpi.py 200       sets 200 %

For the test desktop the What's new pictures are photographed in (docs/whats-new.md): they are taken at 200 %, so that they stay
sharp on every screen. Windows has no documented call for it. These are the two requests its own Settings app sends, known since
Windows 10 and unchanged since; a Windows that drops them answers with an error, which ends the script with a word about it.
Never for a PC somebody uses: every window there is laid out anew.
"""
import ctypes
import ctypes.wintypes as w
import sys

SCALES = [100, 125, 150, 175, 200, 225, 250, 300, 350, 400, 450, 500]
"""The steps Windows offers. The requests count in steps from the one it recommends for the screen, never in percent."""

ONLY_ACTIVE_PATHS = 2
"""QueryDisplayConfig's QDC_ONLY_ACTIVE_PATHS: the screens in use, the first of them first."""

GET_SCALE, SET_SCALE = -3, -4
"""The two undocumented request types of DisplayConfigGetDeviceInfo and DisplayConfigSetDeviceInfo."""

PATH_BYTES, MODE_BYTES = 72, 64
"""The sizes of DISPLAYCONFIG_PATH_INFO and DISPLAYCONFIG_MODE_INFO; of a path only its first 12 bytes are read here."""

user = ctypes.WinDLL("user32")


class Luid(ctypes.Structure):
    """The graphics adapter's id, as the display requests take it."""

    _fields_ = [("low", w.DWORD), ("high", w.LONG)]


class Header(ctypes.Structure):
    """What every display request begins with: which one it is, how large, and for which screen."""

    _fields_ = [("type", ctypes.c_int32), ("size", w.UINT), ("adapter", Luid), ("id", w.UINT)]


class ScaleNow(ctypes.Structure):
    """The answer to GET_SCALE, all three in steps from the recommended scale: the least is minus the steps below it."""

    _fields_ = [("header", Header), ("least", ctypes.c_int32), ("now", ctypes.c_int32), ("most", ctypes.c_int32)]


class ScaleWanted(ctypes.Structure):
    """What SET_SCALE takes, in steps from the recommended scale."""

    _fields_ = [("header", Header), ("scale", ctypes.c_int32)]


def must(what, code):
    """Ends the script when a call failed: going on would set a scale worked out from zeros.

    Args:
        what: The call, for the message.
        code: What it returned; 0 is success.
    """
    if code != 0:
        sys.exit(f"{what} failed with Windows' error {code}")


def first_screen():
    """The first screen in use.

    Returns:
        Its adapter and its id on that adapter, the two parts a request names a screen by.
    """
    paths, modes = w.UINT(), w.UINT()
    must("GetDisplayConfigBufferSizes", user.GetDisplayConfigBufferSizes(ONLY_ACTIVE_PATHS, ctypes.byref(paths), ctypes.byref(modes)))
    path_bytes, mode_bytes = (ctypes.c_ubyte * (PATH_BYTES * paths.value))(), (ctypes.c_ubyte * (MODE_BYTES * modes.value))()
    must("QueryDisplayConfig", user.QueryDisplayConfig(ONLY_ACTIVE_PATHS, ctypes.byref(paths), path_bytes, ctypes.byref(modes), mode_bytes, None))
    # A path starts with its source: the adapter's id (8 bytes) and the source's id on it (4 bytes).
    return Luid.from_buffer_copy(bytes(path_bytes[0:8])), int.from_bytes(bytes(path_bytes[8:12]), "little")


def main():
    """Prints the scale of the first screen, and sets the one asked for."""
    wanted = int(sys.argv[1].rstrip("%")) if len(sys.argv) > 1 else None
    if wanted is not None and wanted not in SCALES:
        sys.exit(f"Windows has no scale of {wanted} %: {', '.join(map(str, SCALES))}")
    adapter, source = first_screen()
    answer = ScaleNow(Header(GET_SCALE, ctypes.sizeof(ScaleNow), adapter, source))
    must("reading the scale", user.DisplayConfigGetDeviceInfo(ctypes.byref(answer)))
    recommended = -answer.least
    print(f"now {SCALES[recommended + answer.now]} %, recommended {SCALES[recommended]} %")
    if wanted is None:
        return
    steps = SCALES.index(wanted) - recommended
    if steps > answer.most:
        # Windows would take the request and set the largest scale the screen can have instead.
        sys.exit(f"this screen goes up to {SCALES[recommended + answer.most]} % only")
    change = ScaleWanted(Header(SET_SCALE, ctypes.sizeof(ScaleWanted), adapter, source), steps)
    must("setting the scale", user.DisplayConfigSetDeviceInfo(ctypes.byref(change)))
    print(f"set to {wanted} %")


if __name__ == "__main__":
    main()
