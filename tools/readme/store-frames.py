"""Draw the Microsoft Store listing's screenshots as headline frames, from captures of BetterClipboard's windows.

The Store shows a listing's screenshots in a carousel at about 445 x 250 pixels, where a whole-screen picture of a
small panel reads as a dark desktop with something on it. A headline frame says what the picture shows before
anyone opens it: the app icon's gradient, the app's mark, a large headline and a line under it, and the window of
one scene, enlarged as far as its place allows (never past its own size, so it stays sharp), with rounded corners
and a shadow. The owner approved this look and the eight headlines on 2026-12-02 (docs/store-listing.md section 2,
CLAUDE.md section 3.5).

Three commands:

  cut SCREEN NAME --box LEFT TOP WIDTH HEIGHT [--trim N] [--radius R]
      Keeps one window of a whole-screen capture as packaging/msix/Listing/Captures/NAME.png. The box is the
      rectangle tools/readme/capture-screen.ps1 printed for the window (DWM's extended frame bounds), or any
      rectangle measured on the capture (a viewer's card, a picture with its file band). --trim drops DWM's border
      band on every side (2 px at 200 %, which a claude-desktops desktop without a GPU draws half transparent);
      --radius is the window's own corner radius in the capture's pixels (8 DIP: 16 at 200 %, 24 at 300 %), kept
      with the capture and applied when it is drawn. The capture is stored with square corners: rounding before
      scaling would let the backdrop's colors bleed into the edge.

  draw [NAME ...]
      Draws every frame the kit's "Screenshot frames" block lists (or only the ones named) into
      packaging/msix/Listing/Screenshots/NAME.png, 2560 x 1440, from Captures/NAME.png. Each picture carries a stamp
      (a PNG text chunk) of what it was drawn from.

  check
      Says whether every frame of the block has its capture, and a picture whose stamp matches the block's words,
      the capture's bytes and this script's drawing; and names pictures in the folder that the block does not
      list. Exit code 0 when all is current, 1 otherwise.

Layout: a frame's window goes where it is drawn larger. "Portrait": the words on the left (1,020 px wide), the window
on the right (a 1,150 x 1,260 box). "Landscape": the words across the top, the window under them (2,240 x 820). A
panel takes the first, a wide viewer the second; it follows from the capture's shape alone. Words wrap into lines of
about even length, broken after a comma or before a clause where that costs little (never one word left alone on the
last line), and a headline that would take three lines in the column is drawn smaller, down to 104 px from 128, to keep
it on two.

Fonts: Segoe UI and Segoe UI Semibold from Windows' Fonts folder, so the frames are drawn on Windows, like every
listing picture. Usage: python tools/readme/store-frames.py cut|draw|check ...   (needs Pillow)
Exit codes: 0 done (or all current), 1 check found pictures to draw, 2 input that cannot be used.
"""

import argparse
import functools
import hashlib
import itertools
import json
import os
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter, ImageFont, PngImagePlugin

ROOT = Path(__file__).resolve().parents[2]
# The kit's reader is shared with the listing tools: the block of headlines has one reader.
sys.path.insert(0, str(ROOT / "tools" / "release"))
import store_listing  # noqa: E402  (after the path line above, on purpose)

LISTING = ROOT / "packaging" / "msix" / "Listing"
CAPTURES = LISTING / "Captures"
SCREENSHOTS = LISTING / "Screenshots"
ICON = LISTING / "AppTileIcon.300x300.png"
FONTS = Path(os.environ.get("WINDIR", r"C:\Windows")) / "Fonts"

SIZE = (2560, 1440)
# Bump when the drawing changes (layout, colors, fonts): every picture's stamp then asks for a redraw.
DRAWING = 1
# The PNG text chunks: what a capture keeps about itself, and what a picture was drawn from (the kit's reader owns
# the second's name: test-store-listing.py checks the stamps without Pillow).
CAPTURE_KEY = "BetterClipboard capture"
STAMP_KEY = store_listing.FRAME_STAMP_KEY

# Where things go on the 2560 x 1440 canvas.
MARGIN = 160
MARK_TOP = 110
PORTRAIT_TEXT_RIGHT = 1180
PORTRAIT_BOX = (1290, 90, 2440, 1350)
LANDSCAPE_TEXT_TOP = 230
LANDSCAPE_BOX = (160, 560, 2400, 1380)
HEADLINE_SIZE, HEADLINE_STEP = 128, 150
# A headline that needs more than two lines in the portrait column is drawn smaller, down to this size, so that the
# word it ends with (the welcome's "Start", the button's name) is never left alone on a third line.
HEADLINE_LINES, HEADLINE_MIN_SIZE = 2, 104
LINE_SIZE, LINE_STEP = 58, 76
MARK_SIZE = 50

