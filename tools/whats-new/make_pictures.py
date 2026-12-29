#!/usr/bin/env python3
"""Makes the pictures of the What's new window from photos of a test desktop (CLAUDE.md §2.96, docs/whats-new.md).

  python tools/whats-new/make_pictures.py --photos FOLDER [--version 0.2.17] [--language he] [--out FOLDER]

The photos are taken with photo.py (next to this file) in a disposable Windows desktop at 200 %, 3840 x 2160, so two of their
pixels are one DIP. This script cuts out what a scene needs: windows without the border Windows draws around them, the parts of
a window that change (a patch lies on the picture before it, so a clip of four steps is one picture and three small ones), and
things that stand free over the desk, found by comparing a photo with one that lacks them.

Every picture's size goes into the version's content file (src/BetterClipboard.Core/WhatsNew/Content/VERSION.json, "pictures"),
in DIPs; the script prints the list and says which ones the file has otherwise. WhatsNewContentTests hold the same two together.

--language makes a language's pictures instead of the English ones, for the window to take where the interface has that language. A
file holds only what differs from the English picture beside it, NAME.LANGUAGE.over.png, and the window lays it over that one: a sixth
of a whole picture, without losing a pixel. What has transparent parts comes whole, NAME.LANGUAGE.png. The content file's
"sameInEveryLanguage" names what is left out: the desk, and File Explorer, which speaks Windows' language and not BetterClipboard's.
A language gets all of the others or none, or a clip would change its language halfway (WhatsNewContentTests).

An English picture that is made anew leaves the languages' files without the picture they belong to: the script names them, and every
language has to be made again from its photos.

Every language's pictures have the same sizes and places, so what the length of the words moves is found in each photo and not
counted on: see words_beside and first_group. A button the drawn pointer clicks on (CLICKS) stays where it is in its language; the script
says when the content file's pointer misses it, and which place to write.
"""
import argparse
import hashlib
import json
import pathlib
import sys

import numpy
from PIL import Image, ImageChops, ImageDraw, ImageFilter, PngImagePlugin

ROOT = pathlib.Path(__file__).resolve().parents[2]
CONTENT = ROOT / "src/BetterClipboard.Core/WhatsNew/Content"
ASSETS = ROOT / "src/BetterClipboard.App/Assets/WhatsNew"

# What the wallpaper's middle, seen through the clips' camera, takes of the screen: left, top, right, bottom in the photo's pixels.
DESK = (600, 120, 3180, 1840)

# A window of the panel's size without the two pixels of Windows' own border around it.
PANEL = (2, 2, 840, 1546)

photos = pathlib.Path()


def photo(name):
    """A photo, as it was taken.

    Args:
        name: Its file name without .png.
    Returns:
        The picture, without transparency.
    Raises:
        FileNotFoundError: When it was not taken.
    """
    return Image.open(photos / f"{name}.png").convert("RGB")


def cut(name, rect):
    """A part of a photo.

    Args:
        name: The photo's name.
        rect: Left, top, right and bottom in its pixels. Even numbers keep a DIP whole.
    Returns:
        The part.
    """
    return photo(name).crop(rect)


def soft(picture, factor):
    """A picture at a fraction of its resolution: for a background, whose fine lines nobody looks for.

    Args:
        picture: The picture.
        factor: How much smaller, 0.5 for half as wide.
    Returns:
        The smaller picture. Its size in the content file stays the one it is drawn at.
    """
    return picture.resize((round(picture.width * factor), round(picture.height * factor)), Image.LANCZOS)


def standing_free(name, without, rect, most=6):
    """Something that lies over the desk or a window, cut out along its own outline.

    Everything inside its outline stays, also where it looks like what is behind it. The outline's soft pixels keep a trace of
    that background: give it one as dark or light as the ground it is shown on later.

    Args:
        name: The photo with it.
        without: The same photo without it.
        rect: Where to look, in the photos' pixels; nothing else may differ there.
        most: How much a color may differ and still count as the same.
    Returns:
        The part with transparency around the thing.
    """
    part = cut(name, rect)
    differs = numpy.asarray(ImageChops.difference(part, cut(without, rect))).max(axis=2) > most

    # Filled from outside: what the outside cannot reach belongs to the thing.
    mask = Image.fromarray(numpy.where(differs, 255, 0).astype("uint8")).filter(ImageFilter.MaxFilter(3)).filter(ImageFilter.MinFilter(3))
    around = Image.new("L", (mask.width + 2, mask.height + 2), 0)
    around.paste(mask, (1, 1))
    ImageDraw.floodfill(around, (0, 0), 128)
    inside = around.crop((1, 1, mask.width + 1, mask.height + 1)).point(lambda value: 0 if value == 128 else 255)
    part.putalpha(inside)
    return part


def rounded(name, window, without, rect, radius=16):
    """A piece of the screen in which a window gets the round corners it has on a PC (a test desktop draws them square).

    Args:
        name: The photo.
        window: The window's place in it, with its border.
        without: A photo of the desk behind the window.
        rect: The piece.
        radius: The corners' radius in pixels.
    Returns:
        The piece.
    """
    picture, desk = photo(name), photo(without)
    fine = 4
    left, top, right, bottom = window
    shape = Image.new("L", ((right - left) * fine, (bottom - top) * fine), 0)
    ImageDraw.Draw(shape).rounded_rectangle((0, 0, shape.width - 1, shape.height - 1), radius * fine, 255)
    shape = shape.resize((right - left, bottom - top), Image.LANCZOS)

    # Under the corners the desk shows, as dark as the window's shadow makes it right beside them.
    beside = (left - 3, top + 40, left - 1, top + 90)
    there, bare = (numpy.asarray(source.crop(beside)).mean() for source in (picture, desk))
    shade = min(1.0, there / max(1.0, bare))
    behind = desk.crop(window).point(lambda value: round(value * shade))
    behind.paste(picture.crop(window), (0, 0), shape)
    picture.paste(behind, (left, top))

    # Windows' border follows the new corners; between them the photo has it already, also where something lies over it.
    edge = Image.new("L", shape.size, 0)
    line = ImageDraw.Draw(edge)
    line.rounded_rectangle((0, 0, edge.width - 1, edge.height - 1), radius, outline=255, width=2)
    line.rectangle((radius, 0, edge.width - radius - 1, edge.height), fill=0)
    line.rectangle((0, radius, edge.width, edge.height - radius - 1), fill=0)
    picture.paste(Image.new("RGB", edge.size, (72, 72, 76)), (left, top), edge)
    return picture.crop(rect)


def label(name, rect, radius):
    """A small box with round corners, such as the words beside a dragged card, whose outline cannot be found by comparing: what
    lies behind it has its colors.

    Args:
        name: The photo.
        rect: The box, exactly.
        radius: Its corners' radius in pixels.
    Returns:
        The box with transparent corners.
    """
    part = cut(name, rect)
    fine = 4
    shape = Image.new("L", (part.width * fine, part.height * fine), 0)
    ImageDraw.Draw(shape).rounded_rectangle((0, 0, shape.width - 1, shape.height - 1), radius * fine, 255)
    part.putalpha(shape.resize(part.size, Image.LANCZOS))
    return part


def words_beside(name, without, rect, radius):
    """The words beside a dragged card, on a strip as wide in every language: the box around them is as wide as they are.

    Its two sides are found by comparing with a photo that lacks it. Its top and bottom are not looked for: every language has them in
    the same rows, and what lies behind the box there has its colors.

    Args:
        name: The photo with the words.
        without: The same photo without them.
        rect: The strip: exactly as high as the box, with the box's middle in its own middle, and wider than the longest words.
        radius: The box's corners' radius in pixels.
    Returns:
        The strip, transparent on both sides of the box.
    Raises:
        ValueError: When the box is not there, or reaches the end of the strip: a language's words need a wider one.
    """
    columns = numpy.flatnonzero(numpy.asarray(ImageChops.difference(cut(name, rect), cut(without, rect))).max(axis=(0, 2)) > 3)
    if not len(columns) or columns[0] == 0 or columns[-1] == rect[2] - rect[0] - 1:
        raise ValueError(f"{name}: the words beside the card do not stand within {rect}.")
    left, right = int(columns[0]), int(columns[-1]) + 1
    strip = Image.new("RGBA", (rect[2] - rect[0], rect[3] - rect[1]), (0, 0, 0, 0))
    strip.paste(label(name, (rect[0] + left, rect[1], rect[0] + right, rect[3]), radius), (left, 0))
    return strip