# Line breaking (wrap()): a line may start with one of these words, so a break before it keeps a clause whole.
CLAUSE_WORDS = frozenset({"and", "or", "but", "so", "as", "when", "until", "while", "if", "because", "where", "which"})
# How much longer than the evenest way a line may get for a better place to break.
WRAP_SLACK = 1.2
# Longer texts are wrapped greedily: trying every way grows fast with the words.
WRAP_MAX_WORDS = 24

# The app icon's colors (tools/make_icon.py), darkened so white words and dark windows both read on them.
GRADIENT = [(0.0, (30, 27, 75)), (0.55, (76, 29, 149)), (1.0, (112, 26, 117))]
GLOW = (167, 139, 250)
HEADLINE_COLOR = (255, 255, 255)
LINE_COLOR = (221, 214, 254)
MARK_COLOR = (237, 233, 254)

# Antialiased masks are drawn this many times larger, then scaled down.
SUPERSAMPLE = 4


@functools.lru_cache(maxsize=None)
def font(name, size):
    """Loads one of Windows' fonts (once per name and size: the headline's fitting asks for several sizes).

    Args:
        name: The font file's name in Windows' Fonts folder.
        size: The size in pixels.

    Returns:
        The font.

    Raises:
        SystemExit: With code 2 when the font is not there (not Windows, or a Windows without Segoe UI).
    """
    path = FONTS / name
    if not path.exists():
        print(f"{path} is missing: the frames are drawn with Windows' Segoe UI")
        sys.exit(2)
    return ImageFont.truetype(str(path), size)


def rounded_mask(width, height, radius):
    """An antialiased rounded rectangle that fills width x height.

    Args:
        width: Mask width in pixels.
        height: Mask height in pixels.
        radius: Corner radius in pixels.

    Returns:
        An "L" image: 255 inside, 0 in the cut corners, in between along the arcs.
    """
    large = Image.new("L", (width * SUPERSAMPLE, height * SUPERSAMPLE), 0)
    ImageDraw.Draw(large).rounded_rectangle((0, 0, large.width - 1, large.height - 1), radius * SUPERSAMPLE, fill=255)
    return large.resize((width, height), Image.LANCZOS)


def background():
    """The frames' canvas: a diagonal gradient of the icon's colors and a soft light behind the window's side.

    Returns:
        An RGB picture of SIZE. The same for every frame, so it is made once.
    """
    w, h = SIZE
    # Drawn small and scaled up: a smooth gradient, and fast.
    small = Image.new("RGB", (256, 144))
    px = small.load()
    for y in range(144):
        for x in range(256):
            t = x / 255 * 0.65 + y / 143 * 0.35
            for (t0, c0), (t1, c1) in zip(GRADIENT, GRADIENT[1:]):
                if t0 <= t <= t1:
                    f = (t - t0) / (t1 - t0)
                    px[x, y] = tuple(round(a + (b - a) * f) for a, b in zip(c0, c1))
                    break
    canvas = small.resize(SIZE, Image.BICUBIC)
    glow = Image.new("L", SIZE, 0)
    ImageDraw.Draw(glow).ellipse((w * 0.45, h * 0.05, w * 1.05, h * 0.95), fill=70)
    glow = glow.filter(ImageFilter.GaussianBlur(160))
    return Image.composite(Image.new("RGB", SIZE, GLOW), canvas, glow)


def greedy_lines(draw, text, face, width):
    """Greedy word wrap: the text's lines, none wider than width in this font (a single long word stays whole).

    Args:
        draw: A drawing context, for measuring.
        text: The text.
        face: The font.
        width: The widest a line may be, in pixels.

    Returns:
        The lines: the fewest any wrap at this width can have, which is why wrap() keeps their number.
    """
    lines, line = [], ""
    for word in text.split():
        trial = f"{line} {word}".strip()
        if draw.textlength(trial, font=face) <= width or not line:
            line = trial
        else:
            lines.append(line)
            line = word
    if line:
        lines.append(line)
    return lines