def first_group(name):
    """The first group of Settings' card "What cards show" with its samples.

    The description above it takes four lines in one language and five in another, and pushes the group down: the ground of the samples'
    box, which has a gray of its own, says where it begins.

    Args:
        name: The photo of Settings.
    Returns:
        The group, its samples at the same place of the picture in every language.
    Raises:
        ValueError: When the photo shows no such box.
    """
    picture = photo(name)
    column = numpy.asarray(picture)[:, 1732]
    ground = (column == (47, 47, 47)).all(axis=1)
    top = next((y for y in range(len(ground) - 8) if ground[y:y + 8].all()), None)
    if top is None:
        raise ValueError(f"{name}: the samples of the card were not found.")
    return picture.crop((974, top - 11, 2494, top + 617))


def button(name, rect):
    """Where a button in Windows' accent color stands.

    Args:
        name: The photo.
        rect: Where to look, in its pixels; nothing else may have that color there.
    Returns:
        Its middle, in DIPs from the photo's corner: the units of a clip whose surface begins at that corner.
    Raises:
        ValueError: When nothing there has the color.
    """
    near = numpy.abs(numpy.asarray(cut(name, rect)).astype(int) - (76, 194, 255)).max(axis=2) <= 12
    rows, columns = numpy.where(near)
    if not len(columns):
        raise ValueError(f"{name}: no button in Windows' accent color within {rect}.")
    return (rect[0] + (columns.min() + columns.max() + 1) / 2) / 2, (rect[1] + (rows.min() + rows.max() + 1) / 2) / 2


def without_rows(picture, first, last):
    """Takes rows out of a picture: the empty part of a tall window, which is then the same window on a lower screen.

    Args:
        picture: The picture.
        first: The first row that goes.
        last: The first row that stays again.
    Returns:
        The shorter picture.
    """
    out = Image.new("RGB", (picture.width, picture.height - (last - first)))
    out.paste(picture.crop((0, 0, picture.width, first)), (0, 0))
    out.paste(picture.crop((0, last, picture.width, picture.height)), (0, first))
    return out


def square_corners(picture, radius=18):
    """Paints the corners of a window that has round ones in its own color: the app rounds them itself.

    Args:
        picture: The window's picture.
        radius: The corners' radius in pixels.
    Returns:
        The same picture, changed.
    """
    pixels = picture.load()
    for x0, y0, x1, y1 in ((0, 0, radius, radius), (picture.width - radius, 0, picture.width, radius),
                           (0, picture.height - radius, radius, picture.height), (picture.width - radius, picture.height - radius, picture.width, picture.height)):
        color = pixels[min(max(x0, radius), picture.width - radius - 1), min(max(y0, radius), picture.height - radius - 1)]
        picture.paste(color, (x0, y0, x1, y1))
    return picture


def several_panel():
    """The panel with the first card chosen, with the scroll bar of the photos after it: it fades between them.

    Returns:
        The panel.
    """
    panel = photo("several-1")
    bar = (968, 240, 990, 1690)
    panel.paste(cut("several-2", bar), bar[:2])
    return panel.crop((162, 14, 998, 1708))


# Every version's pictures: the file's name, and what makes it. A clip's places in the content file belong to these cuts.
# A patch ends where every language has nothing but the ground: Chinese characters and a Spanish "j" reach lower than "4 selected" does.
PICTURES = {
    "0.2.17": {
        "desk": lambda: soft(cut("desk", DESK), 0.5),
        "chat": lambda: cut("several-1", (1094, 102, 2558, 1366)),
        "chat-pasted": lambda: cut("several-pasted", (1128, 868, 2524, 1336)),
        "several-1": several_panel,
        "several-2": lambda: cut("several-2", (178, 252, 968, 1700)),
        "several-3": lambda: cut("several-3", (178, 616, 968, 1700)),
        "several-4": lambda: cut("several-4", (178, 972, 968, 1700)),
        "folder": lambda: cut("folder-after", (1104, 142, 2476, 1366)),
        "folder-panel": lambda: cut("folder-after", (162, 14, 998, 1708)),
        "folder-cards": lambda: standing_free("folder-drag", "folder-after", (1790, 850, 2422, 1118)),
        "folder-copy": lambda: label("folder-drag", (1721, 753, 1839, 809), 6),
        "folder-done": lambda: cut("folder-done", (1130, 350, 2476, 1356)),
        "drop-folder": lambda: cut("drop-0", (628, 142, 2120, 1244)),
        "drop-panel": lambda: cut("drop-1", (1174, 246, 2012, 1412)),
        "drop-card": lambda: standing_free("drop-2", "drop-0", (1040, 980, 1672, 1120)),
        "drop-words": lambda: words_beside("drop-3", "drop-0", (950, 573, 1230, 629), 6),
        "drop-done": lambda: cut("drop-6", (970, 612, 1190, 660)),
        "panel-above": lambda: cut("panel-above", PANEL),
        "panel-below": lambda: cut("panel-below", PANEL),
        "panel-hover": lambda: cut("panel-hover", PANEL),
        "panel-split": lambda: cut("panel-split", PANEL),
        "card-hover": lambda: cut("panel-hover-picture", (34, 769, 808, 1105)),
        "panel-box": lambda: cut("panel-box", PANEL),
        "panel-typed": lambda: cut("panel-typed", PANEL),
        "panel-nobar": lambda: cut("panel-nobar", PANEL),
        "ways-settings": lambda: first_group("settings1"),
        "title-follows": lambda: cut("title1", (1732, 1032, 2700, 1866)),
        "title-own": lambda: cut("title2", (1732, 1032, 2700, 1910)),
    },
    "0.2.16": {
        "show-all": lambda: cut("show-all", (2, 2, 1988, 1906)),
        "show-only": lambda: cut("show-only", (344, 290, 1826, 1512)),
        "look-all": lambda: cut("look-all", PANEL),
        "look-calm": lambda: cut("look-calm", PANEL),
        "look-content": lambda: cut("look-content", PANEL),
        "menu-shortcut": lambda: cut("menu-1", (2, 2, 2404, 1266)),
        "menu-privacy": lambda: cut("menu-2", (2, 2, 2404, 1266)),
        "report": lambda: cut("report", (2, 2, 1256, 1586)),
    },
    "0.2.15": {
        "back-before": lambda: cut("back-d", (2960, 1560, 3840, 2160)),
        "back": lambda: cut("back-e", (2960, 1560, 3840, 2160)),
        "first": lambda: cut("first", PANEL),
        "tip": lambda: rounded("tip-1", (1995, 944, 2837, 2053), "desk", (1720, 32, 2920, 1552)),
        "tip-notes": lambda: cut("tip-2", (1780, 60, 2622, 820)),
    },
    "0.2.14": {
        "editor": lambda: square_corners(without_rows(cut("editor-b", (820, 2, 3612, 1856)), 1300, 1600)),
        "fuzzy": lambda: cut("fuzzy", PANEL),
        "titles": lambda: cut("titles", PANEL),
        "font": lambda: cut("font-open", (226, 566, 1876, 1382)),
        "icons": lambda: cut("icons-a", (1709, 139, 2635, 1683)),
    },
}

# The buttons a clip's pointer clicks on: the scene, the time of the keyframe that takes the pointer there, and where the button is.
CLICKS = {
    "0.2.17": {("several", 4850): lambda: button("several-4", (162, 1600, 998, 1708))},
}


# The text in a language's file that says which English file it lies over: its SHA-256. WhatsNewContentTests compare the two.
OVER = "Over"


def what_differs(picture, english):
    """What a language changes in a picture: its own pixels where the two differ, transparent everywhere else.

    Args:
        picture: The picture in the language, without transparency.
        english: The English one, of the same size.
    Returns:
        The changes. Laid over the English picture they give the language's, pixel for pixel.
    """
    own, there = (numpy.asarray(one.convert("RGB")) for one in (picture, english))
    differs = (own != there).any(axis=2)

    # The gaps between letters are taken along: one calm outline around a word packs better than one around each of its letters.
    grown = Image.fromarray(numpy.where(differs, 255, 0).astype("uint8")).filter(ImageFilter.MaxFilter(9)).filter(ImageFilter.MinFilter(9))
    kept = differs | (numpy.asarray(grown) > 0)
    return Image.fromarray(numpy.dstack([numpy.where(kept[..., None], own, 0), numpy.where(kept, 255, 0)]).astype("uint8"))