def wrap(draw, text, face, width):
    """Even word wrap: as few lines as the greedy wrap needs, as even as they can be, broken where a reader pauses.

    The greedy wrap fills each line before it starts the next, which leaves a short last line: "Keep what you reuse
    one keystroke / away". This one tries every way to put the words on that many lines (a frame's words are a few
    short phrases, so that is a few hundred ways at most) and keeps the ones whose longest line is within a fifth of
    the shortest such line. Among those it takes the one that breaks after a comma or a full stop (worth two), or
    before a word that starts a clause (worth one, CLAUSE_WORDS), and then the most even one: "Zoom in, copy the
    path, / open the folder" rather than "Zoom in, copy the / path, open the folder", and "Win+V goes back to Windows
    / when you close it" rather than "Win+V goes back to / Windows when you close it".

    Args:
        draw: A drawing context, for measuring.
        text: The text.
        face: The font.
        width: The widest a line may be, in pixels.

    Returns:
        The lines. The greedy wrap's own when one line is enough, when the text is too long to try every way, or when
        a single word is wider than width (it then stands alone on its line).
    """
    words = text.split()
    greedy = greedy_lines(draw, text, face, width)
    if len(greedy) < 2 or len(words) > WRAP_MAX_WORDS:
        return greedy
    measured = {}

    def span_width(start, end):
        """The width of words[start:end] on one line, measured once."""
        if (start, end) not in measured:
            measured[start, end] = draw.textlength(" ".join(words[start:end]), font=face)
        return measured[start, end]

    candidates = []
    for breaks in itertools.combinations(range(1, len(words)), len(greedy) - 1):
        bounds = (0, *breaks, len(words))
        spans = list(zip(bounds, bounds[1:]))
        longest = max(span_width(start, end) for start, end in spans)
        if longest > width:
            continue
        score = sum(2 if words[at - 1][-1] in ",;:.!?" else 1 if words[at].lower() in CLAUSE_WORDS else 0
                    for at in breaks)
        candidates.append((longest, score, spans))
    if not candidates:
        return greedy
    evenest = min(longest for longest, _, _ in candidates)
    near = [candidate for candidate in candidates if candidate[0] <= evenest * WRAP_SLACK]
    _, _, spans = min(near, key=lambda candidate: (-candidate[1], candidate[0]))
    return [" ".join(words[start:end]) for start, end in spans]


def fit_headline(draw, text, width):
    """The headline's size and lines: the standard size, or smaller until it takes at most HEADLINE_LINES lines.

    Args:
        draw: A drawing context, for measuring.
        text: The headline.
        width: The column's width in pixels.

    Returns:
        (font, line step in pixels, lines). Below HEADLINE_MIN_SIZE it gives up and keeps the extra line.
    """
    size = HEADLINE_SIZE
    while True:
        face = font("seguisb.ttf", size)
        lines = greedy_lines(draw, text, face, width)
        if len(lines) <= HEADLINE_LINES or size <= HEADLINE_MIN_SIZE:
            return face, round(HEADLINE_STEP * size / HEADLINE_SIZE), wrap(draw, text, face, width)
        size -= 4


def load_capture(name):
    """Reads a capture and the corner radius it keeps.

    Args:
        name: The capture's file name without ".png".

    Returns:
        (picture as RGB, corner radius in its pixels, the file's SHA-256 in hex).

    Raises:
        SystemExit: With code 2 when the capture is missing.
    """
    path = CAPTURES / f"{name}.png"
    if not path.exists():
        print(f"{path} is missing: cut it from a capture first (store-frames.py cut ...)")
        sys.exit(2)
    data = path.read_bytes()
    picture = Image.open(path)
    info = json.loads(picture.text.get(CAPTURE_KEY, "{}")) if hasattr(picture, "text") else {}
    return picture.convert("RGB"), float(info.get("radius", 0)), hashlib.sha256(data).hexdigest()


def stamp(frame, capture_hash):
    """What a picture is drawn from, as the text its PNG keeps.

    Args:
        frame: The kit's Frame.
        capture_hash: The capture file's SHA-256 in hex.

    Returns:
        A JSON string: the drawing's version, the headline, the line and the capture's hash.
    """
    return json.dumps({"drawing": DRAWING, "headline": frame.headline, "line": frame.line, "capture": capture_hash},
                      ensure_ascii=False, sort_keys=True)


def place(width, height):
    """Picks the layout that draws a window of this size larger, and its scale.

    Args:
        width: The capture's width in pixels.
        height: The capture's height in pixels.

    Returns:
        ("portrait" or "landscape", the scale it is drawn at; never above 1, so a window is never blown up).
    """
    def fit(box):
        return min((box[2] - box[0]) / width, (box[3] - box[1]) / height, 1.0)
    portrait, landscape = fit(PORTRAIT_BOX), fit(LANDSCAPE_BOX)
    return ("portrait", portrait) if portrait >= landscape else ("landscape", landscape)