def save(picture, folder, name, language):
    """Writes a picture beside the program: whole in English, and as what differs from it in another language.

    Args:
        picture: The picture.
        folder: The version's folder.
        name: The picture's name.
        language: Its language.
    Returns:
        The file.
    Raises:
        SystemExit: When there is no English picture of its size to compare with, or the changes do not give the picture back.
    """
    if language == "en":
        file = folder / f"{name}.png"
        picture.save(file, "PNG", optimize=True)
        return file

    whole, over = folder / f"{name}.{language}.png", folder / f"{name}.{language}.over.png"
    base = folder / f"{name}.png"
    if not base.exists():
        sys.exit(f"{base} is missing: the English pictures come first.")
    english = Image.open(base)
    if english.size != picture.size:
        sys.exit(f"{name} has {picture.size} pixels in {language} and {english.size} in English.")
    # A language must not have a picture in both forms: the window would show the whole one, of whatever age.
    for old in (whole, over):
        old.unlink(missing_ok=True)
    if "A" in picture.getbands() or "A" in english.getbands():
        # Laid over the English one, its transparent parts would let the English words through.
        picture.save(whole, "PNG", optimize=True)
        return whole

    changes = what_differs(picture, english)
    together = english.convert("RGB")
    together.paste(changes, (0, 0), changes)
    if ImageChops.difference(together, picture.convert("RGB")).getbbox():
        sys.exit(f"{name}: the changes laid over the English picture do not give the one in {language}.")
    about = PngImagePlugin.PngInfo()
    about.add_text(OVER, hashlib.sha256(base.read_bytes()).hexdigest())
    changes.save(over, "PNG", optimize=True, pnginfo=about)
    return over


def orphans(folder):
    """The languages' files whose English picture is another one by now, or gone.

    Args:
        folder: The version's folder.
    Returns:
        Their names.
    """
    found = []
    for file in sorted(folder.glob("*.over.png")):
        base = folder / f"{file.name.split('.')[0]}.png"
        if not base.exists() or Image.open(file).text.get(OVER) != hashlib.sha256(base.read_bytes()).hexdigest():
            found.append(file.name)
    return found


def check_clicks(version, content, language):
    """Compares the places a version's pointers click at with the buttons in the photos.

    Args:
        version: The version.
        content: Its content file.
        language: The photos' language.
    Returns:
        How many pointers stand more than a few DIPs beside the middle of their button. Each is printed with what to write instead.
    """
    missed = 0
    for (scene, time), find in CLICKS.get(version, {}).items():
        x, y = find()
        pointer = content["scenes"][scene]["pointer"]
        own = pointer.get("pathIn", {}).get(language, [])
        place = next(frame for frame in [*own, *pointer["path"]] if frame[0] == time)
        if abs(place[1] - x) > 6 or abs(place[2] - y) > 6:
            missed += 1
            print(f'  {version}: the pointer of "{scene}" misses its button; "pathIn" needs "{language}": [[{time}, {round(x)}, {round(y)}]]')
    return missed


def main():
    """Makes the pictures and compares their sizes, and the buttons their clips click on, with the content files.

    Returns:
        The exit code: 0, or 1 when a content file has another size for a picture, or none, or a pointer that misses its button, and
        when a language's files belong to English pictures that are no longer there.
    """
    global photos
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--photos", required=True, type=pathlib.Path, help="the folder with the photos")
    parser.add_argument("--version", action="append", help="only this version (may come twice)")
    parser.add_argument("--language", default="en", help="the photos' language: en, zh-Hans, ru, es or he")
    parser.add_argument("--out", type=pathlib.Path, default=ASSETS, help="where the versions' folders are")
    options = parser.parse_args()
    photos = options.photos
    wrong = 0
    for version, pictures in PICTURES.items():
        if options.version and version not in options.version:
            continue
        content = json.loads((CONTENT / f"{version}.json").read_text(encoding="utf-8"))
        if options.language != "en":
            pictures = {name: make for name, make in pictures.items() if name not in content.get("sameInEveryLanguage", [])}
        folder = options.out / version
        folder.mkdir(parents=True, exist_ok=True)
        bytes_ = 0
        for name, make in pictures.items():
            picture = make()
            bytes_ += save(picture, folder, name, options.language).stat().st_size
            # The desk is the one picture kept at half its resolution.
            size = [value if name == "desk" else value / 2 for value in picture.size]
            size = [int(value) if value == int(value) else value for value in size]
            if content.get("pictures", {}).get(name) != size:
                wrong += 1
                print(f'  {version}: "{name}": {json.dumps(size)},  (the content file has {content.get("pictures", {}).get(name)})')
        wrong += check_clicks(version, content, options.language)
        left = orphans(folder)
        if left:
            wrong += 1
            print(f"  {version}: make these languages again, their English pictures have changed: {', '.join(left)}")
        print(f"{version}: {len(pictures)} pictures, {bytes_ / 1e6:.1f} MB")
    return 1 if wrong else 0


if __name__ == "__main__":
    sys.exit(main())