def draw_frame(frame, canvas, icon):
    """Draws one frame.

    Args:
        frame: The kit's Frame (file name, headline, line).
        canvas: The shared background, RGB; copied, not changed.
        icon: The app icon, RGBA.

    Returns:
        (the picture as RGB, its stamp text, the layout used, the window's scale).

    Raises:
        SystemExit: With code 2 when the frame's capture or one of the fonts is missing.
    """
    line_face, mark_face = font("segoeui.ttf", LINE_SIZE), font("seguisb.ttf", MARK_SIZE)
    capture, radius, capture_hash = load_capture(frame.name)
    layout, scale = place(capture.width, capture.height)
    picture = canvas.convert("RGBA")
    draw = ImageDraw.Draw(picture)

    # The words. Portrait: a column on the left, centered on the canvas's height. Landscape: across the top.
    width = PORTRAIT_TEXT_RIGHT - MARGIN if layout == "portrait" else LANDSCAPE_BOX[2] - MARGIN
    headline_face, headline_step, headline = fit_headline(draw, frame.headline, width)
    line = wrap(draw, frame.line, line_face, width)
    if layout == "portrait":
        block = len(headline) * headline_step + 30 + len(line) * LINE_STEP
        y = max(300, (SIZE[1] - block) // 2)
        box = PORTRAIT_BOX
    else:
        y = LANDSCAPE_TEXT_TOP
        # A headline or line that wraps pushes the window down, never under the words.
        words_bottom = y + len(headline) * headline_step + 30 + len(line) * LINE_STEP
        box = (LANDSCAPE_BOX[0], max(LANDSCAPE_BOX[1], words_bottom + 50), LANDSCAPE_BOX[2], LANDSCAPE_BOX[3])
        scale = min((box[2] - box[0]) / capture.width, (box[3] - box[1]) / capture.height, 1.0)
    for text in headline:
        draw.text((MARGIN, y), text, font=headline_face, fill=HEADLINE_COLOR)
        y += headline_step
    y += 30
    for text in line:
        draw.text((MARGIN, y - 6), text, font=line_face, fill=LINE_COLOR)
        y += LINE_STEP

    # The window: scaled, then rounded at its own radius scaled the same way, so its edge stays clean.
    window = capture.resize((round(capture.width * scale), round(capture.height * scale)), Image.LANCZOS)
    corner = max(radius * scale, 4)
    x = box[0] + (box[2] - box[0] - window.width) // 2
    top = box[1] + (box[3] - box[1] - window.height) // 2
    shadow = Image.new("RGBA", SIZE, (0, 0, 0, 0))
    ImageDraw.Draw(shadow).rounded_rectangle(
        (x + 10, top + 26, x + window.width + 10, top + window.height + 26), corner + 18, fill=(0, 0, 0, 150))
    picture = Image.alpha_composite(picture, shadow.filter(ImageFilter.GaussianBlur(36)))
    window = window.convert("RGBA")
    window.putalpha(rounded_mask(window.width, window.height, corner))
    picture.alpha_composite(window, (x, top))

    # The app's mark, top left: the icon and its name.
    picture.alpha_composite(icon.resize((84, 84), Image.LANCZOS), (MARGIN, MARK_TOP))
    ImageDraw.Draw(picture).text((MARGIN + 104, MARK_TOP + 10), "BetterClipboard", font=mark_face, fill=MARK_COLOR)
    return picture.convert("RGB"), stamp(frame, capture_hash), layout, scale


def read_frames():
    """The kit's frames.

    Returns:
        The Frames, in the pictures' order.

    Raises:
        SystemExit: With code 2 when the kit cannot be read or lists no frames.
    """
    try:
        frames = store_listing.read_kit().frames
    except store_listing.KitError as error:
        print(error)
        sys.exit(2)
    if not frames:
        print("docs/store-listing.md lists no screenshot frames (section 2, **Screenshot frames**)")
        sys.exit(2)
    return frames


def command_cut(arguments):
    """Keeps one window of a whole-screen capture in Captures (see the module's description).

    Args:
        arguments: The parsed command line: screen, name, box, trim, radius.

    Returns:
        The exit code: 0, or 2 when the box does not fit the capture or the name is not a frame's file name.
    """
    if not store_listing.FRAME_NAME.fullmatch(arguments.name):
        print(f"'{arguments.name}' is not a frame's file name (lower-case letters, digits and dashes)")
        return 2
    screen = Image.open(arguments.screen).convert("RGB")
    left, top, width, height = arguments.box
    trim = arguments.trim
    box = (left + trim, top + trim, left + width - trim, top + height - trim)
    if box[0] < 0 or box[1] < 0 or box[2] > screen.width or box[3] > screen.height or box[0] >= box[2] or box[1] >= box[3]:
        print(f"the box {tuple(arguments.box)} without its {trim}-pixel band does not fit the {screen.width}x{screen.height} capture")
        return 2
    window = screen.crop(box)
    info = PngImagePlugin.PngInfo()
    info.add_text(CAPTURE_KEY, json.dumps({"radius": arguments.radius, "box": list(arguments.box), "trim": trim}))
    CAPTURES.mkdir(parents=True, exist_ok=True)
    path = CAPTURES / f"{arguments.name}.png"
    window.save(path, optimize=True, pnginfo=info)
    print(f"{path.relative_to(ROOT)}: {window.width}x{window.height}, radius {arguments.radius:g}, "
          f"{path.stat().st_size:,} bytes")
    return 0


def command_draw(arguments):
    """Draws the frames (see the module's description).

    Args:
        arguments: The parsed command line: the names to draw (all when empty).

    Returns:
        The exit code: 0, or 2 when a name is not one of the kit's frames.
    """
    frames = read_frames()
    wanted = set(arguments.names)
    unknown = wanted - {frame.name for frame in frames}
    if unknown:
        print("not in the kit's screenshot frames: " + ", ".join(sorted(unknown)))
        return 2
    canvas = background()
    icon = Image.open(ICON).convert("RGBA")
    SCREENSHOTS.mkdir(parents=True, exist_ok=True)
    for frame in frames:
        if wanted and frame.name not in wanted:
            continue
        picture, text, layout, scale = draw_frame(frame, canvas, icon)
        info = PngImagePlugin.PngInfo()
        info.add_text(STAMP_KEY, text)
        path = SCREENSHOTS / f"{frame.name}.png"
        picture.save(path, optimize=True, pnginfo=info)
        print(f"{path.relative_to(ROOT)}: {layout}, window at {scale:.0%}, {path.stat().st_size:,} bytes")
    return 0


def command_check(_arguments):
    """Says whether the pictures are current (see the module's description).

    Args:
        _arguments: The parsed command line (no options).

    Returns:
        The exit code: 0 when every picture is current and the folder holds no other, 1 otherwise.
    """
    frames = read_frames()
    problems = []
    for frame in frames:
        capture_path = CAPTURES / f"{frame.name}.png"
        picture_path = SCREENSHOTS / f"{frame.name}.png"
        if not capture_path.exists():
            problems.append(f"{frame.name}: no capture ({capture_path.relative_to(ROOT)})")
            continue
        if not picture_path.exists():
            problems.append(f"{frame.name}: not drawn yet")
            continue
        expected = stamp(frame, hashlib.sha256(capture_path.read_bytes()).hexdigest())
        found = Image.open(picture_path).text.get(STAMP_KEY)
        if found != expected:
            problems.append(f"{frame.name}: drawn from other words, another capture or an older drawing")
    listed = {f"{frame.name}.png" for frame in frames}
    for path in sorted(SCREENSHOTS.glob("*.png")):
        if path.name not in listed:
            problems.append(f"{path.name}: in the folder but not in the kit's frames (the Store would get it too)")
    for problem in problems:
        print(problem)
    print("current" if not problems else f"{len(problems)} to fix: run store-frames.py draw")
    return 0 if not problems else 1


def main():
    """Parses the command line and runs the command; exits with its code."""
    parser = argparse.ArgumentParser(description="Draw the Store listing's screenshots as headline frames.")
    commands = parser.add_subparsers(dest="command", required=True)
    cut = commands.add_parser("cut", help="keep one window of a whole-screen capture")
    cut.add_argument("screen", help="the whole-screen capture (tools/readme/capture-screen.ps1)")
    cut.add_argument("name", help="the frame's file name without .png, as the kit lists it")
    cut.add_argument("--box", nargs=4, type=int, required=True, metavar=("LEFT", "TOP", "WIDTH", "HEIGHT"),
                     help="the window's rectangle in the capture")
    cut.add_argument("--trim", type=int, default=2, help="DWM's border band to leave out, pixels per side (default 2)")
    cut.add_argument("--radius", type=float, default=16, help="the window's corner radius in pixels (default 16)")
    draw = commands.add_parser("draw", help="draw the frames into the Screenshots folder")
    draw.add_argument("names", nargs="*", help="only these frames (default: all the kit lists)")
    commands.add_parser("check", help="say whether the pictures match the kit and the captures")
    arguments = parser.parse_args()
    handlers = {"cut": command_cut, "draw": command_draw, "check": command_check}
    sys.exit(handlers[arguments.command](arguments))


if __name__ == "__main__":
    main()
